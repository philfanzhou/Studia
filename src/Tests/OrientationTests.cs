using ImageProcessing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Ruoyu.Study.Common.Oss;
using Ruoyu.Study.Student.Database;
using Xunit;
using System.Security.Cryptography;

namespace Ruoyu.Study.Student.Domain.Tests;

public sealed class OrientationTests
{
    [Fact]
    public async Task TutoringCommitsHoldsThenRebuildsTheTurnFromThePublishedFile()
    {
        await using var fixture = await StudentPostgresFixture.CreateAsync();
        await using var db = fixture.Context();
        var student = new Ruoyu.Study.Student.Database.Entities.StudentProfileEntity { Name="synthetic", Grade=7 };
        db.StudentProfiles.Add(student);
        await db.SaveChangesAsync();
        var config = new ConfigurationBuilder().AddInMemoryCollection(
            new Dictionary<string,string?> { ["Orientation:Enabled"]="true" }).Build();
        var store = new TutoringStore(db,new SharedOriginalStore(db,fixture.Oss.Object,config));
        var queue = new OrientationQueue(fixture.Connection,90);
        using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        var bytes = SharedOriginalHttpTests.Png;
        var photo = "data:image/png;base64," + Convert.ToBase64String([..bytes,1]);
        var admission = store.AdmitAsync(student.Id,Guid.NewGuid(),null,null,
            [new("user","first",photo),new("user","second",photo)],"ai-tutor",limit.Token);
        ImageAttempt? claim;
        while ((claim = await queue.ClaimAsync(limit.Token)) == null)
        {
            if (admission.IsCompleted) await admission;
            await Task.Delay(25,limit.Token);
        }
        Assert.False(admission.IsCompleted);
        await using var writer = fixture.Context();
        var output = new OutputInfo("image/png",1,1,bytes.Length,Convert.ToHexStringLower(SHA256.HashData(bytes)),"png");
        var files = new OrientationFiles(writer,fixture.Oss.Object,new OssOptions(),config);
        var published = await files.StageAsync(claim,output,bytes,limit.Token);
        Assert.True(await queue.CompleteAsync(claim,new OrientationResult("uncertain",null,1,1,true,output,null,null),
            published,limit.Token));
        var turn = await admission;
        Assert.Equal(2,turn.Messages.Count);
        Assert.All(turn.Messages,m => Assert.Equal("data:image/png;base64," + Convert.ToBase64String(bytes),m.Image));
    }

    [Fact]
    public async Task LostLeaseRejectsLatePublisherAndCrashLeavesOnlyOneCurrentFile()
    {
        await using var fixture = await StudentPostgresFixture.CreateAsync();
        await using var db = fixture.Context();
        var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string,string?> { ["Orientation:Enabled"]="true" }).Build();
        var originals = new SharedOriginalStore(db,fixture.Oss.Object,config);
        var id = Guid.NewGuid();
        var bytes = SharedOriginalHttpTests.Png;
        var image = await originals.HoldAsync("student","chat",id,[..bytes,1],default);
        var queue = new OrientationQueue(fixture.Connection,90);
        Assert.Equal("pending",await originals.ProcessingAsync("student",image.ImageId,1,default));
        Assert.Null(await originals.ProcessingAsync("another",image.ImageId,1,default));
        var attempts = await Task.WhenAll(queue.ClaimAsync(default),queue.ClaimAsync(default));
        var first = Assert.Single(attempts.Where(a => a != null))!;
        var hash = Convert.ToHexStringLower(SHA256.HashData(bytes));
        var output = new OutputInfo("image/png",1,1,bytes.Length,hash,"png");
        var files = new OrientationFiles(db,fixture.Oss.Object,new OssOptions(),config);
        var abandoned = await files.StageAsync(first,output,bytes,default);
        var result = new OrientationResult("rotated",90,1,1,false,output,null,null);
        await db.Database.ExecuteSqlRawAsync("UPDATE image SET processing_until=now()-interval '1 second'");
        Assert.False(await queue.CompleteAsync(first,result,abandoned,default));
        var second = (await queue.ClaimAsync(default))!;
        Assert.NotEqual(first.Token,second.Token);
        Assert.Equal(first.Operation,second.Operation);
        await queue.FailAsync(second,new OrientationError("busy",2),default);
        Assert.Null(await queue.ClaimAsync(default));
        await db.Database.ExecuteSqlRawAsync("UPDATE image SET next_retry_at=now()");
        var third = (await queue.ClaimAsync(default))!;
        Assert.Equal(0,third.Retries);
        await queue.FailAsync(third,new OrientationError("service"),default);
        await queue.RecoverAsync(DateTime.UtcNow.AddMinutes(-1), default);
        var winner = (await queue.ClaimAsync(default))!;
        Assert.Equal(1,winner.Retries);
        var file = await files.StageAsync(winner,output,bytes,default);
        Assert.True(await queue.CompleteAsync(winner,result,file,default));
        Assert.False(await queue.CompleteAsync(first,result,abandoned,default));
        Assert.Null(await queue.ClaimAsync(default));
        var current = (await originals.HeldAsync("student","chat",id,image.ImageId,default))!;
        Assert.Equal(2,current.Revision);
        Assert.Null(await originals.ProcessingAsync("student",image.ImageId,1,default));
        Assert.Equal("complete",await originals.ProcessingAsync("student",image.ImageId,2,default));
        Assert.Equal(image.UploadSha256,current.UploadSha256);
        Assert.Equal(hash,current.Sha256);
        await db.Database.ExecuteSqlRawAsync("UPDATE image_file SET retired_at=now()-interval '2 hours' WHERE retired_at IS NOT NULL");
        await originals.CollectAsync(default);
        Assert.Equal(1L,await fixture.ScalarAsync<long>("SELECT count(*) FROM image_file"));
        Assert.Equal(bytes,await originals.VerifiedBytesAsync(current,default));
    }
}
