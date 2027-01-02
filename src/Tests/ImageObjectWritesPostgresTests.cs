using System.Net;
using System.Net.Http.Json;
using Ruoyu.Study.Student.Domain.Services;
using Xunit;

namespace Ruoyu.Study.Student.Domain.Tests;

public sealed class ImageObjectWritesPostgresTests
{
    [Fact]
    public async Task RetiredRotateRequestCannotChangeHistoricalRecord()
    {
        await using var fixture = await StudentPostgresFixture.CreateAsync();
        var record = await fixture.SeedAsync(status: (int)UploadStatus.Returned, rotations: [90]);
        await fixture.StartAsync();
        await using var context = fixture.Context();
        var service = fixture.Domain(context);
        var original = await service.GetUploadRecordAsync(record.Id, record.StudentId);

        using var response = await fixture.Client!.PostAsJsonAsync(
            $"/api/students/{record.StudentId}/uploads/{record.Id}/rotate", new { imageIndex = 0, rotation = 90 });

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        await using var read = fixture.Context();
        var current = await fixture.Domain(read).GetUploadRecordAsync(record.Id, record.StudentId);
        Assert.Equal(original!.ContentRevision, current!.ContentRevision);
        Assert.Equal(90, Assert.Single(current.ImageRotations));
        Assert.Equal("uploads/Legacy.jpg", Assert.Single(current.ImagePaths).Path);
        Assert.Empty(fixture.Deletes);
        Assert.Empty(fixture.Downloads);
    }

    [Fact]
    public async Task EveryRemovalPathPublishesRealRevisions()
    {
        await using var fixture = await StudentPostgresFixture.CreateAsync();
        var record = await fixture.SeedAsync(["uploads/a.jpg", "uploads/b.jpg", "uploads/c.jpg"],
            status: (int)UploadStatus.Returned);
        await using var context = fixture.Context();
        var service = fixture.Domain(context);
        var first = (await service.GetUploadRecordAsync(record.Id, record.StudentId))!;
        var revision = first.ContentRevision;
        foreach (var operation in new[] { "single", "many" })
        {
            var current = (await service.GetUploadRecordAsync(first.Id, "student-a"))!;
            var path = current.ImagePaths[0].Path;
            switch (operation)
            {
                case "single": Assert.True((await service.RemoveImageFromRecordAsync(first.Id, "student-a", 0)).Success); break;
                case "many": Assert.True((await service.RemoveImagesFromRecordAsync(first.Id, "student-a", new() { path })).Success); break;
            }
            current = (await service.GetUploadRecordAsync(first.Id, "student-a"))!;
            Assert.NotEqual(revision, current.ContentRevision);
            revision = current.ContentRevision;
        }
        Assert.True((await service.RemoveImagesFromRecordAsync(first.Id, "student-a", new() { "already-removed" })).Success);
        Assert.Equal(revision, (await service.GetUploadRecordAsync(first.Id, "student-a"))!.ContentRevision);
    }
}
