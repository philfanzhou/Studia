using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.DependencyInjection;
using Moq;
using Ruoyu.Study.Student.Domain.Repositories;
using Ruoyu.Study.Student.Domain.Services;
using Ruoyu.Study.Student.Host.Services;
using Npgsql;
using Ruoyu.Study.Student.Database;
using Ruoyu.Study.Student.Database.Entities;
using Ruoyu.Study.Student.Database.Repositories;
using Ruoyu.Study.Student.Domain.Models;
using Xunit;

namespace Ruoyu.Study.Student.Domain.Tests;

public sealed class ContentRevisionPostgresTests
{
    private const string Previous = "20260930100000_AddUploadRecordRemovalTombstone";

    [Fact]
    public async Task LegacyUpgradeBackfillsOnceAndInitializerRepairsStampedMissingTrigger()
    {
        await using var db = await Fixture.CreateAsync(false);
        await using var context = db.Context();
        await context.GetService<IMigrator>().MigrateAsync(Previous);
        await db.ExecuteAsync("INSERT INTO image_upload_record(id,student_id,status,image_paths,image_rotations,comments,created_at,version) VALUES(@id,'s',2,'[\"A\"]','[90]','keep',now(),17)", new NpgsqlParameter("id", db.Id));
        // The scan fence column is retired by a later migration in the chain.
        var before = await db.ScalarAsync("SELECT (to_jsonb(r)-'processing_entered_at')::text FROM image_upload_record r WHERE id=@id", new NpgsqlParameter("id", db.Id));
        await context.Database.MigrateAsync();
        var revision = await db.RevisionAsync();
        Assert.NotEqual(Guid.Empty, revision);
        var after = await db.ScalarAsync("SELECT (to_jsonb(r)-'content_revision')::text FROM image_upload_record r WHERE id=@id", new NpgsqlParameter("id", db.Id));
        Assert.True(System.Text.Json.Nodes.JsonNode.DeepEquals(System.Text.Json.Nodes.JsonNode.Parse(before), System.Text.Json.Nodes.JsonNode.Parse(after)));
        await db.ExecuteAsync("DROP TRIGGER trg_upload_content_revision ON image_upload_record; ALTER TABLE image_upload_record ALTER COLUMN content_revision DROP DEFAULT");
        await DatabaseInitializer.InitializeAsync(context, NullLoggerFactory.Instance);
        await DatabaseInitializer.InitializeAsync(context, NullLoggerFactory.Instance);
        Assert.Equal(revision, await db.RevisionAsync());
        await db.ExecuteAsync("UPDATE image_upload_record SET image_paths='[\"B\"]' WHERE id=@id", new NpgsqlParameter("id", db.Id));
        Assert.NotEqual(revision, await db.RevisionAsync());
        Assert.Equal("17", await db.ScalarAsync("SELECT version::text FROM image_upload_record WHERE id=@id", new NpgsqlParameter("id", db.Id)));
    }


    [Fact]
    public async Task InvalidLegacyRotationPreflightReportsIdAndRollsBackEntireMigration()
    {
        await using var db = await Fixture.CreateAsync(false);
        await using var context = db.Context();
        await context.GetService<IMigrator>().MigrateAsync(Previous);
        await db.ExecuteAsync("INSERT INTO image_upload_record(id,student_id,status,image_paths,image_rotations,created_at,version) VALUES(@id,'s',1,'[]','[2147483648]',now(),7)", new NpgsqlParameter("id", db.Id));
        var error = await Assert.ThrowsAsync<PostgresException>(() => context.Database.MigrateAsync());
        Assert.Contains(db.Id.ToString(), error.MessageText);
        Assert.Equal("0", await db.ScalarAsync("SELECT count(*)::text FROM information_schema.columns WHERE table_name='image_upload_record' AND column_name='content_revision'"));
        Assert.Equal("13", await db.ScalarAsync("SELECT count(*)::text FROM \"__EFMigrationsHistory\""));
        Assert.Equal("[2147483648]", await db.ScalarAsync("SELECT image_rotations FROM image_upload_record WHERE id=@id", new NpgsqlParameter("id", db.Id)));
    }

