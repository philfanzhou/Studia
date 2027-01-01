using Microsoft.EntityFrameworkCore;
using Ruoyu.Study.Student.Database;
using Xunit;

namespace Ruoyu.Study.Student.Domain.Tests;

public sealed class OriginalRevisionTests
{
    [Fact]
    public async Task RotationFencesStaleResultsAndPreservesUploadIdentity()
    {
        await using var fixture = await StudentPostgresFixture.CreateAsync();
        await using var db = fixture.Context();
        var store = new SharedOriginalStore(db, fixture.Oss.Object);
        var owner = Guid.NewGuid();
        var request = Guid.NewGuid();
        var first = SharedOriginalHttpTests.Png;
        byte[] next = [..first, 1];
        var original = await store.HoldAsync("student", "chat", owner, first, default, request);
        var id = original.ImageId;
        Assert.Matches("^uploads/originals/[0-9a-f]{32}\\.png$", original.ObjectKey);
        Assert.Equal(original, await store.ReplaceAsync("student", "chat", owner, id, 1, first, default));
        Assert.Null(await store.ReplaceAsync("other", "chat", owner, id, 1, next, default));
        var updated = await store.ReplaceAsync("student", "chat", owner, id, 1, next, default);
        Assert.NotNull(updated);
        Assert.Equal(2, updated.Revision);
        Assert.NotEqual(original.Sha256, updated.Sha256);
        Assert.Equal(original.Sha256, updated.UploadSha256);
        Assert.Equal(updated, await store.HoldAsync("student", "chat", owner, first, default, request));
        await Assert.ThrowsAsync<OriginalConflict>(() => store.HoldAsync("student", "chat", owner, next, default, request));
        await Assert.ThrowsAsync<OriginalConflict>(() => store.HoldAsync("student", "chat", owner, first, default, Guid.NewGuid()));
        await Assert.ThrowsAsync<OriginalConflict>(() => store.ReplaceAsync("student", "chat", owner, id, 1, first, default));
        await db.Database.ExecuteSqlRawAsync("UPDATE image_file SET retired_at=now()-interval '2 hours' WHERE retired_at IS NOT NULL");
        await store.CollectAsync(default);
        Assert.Equal(next, await store.VerifiedBytesAsync(updated, default));
        Assert.Equal(1L, await fixture.ScalarAsync<long>("SELECT count(*) FROM image_file"));
        Assert.Equal(0L, await fixture.ScalarAsync<long>("SELECT count(*) FROM image_candidate"));
        var independent = await store.HoldAsync("student", "chat", owner, next, default, Guid.NewGuid());
        Assert.NotEqual(id, independent.ImageId);
        Assert.Equal(updated.Sha256, independent.Sha256);
    }
}
