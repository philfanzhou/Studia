using Ruoyu.Study.Student.Database;
using Xunit;

namespace Ruoyu.Study.Student.Domain.Tests;

/// <summary>An upload object is deleted only when no current upload record references its exact key.</summary>
public sealed class SourceObjectProtectionPostgresTests
{
    [Fact]
    public async Task DeletingOneRecordRetainsAnObjectAnotherCurrentRecordStillReferencesAsync()
    {
        await using var f = await StudentPostgresFixture.CreateAsync();
        await f.SeedAsync(["uploads/Shared.jpg"]);
        var other = await f.SeedAsync(["uploads/Shared.jpg"], status: 5);
        await using var context = f.Context();

        Assert.True(await f.Domain(context).DeleteUploadRecordAsync(other.Id, "student-a"));

        Assert.Empty(f.Deletes);
        Assert.True(await f.Files.ObjectExistsAsync("uploads/Shared.jpg"));
    }

    [Fact]
    public async Task ReferencedKeysSurviveAndCaseDistinctKeysDoNotAliasAsync()
    {
        await using var f = await StudentPostgresFixture.CreateAsync();
        var current = await f.SeedAsync(["uploads/current.jpg"], status: 5);
        await f.SeedAsync(["uploads/CURRENT.jpg"], status: 5);
        await using var context = f.Context();
        var lowerBytes = System.Text.Encoding.UTF8.GetBytes("Full source bytes for uploads/current.jpg");

        Assert.False(await f.Protection(context).DeleteIfUnreferencedAsync("uploads/current.jpg", f.Oss.Object));
        await f.SqlAsync("DELETE FROM image_upload_record WHERE image_paths LIKE '%uploads/CURRENT.jpg%'");
        Assert.True(await f.Protection(context).DeleteIfUnreferencedAsync("uploads/CURRENT.jpg", f.Oss.Object));

        Assert.False(await f.Files.ObjectExistsAsync("uploads/CURRENT.jpg"));
        await Assert.ThrowsAsync<FileNotFoundException>(() => f.Files.DownloadAsync("uploads/CURRENT.jpg"));
        Assert.True(await f.Files.ObjectExistsAsync(current.ImagePaths[0].Path));
        Assert.Equal(lowerBytes, await File.ReadAllBytesAsync(f.Files.GetFilePath(current.ImagePaths[0].Path)));
    }

    [Fact]
    public async Task InUseObjectLockDefersDeletionUntilTheTransactionEnds()
    {
        await using var fixture = await StudentPostgresFixture.CreateAsync();
        var record = await fixture.SeedAsync(status: 5);
        var key = record.ImagePaths[0].Path;
        await fixture.SqlAsync($"DELETE FROM image_upload_record WHERE id='{record.Id}'");
        await using var context = fixture.Context();
        var protection = fixture.Protection(context);

        await using (var transaction = await context.Database.BeginTransactionAsync())
        {
            await SourceObjectLocks.AcquireAsync(context, [key], default);
            Assert.False(await protection.DeleteIfUnreferencedAsync(key, fixture.Oss.Object));
            Assert.Empty(fixture.Deletes);
        }

        Assert.True(await protection.DeleteIfUnreferencedAsync(key, fixture.Oss.Object));
    }

    [Fact]
    public async Task CancellationDeleteFailureAndDatabaseFailureNeverReleaseObjectsAsync()
    {
        await using var f = await StudentPostgresFixture.CreateAsync();
        var record = await f.SeedAsync(status: 5);
        var key = record.ImagePaths[0].Path;
        await f.SqlAsync($"DELETE FROM image_upload_record WHERE id='{record.Id}'");
        await using var context = f.Context();
        var protection = f.Protection(context);

        using var cancelled = new CancellationTokenSource();
        cancelled.Cancel();
        Assert.False(await protection.DeleteIfUnreferencedAsync(key, f.Oss.Object, cancelled.Token));
        Assert.Empty(f.Deletes);

        f.FailDelete = true;
        Assert.False(await protection.DeleteIfUnreferencedAsync(key, f.Oss.Object));
        Assert.True(await f.Files.ObjectExistsAsync(key));
        f.FailDelete = false;

        await f.SqlAsync("ALTER TABLE image_upload_record RENAME TO unavailable_upload_record");
        Assert.False(await protection.DeleteIfUnreferencedAsync(key, f.Oss.Object));
        Assert.Single(f.Deletes);
        Assert.True(await f.Files.ObjectExistsAsync(key));
    }
}