    [Fact]
    public async Task CanceledMigrationWaitingForWriteLockLeavesHistoryAndSchemaUntouched()
    {
        await using var db = await Fixture.CreateAsync(false);
        await using var context = db.Context();
        await context.GetService<IMigrator>().MigrateAsync(Previous);
        await using var blocker = db.Context();
        await using var transaction = await blocker.Database.BeginTransactionAsync();
        await blocker.Database.ExecuteSqlRawAsync("LOCK TABLE image_upload_record IN ROW SHARE MODE");
        using var cancellation = new CancellationTokenSource(TimeSpan.FromMilliseconds(250));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => context.Database.MigrateAsync(cancellation.Token));
        await transaction.RollbackAsync();
        Assert.Equal("13", await db.ScalarAsync("SELECT count(*)::text FROM \"__EFMigrationsHistory\""));
        Assert.Equal("0", await db.ScalarAsync("SELECT count(*)::text FROM information_schema.columns WHERE table_name='image_upload_record' AND column_name='content_revision'"));
        Assert.Equal("0", await db.ScalarAsync("SELECT count(*)::text FROM pg_proc WHERE proname='set_upload_content_revision'"));
        await context.Database.MigrateAsync();
        await db.SeedAsync();
        Assert.NotEqual(Guid.Empty, await db.RevisionAsync());
    }

    [Fact]
    public async Task SqlAndLegacyWriterIdentityIncludesOrderTypeCaseStudentAndRotationButNotMetadata()
    {
        await using var db = await Fixture.CreateAsync();
        var forged = Guid.NewGuid();
        await db.ExecuteAsync("INSERT INTO image_upload_record(id,student_id,status,image_paths,image_rotations,created_at,version,content_revision) VALUES(@id,'s',1,'[\"A\",\"B\"]','[0,90]',now(),0,@forged)", new NpgsqlParameter("id", db.Id), new NpgsqlParameter("forged", forged));
        var revision = await db.RevisionAsync();
        Assert.NotEqual(forged, revision);
        foreach (var sql in new[] {
            "comments='metadata',return_reason='reason',status=2,updated_at=now(),version=version+1,content_revision=gen_random_uuid()",
            "image_paths='[ {\"type\":\"mistake\",\"path\":\"A\"}, {\"path\":\"B\"},null,3,{\"path\":\"\"}]',image_rotations='[0,90,\"ignored\"]'" })
        {
            await db.ExecuteAsync("UPDATE image_upload_record SET " + sql + " WHERE id=@id", new NpgsqlParameter("id", db.Id));
            Assert.Equal(revision, await db.RevisionAsync());
        }
        foreach (var sql in new[] { "image_paths='[\"a\",\"B\"]'", "image_paths='[\"B\",\"a\"]'", "image_paths='[{\"path\":\"B\",\"type\":\"homework\"},\"a\"]'", "image_rotations='[90,90]'", "student_id='S'", "image_paths='[\"A\",\"B\"]'" })
        {
            await db.ExecuteAsync("UPDATE image_upload_record SET " + sql + " WHERE id=@id", new NpgsqlParameter("id", db.Id));
            var next = await db.RevisionAsync(); Assert.NotEqual(revision, next); revision = next;
        }
    }

    public static IEnumerable<object[]> LegacyCases()
    {
        foreach (var raw in new[] { "", "\u0085\u00a0\u2000\u202f", "A", " \r\n\"A\" \t", "\"A\"", "[\"A\"]", "[ {\"path\":\"A\"} ]", "[null,3,{\"path\":null},true,\"\u00a0\",{\"path\":\"A\",\"type\":null}]", "[{\"type\":\"\",\"path\":\" A \"},{\"path\":\"B\",\"type\":\"Homework\"}]", "[\"A\\u0000B\"]", "[\"\\ud83d\\ude00\"]", "[\"😀\"]", "[{\"ignored\":\"\\ud800\",\"path\":\"A\"}]", "null", "7", "{broken", new string('[',65)+"0"+new string(']',65) })
            foreach (var rotations in new[] { "[]", "[0,-2147483648,2147483647,\"ignored\",null]", "invalid", "null", "\u00a0" }) yield return new object[] { raw, rotations };
    }

    [Theory]
    [MemberData(nameof(LegacyCases))]
    public async Task SqlProjectionMatchesRepositoryAcceptedLegacyMeaning(string paths, string rotations)
    {
        await using var db = await Fixture.CreateAsync();
        await db.ExecuteAsync("INSERT INTO image_upload_record(id,student_id,status,image_paths,image_rotations,created_at,version) VALUES(@id,'s',1,@paths,@rotations,now(),0)", new NpgsqlParameter("id", db.Id), new NpgsqlParameter("paths", paths), new NpgsqlParameter("rotations", rotations));
        await using var context = db.Context();
        var model = (await new ImageUploadRecordRepository(context).GetByIdAsync(db.Id))!;
        var serialized = JsonSerializer.Serialize(model.ImagePaths, new JsonSerializerOptions { PropertyNamingPolicy=JsonNamingPolicy.CamelCase });
        var revision = model.ContentRevision;
        await db.ExecuteAsync("UPDATE image_upload_record SET image_paths=@paths,image_rotations=@rotations WHERE id=@id", new NpgsqlParameter("id", db.Id), new NpgsqlParameter("paths", serialized), new NpgsqlParameter("rotations", JsonSerializer.Serialize(model.ImageRotations)));
        Assert.Equal(revision, await db.RevisionAsync());
    }

    [Theory]
    [InlineData("[1.0]")]
    [InlineData("[1e0]")]
    [InlineData("[-2147483649]")]
    public async Task InvalidRotationWriteIsAtomic(string rotations)
    {
        await using var db = await Fixture.CreateAsync();
        await db.SeedAsync();
        var revision = await db.RevisionAsync();
        await Assert.ThrowsAsync<PostgresException>(() => db.ExecuteAsync("UPDATE image_upload_record SET image_paths='[\"new\"]',image_rotations=@rotations WHERE id=@id", new NpgsqlParameter("id", db.Id), new NpgsqlParameter("rotations", rotations)));
        Assert.Equal(revision, await db.RevisionAsync());
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task TwoContextVersionCompetitionPublishesOnlyWinner(bool content)
    {
        await using var db = await Fixture.CreateAsync(); await db.SeedAsync();
        await using var left = db.Context(); await using var right = db.Context();
        var lr = new ImageUploadRecordRepository(left); var rr = new ImageUploadRecordRepository(right);
        var a = (await lr.GetByIdAsync(db.Id))!; var b = (await rr.GetByIdAsync(db.Id))!;
        var original = a.ContentRevision;
        if (content) { a.ImagePaths[0].Path="winner"; b.ImagePaths[0].Path="loser"; }
        else { a.Comments="winner"; b.Comments="loser"; }
        await lr.UpdateAsync(a); await rr.UpdateAsync(b);
        await left.SaveChangesAsync();
        Assert.Equal(1,a.Version);
        Assert.Equal(content, original != a.ContentRevision);
        await Assert.ThrowsAsync<DbUpdateConcurrencyException>(() => right.SaveChangesAsync());
        Assert.Equal(original,b.ContentRevision);
        Assert.Equal(a.ContentRevision,await db.RevisionAsync());
        await using var fresh = db.Context(); var result=(await new ImageUploadRecordRepository(fresh).GetByIdAsync(db.Id))!;
        Assert.Equal("winner",content?result.ImagePaths[0].Path:result.Comments);
    }

    [Fact]
    public async Task RollbackCancellationAndDownLeaveNoPartialPublication()
    {
        await using var db = await Fixture.CreateAsync(); await db.SeedAsync(); var original=await db.RevisionAsync();
        await using var context=db.Context();
        await using (var transaction=await context.Database.BeginTransactionAsync())
        {
            await context.Database.ExecuteSqlRawAsync("UPDATE image_upload_record SET image_paths='[\"new\"]'");
            await transaction.RollbackAsync();
        }
        Assert.Equal(original,await db.RevisionAsync());
        using var canceled=new CancellationTokenSource(); canceled.Cancel();
        var repo=new ImageUploadRecordRepository(context); var model=(await repo.GetByIdAsync(db.Id))!; model.ImagePaths[0].Path="cancel"; await repo.UpdateAsync(model);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(()=>context.SaveChangesAsync(canceled.Token));
        Assert.Equal(original,await db.RevisionAsync()); Assert.Equal(original,model.ContentRevision);
        context.ChangeTracker.Clear();
        await context.GetService<IMigrator>().MigrateAsync(Previous);
        Assert.Equal("[\"A\"]",await db.ScalarAsync("SELECT image_paths FROM image_upload_record WHERE id=@id",new NpgsqlParameter("id",db.Id)));
        await context.Database.MigrateAsync(); Assert.NotEqual(Guid.Empty,await db.RevisionAsync());
    }

    [Fact]
    public async Task GeneratedValuesReachOriginalModelAndAllReadDtosAfterEachSave()
    {
        await using var db=await Fixture.CreateAsync(); await using var context=db.Context(); var repo=new ImageUploadRecordRepository(context);
        var model=new ImageUploadRecordModel { Id=db.Id,StudentId="s",Status=2,ImagePaths=new(){new(){Path="A"}},ContentRevision=Guid.NewGuid() };
        await context.SeedUploadAsync(model); await context.SaveChangesAsync(); Assert.Equal(await db.RevisionAsync(),model.ContentRevision);
        var first=model.ContentRevision;
        model.Status=1; await repo.UpdateAsync(model); await context.SaveChangesAsync(); Assert.Equal(first,model.ContentRevision); Assert.Equal(1,model.Version);
        model.ImagePaths[0].Type="homework"; await repo.UpdateAsync(model); await context.SaveChangesAsync(); Assert.NotEqual(first,model.ContentRevision); Assert.Equal(2,model.Version);
        model.Status=2; await repo.UpdateAsync(model); await context.SaveChangesAsync();
        Assert.Equal(model.ContentRevision,Assert.Single((await repo.GetListAsync("s",0,1,50)).Items).ContentRevision);
        Assert.Equal(model.ContentRevision,(await repo.GetByIdAsync(model.Id))!.ContentRevision);
    }

    [Fact]
    public async Task ClassificationWorkerTwoSavesPreserveActualChangedTypeAndRefreshVersion()
    {
        await using var db = await Fixture.CreateAsync();
        await db.SeedAsync();
        var original = await db.RevisionAsync();
        var classifier = new Mock<IImageClassifier>();
        classifier.Setup(x => x.ClassifyAsync("s", It.IsAny<List<ImagePathEntry>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new ClassifyResult { Success = true, ClassifiedImages = new() { new() { Path = "A", Type = "homework" } } });
        var services = new ServiceCollection();
        services.AddScoped(_ => db.Context());
        services.AddScoped<IImageUploadRecordRepository, ImageUploadRecordRepository>();
        services.AddScoped<IUnitOfWork, UnitOfWork>();
        services.AddSingleton(classifier.Object);
        using var provider = services.BuildServiceProvider();
        var worker = new ImageClassificationWorker(provider, new UploadAnalysisQueue(), NullLogger<ImageClassificationWorker>.Instance);
        await worker.StartAsync(CancellationToken.None);
        var deadline = DateTimeOffset.UtcNow.AddSeconds(10);
        while (DateTimeOffset.UtcNow < deadline && await db.ScalarAsync("SELECT version::text FROM image_upload_record WHERE id=@id", new NpgsqlParameter("id", db.Id)) != "2")
            await Task.Delay(25);
        await worker.StopAsync(CancellationToken.None);
        await using var fresh = db.Context();
        var result = (await new ImageUploadRecordRepository(fresh).GetByIdAsync(db.Id))!;
        Assert.Equal(2, result.Version);
        Assert.Equal(2, result.Status);
        Assert.Equal("homework", result.ImagePaths[0].Type);
        Assert.NotEqual(original, result.ContentRevision);
        Assert.Equal(result.ContentRevision, await db.RevisionAsync());
    }

    private sealed class Fixture : IAsyncDisposable
    {
        private readonly string _admin,_name,_connection;
        public Guid Id { get; }=Guid.NewGuid();
        private Fixture(string admin,string name) { _admin=admin;_name=name;_connection=new NpgsqlConnectionStringBuilder(admin){Database=name}.ConnectionString; }
        public static async Task<Fixture> CreateAsync(bool migrate=true)
        {
            var admin=Environment.GetEnvironmentVariable("STUDENT_SCAN_TEST_CONNECTION") ?? throw new InvalidOperationException("STUDENT_SCAN_TEST_CONNECTION is required.");
            var name="student_revision_"+Guid.NewGuid().ToString("N"); await using var connection=new NpgsqlConnection(admin); await connection.OpenAsync();
            await using var command=new NpgsqlCommand($"CREATE DATABASE \"{name}\"",connection); await command.ExecuteNonQueryAsync();
            var db=new Fixture(admin,name); if(migrate){await using var context=db.Context();await context.Database.MigrateAsync();}return db;
        }
        public StudentDbContext Context()=>new(new DbContextOptionsBuilder<StudentDbContext>().UseNpgsql(_connection).Options);
        public Task SeedAsync()=>ExecuteAsync("INSERT INTO image_upload_record(id,student_id,status,image_paths,image_rotations,created_at,version) VALUES(@id,'s',1,'[\"A\"]','[]',now(),0)",new NpgsqlParameter("id",Id));
        public async Task ExecuteAsync(string sql,params NpgsqlParameter[] args){await using var c=new NpgsqlConnection(_connection);await c.OpenAsync();await using var cmd=new NpgsqlCommand(sql,c);cmd.Parameters.AddRange(args);await cmd.ExecuteNonQueryAsync();}
        public async Task<string> ScalarAsync(string sql,params NpgsqlParameter[] args){await using var c=new NpgsqlConnection(_connection);await c.OpenAsync();await using var cmd=new NpgsqlCommand(sql,c);cmd.Parameters.AddRange(args);return (await cmd.ExecuteScalarAsync())?.ToString()??"";}
        public async Task<Guid> RevisionAsync()=>Guid.Parse(await ScalarAsync("SELECT content_revision::text FROM image_upload_record WHERE id=@id",new NpgsqlParameter("id",Id)));
        public async ValueTask DisposeAsync(){NpgsqlConnection.ClearAllPools();await using var c=new NpgsqlConnection(_admin);await c.OpenAsync();await using var cmd=new NpgsqlCommand($"DROP DATABASE \"{_name}\" WITH (FORCE)",c);await cmd.ExecuteNonQueryAsync();}
    }
}
