using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Moq;
using Ruoyu.Study.Common.Oss;
using Ruoyu.Study.Student.Database;
using Ruoyu.Study.Student.Database.Entities;
using Ruoyu.Study.Student.Database.Repositories;
using Xunit;

namespace Ruoyu.Study.Student.Domain.Tests;

public sealed class ReadPerformanceTests
{
    [Fact]
    public async Task ProfileListsUseConstantQueryCountsAndKeepAccountScopeAsync()
    {
        await using var fixture = await StudentPostgresFixture.CreateAsync();
        int commands = 0;
        await using var db = new StudentDbContext(new DbContextOptionsBuilder<StudentDbContext>()
            .UseNpgsql(fixture.Connection)
            .LogTo(_ => commands++, [Microsoft.EntityFrameworkCore.Diagnostics.RelationalEventId.CommandExecuted], LogLevel.Information)
            .Options);
        var ids = Enumerable.Range(0, 25).Select(_ => Guid.NewGuid()).ToArray();
        foreach (var id in ids)
        {
            db.StudentProfiles.Add(new StudentProfileEntity { Id = id, Name = id.ToString(), Grade = 1 });
            if (id != ids[0])
                db.StudentUserMappings.Add(new StudentUserMappingEntity { StudentId = id, UserId = "teacher", IsDefault = id == ids[4] });
            db.StudentUserMappings.Add(new StudentUserMappingEntity { StudentId = id, UserId = "parent" });
        }
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();

        commands = 0;
        var linked = await new StudentUserMappingRepository(db).GetProfilesByUserIdAsync("teacher");
        Assert.Equal(1, commands);
        Assert.Equal(24, linked.Count);
        Assert.Equal(ids[4], linked[0].Id);
        Assert.True(linked[0].IsDefault);
        Assert.DoesNotContain(linked, row => row.Id == ids[0]);
        Assert.All(linked, row => Assert.Equal(new[] { "parent", "teacher" }, row.UserIds.Order()));

        commands = 0;
        var page = await new StudentProfileRepository(db).ListAsync(null, null, 2, 20);
        Assert.Equal(2, commands);
        Assert.Equal(25, page.TotalCount);
        Assert.Equal(5, page.Items.Count);
        Assert.All(page.Items, row => Assert.Contains("parent", row.UserIds));
        Assert.Empty(db.ChangeTracker.Entries());
    }

    [Fact]
    public async Task ConcurrentThumbnailMissesGenerateOnceButSignForEachCallerAsync()
    {
        const string path = "uploads/image.jpg";
        var oss = new Mock<IOssService>();
        var source = new TaskCompletionSource<Stream>(TaskCreationOptions.RunContinuationsAsynchronously);
        oss.Setup(x => x.DownloadAsync(path)).Returns(source.Task);
        oss.Setup(x => x.GetPresignedUrlAsync("uploads/image_small.jpg", It.IsAny<int>()))
            .ReturnsAsync((string _, int expiry) => $"signed-{expiry}");
        var reads = Enumerable.Range(1, 32)
            .Select(expiry => ThumbnailHelper.GetOrGenerateThumbnailAsync(path, "small", oss.Object, expiry)).ToList();
        source.SetResult(new MemoryStream(SharedOriginalHttpTests.Png));
        var results = await Task.WhenAll(reads);
        Assert.All(results, result => Assert.Equal($"signed-{result.expirySeconds}", result.url));
        oss.Verify(x => x.DownloadAsync(path), Times.Once);
        oss.Verify(x => x.UploadAsync(It.IsAny<Stream>(), "image_small.jpg", "image/jpeg", OssBucket.Uploads, It.IsAny<string>()), Times.Once);
        oss.Verify(x => x.GetPresignedUrlAsync("uploads/image_small.jpg", It.IsAny<int>()), Times.Exactly(32));
    }

    [Fact]
    public async Task FailedCacheHitSigningDoesNotExposeTheOriginalAsync()
    {
        var oss = new Mock<IOssService>(MockBehavior.Strict);
        oss.Setup(x => x.ObjectExistsAsync("uploads/image_small.jpg")).ReturnsAsync(true);
        oss.Setup(x => x.GetPresignedUrlAsync("uploads/image_small.jpg", 60)).ThrowsAsync(new IOException());
        await Assert.ThrowsAsync<IOException>(() =>
            ThumbnailHelper.GetOrGenerateThumbnailAsync("uploads/image.jpg", "small", oss.Object, 60));
        oss.Verify(x => x.GetPresignedUrlAsync("uploads/image.jpg", It.IsAny<int>()), Times.Never);
    }

    [Fact]
    public async Task FailedPreparationDoesNotPoisonFutureReadsAsync()
    {
        var oss = new Mock<IOssService>();
        oss.SetupSequence(x => x.ObjectExistsAsync("uploads/image_small.jpg")).ReturnsAsync(false).ReturnsAsync(true);
        oss.Setup(x => x.DownloadAsync("uploads/image.jpg")).ThrowsAsync(new IOException());
        oss.Setup(x => x.GetPresignedUrlAsync(It.IsAny<string>(), 60)).ReturnsAsync((string path, int _) => path);
        Assert.Equal("uploads/image.jpg", (await ThumbnailHelper.GetOrGenerateThumbnailAsync("uploads/image.jpg", "small", oss.Object, 60)).url);
        Assert.Equal("uploads/image_small.jpg", (await ThumbnailHelper.GetOrGenerateThumbnailAsync("uploads/image.jpg", "small", oss.Object, 60)).url);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task RejectsMismatchingDeclaredLengthsAsync(int length)
    {
        using var stream = new MemoryStream([1, 2, 3]);
        await Assert.ThrowsAsync<ArgumentException>(() => SharedOriginalStore.ReadBoundedAsync(stream, 5, default, length));
    }
}
