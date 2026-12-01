using ImageMagick;
using System.Collections.Concurrent;
using System.Security.Cryptography;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using Npgsql;
using Ruoyu.Study.Common.Oss;
using Ruoyu.Study.Student.Database;
using Ruoyu.Study.Student.Database.Entities;
using Ruoyu.Study.Student.Database.Repositories;
using Ruoyu.Study.Student.Domain.Models;
using Ruoyu.Study.Student.Domain.Repositories;
using Ruoyu.Study.Student.Domain.Services;
using Xunit;
using Ruoyu.Study.TestFixtures;

namespace Ruoyu.Study.Student.Domain.Tests;

public sealed class ImageObjectWritesPostgresTests
{
    public static IEnumerable<object[]> MalformedBigTiff() => BigTiffFixture.Malformed();
    public static IEnumerable<object[]> Pictures() => BigTiffFixture.Pictures();

    [Theory]
    [MemberData(nameof(MalformedBigTiff))]
    public async Task MalformedBigTiff_RotationPreservesObjectRecordAndFingerprint(byte[] bytes)
    {
        await using var fixture = await Fixture.CreateAsync();
        await using var context = fixture.CreateContext();
        var id = await fixture.SeedAsync(context, bytes: bytes);
        var before = (await new ImageUploadRecordRepository(context).GetByIdAsync(id))!;
        Assert.False(await fixture.Service(context).RotateUploadImageAsync(id, "student-a", 0, 90));
        Assert.Empty(fixture.Writes);
        Assert.Empty(fixture.Deletes);
        Assert.Equal(bytes, fixture.Objects[Fixture.Legacy]);
        Assert.Empty(context.ChangeTracker.Entries());
        Assert.Equal(0, await context.SaveChangesAsync());
        await using var fresh = fixture.CreateContext();
        var after = (await new ImageUploadRecordRepository(fresh).GetByIdAsync(id))!;
        Assert.Equal(before.ContentRevision, after.ContentRevision);
        Assert.Equal(before.Version, after.Version);
        Assert.Equal(before.UpdatedAt, after.UpdatedAt);
        Assert.Equal(before.Status, after.Status);
        Assert.Equal(Fixture.Legacy, after.ImagePaths[0].Path);
        Assert.Equal("homework", after.ImagePaths[0].Type);
        var fingerprint = Assert.Single(await fresh.Set<ImageFingerprintEntity>().ToListAsync());
        Assert.Equal(Fixture.Legacy, fingerprint.OssPath);
        Assert.Equal(Hash(bytes), fingerprint.Hash);
    }

    [Theory]
    [MemberData(nameof(Pictures))]
    public async Task SupportedPictures_RotationProducesCompatibleJpegAndRetainsOriginal(byte[] bytes)
    {
        await using var fixture = await Fixture.CreateAsync();
        await using var context = fixture.CreateContext();
        var id = await fixture.SeedAsync(context, bytes: bytes);
        Assert.True(await fixture.Service(context).RotateUploadImageAsync(id, "student-a", 0, 90));
        using var expected = RasterFixture.Read(bytes);
        expected.Rotate(90);
        expected.Quality = expected.Format == MagickFormat.Jpeg ? expected.Quality : 75;
        using var jpeg = new MemoryStream();
        await expected.WriteAsync(jpeg, MagickFormat.Jpeg);
        RasterFixture.AssertJpeg(fixture.Objects[Assert.Single(fixture.Writes)], jpeg.ToArray());
        Assert.Equal(bytes, fixture.Objects[Fixture.Legacy]);
        await AssertPublishedAsync(fixture, id);
    }

    [Theory]
    [InlineData(90)]
    [InlineData(180)]
    [InlineData(270)]
    [InlineData(-90)]
    public async Task Rotation_ReplacesOnlyCurrentFingerprintAndRetainsLegacyBytes(int angle)
    {
        await using var fixture = await Fixture.CreateAsync();
        await using var context = fixture.CreateContext();
        var id = await fixture.SeedAsync(context);
        var other = await fixture.SeedAsync(context, "student-b");
        var legacy = fixture.Objects[Fixture.Legacy];
        var service = fixture.Service(context);
        Assert.True(await service.RotateUploadImageAsync(id, "student-a", 0, angle));
        await using var fresh = fixture.CreateContext();
        var record = await new ImageUploadRecordRepository(fresh).GetByIdAsync(id);
        var path = record!.ImagePaths[0].Path;
        Assert.NotEqual(Fixture.Legacy, path);
        Assert.Equal("homework", record.ImagePaths[0].Type);
        Assert.Equal(legacy, fixture.Objects[Fixture.Legacy]);
        Assert.DoesNotContain(Fixture.Legacy, fixture.Deletes);
        Assert.Equal(Fixture.Legacy, (await fresh.Set<ImageFingerprintEntity>().SingleAsync(e => e.UploadRecordId == other)).OssPath);
        using var expected = new MagickImage(legacy);
        expected.Rotate(angle == -90 ? 270 : angle);
        using var actual = new MagickImage(fixture.Objects[path]);
        Assert.Equal(expected.Width, actual.Width);
        Assert.Equal(expected.Height, actual.Height);
        using var expectedStream = new MemoryStream();
        await expected.WriteAsync(expectedStream, MagickFormat.Jpeg);
        RasterFixture.AssertJpeg(fixture.Objects[path], expectedStream.ToArray());
        await AssertPublishedAsync(fixture, id);
        Assert.Contains(fixture.Observations, text => text.Contains("OldObjectMayHaveInflightReferences"));
        Assert.DoesNotContain(fixture.Observations, text => text.Contains(Fixture.Legacy) || text.Contains(Hash(legacy)));
    }

    [Fact]
    public async Task Validation_RejectsBeforeOssAndZeroDegreesRemainsNoOp()
    {
        await using var fixture = await Fixture.CreateAsync();
        await using var context = fixture.CreateContext();
        var id = await fixture.SeedAsync(context);
        var service = fixture.Service(context);
        Assert.False(await service.RotateUploadImageAsync(id, "wrong-student", 0, 90));
        Assert.False(await service.RotateUploadImageAsync(id, "student-a", -1, 90));
        Assert.False(await service.RotateUploadImageAsync(id, "student-a", 1, 90));
        Assert.False(await service.RotateUploadImageAsync(id, "student-a", 0, 45));
        Assert.True(await service.RotateUploadImageAsync(id, "student-a", 0, 360));
        var record = (await service.GetUploadRecordAsync(id, "student-a"))!;
        record.Status = (int)UploadStatus.Processing;
        await new ImageUploadRecordRepository(context).UpdateAsync(record);
        await context.SaveChangesAsync();
        Assert.False(await service.RotateUploadImageAsync(id, "student-a", 0, 90));
        Assert.True(await service.RotateUploadImageAsync(id, "student-a", 0, 0));
        Assert.Empty(fixture.Writes);
        Assert.Empty(fixture.Downloads);
    }

    [Fact]
    public async Task EveryRemovalPathPublishesRealRevisions()
    {
        await using var fixture = await Fixture.CreateAsync();
        await using var context = fixture.CreateContext();
        var service = fixture.Service(context);
        var entries = Enumerable.Range(1, 6).Select(i => new ImagePathEntry { Path = fixture.Stage(Jpeg(i)), Type = "homework" }).ToList();
        var first = new ImageUploadRecordModel { Id = Guid.NewGuid(), StudentId = "student-a",
            Status = (int)UploadStatus.Returned, ImagePaths = entries, CreatedAt = DateTimeOffset.UtcNow };
        await context.SeedUploadAsync(first);
        await context.SaveChangesAsync();
        first = (await service.GetUploadRecordAsync(first.Id, first.StudentId))!;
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
        Assert.True(await service.RotateUploadImageAsync(first.Id, "student-a", 0, 0));
        Assert.Equal(revision, (await service.GetUploadRecordAsync(first.Id, "student-a"))!.ContentRevision);
    }

    [Theory]
    [InlineData("oss")]
    [InlineData("fingerprint")]
    [InlineData("record")]
    [InlineData("save-before")]
    [InlineData("save-after")]
    [InlineData("cancel")]
    [InlineData("download")]
    [InlineData("remove-fingerprint")]
    public async Task FailedRotation_KeepsStoredRecordConsistent(string stage)
    {
        await using var fixture = await Fixture.CreateAsync();
        await using var context = fixture.CreateContext();
        var id = await fixture.SeedAsync(context);
        var before = fixture.Objects[Fixture.Legacy];
        fixture.Fault = stage;
        var service = fixture.Service(context);
        Assert.False(await service.RotateUploadImageAsync(id, "student-a", 0, 90));
        Assert.DoesNotContain(context.ChangeTracker.Entries(), entry => entry.State is EntityState.Added or EntityState.Modified or EntityState.Deleted);
        fixture.Fault = null;
        Assert.Equal(0, await context.SaveChangesAsync());
        Assert.Equal(before, fixture.Objects[Fixture.Legacy]);
        Assert.DoesNotContain(Fixture.Legacy, fixture.Deletes);
        await using var fresh = fixture.CreateContext();
        var records = await fresh.ImageUploadRecords.ToListAsync();
        var fingerprints = await fresh.Set<ImageFingerprintEntity>().ToListAsync();
        if (stage == "save-after")
        {
            Assert.Single(records);
            Assert.Single(fingerprints);
            Assert.All(fingerprints, fp => Assert.Equal(Hash(fixture.Objects[fp.OssPath]), fp.Hash));
        }
        else
        {
            Assert.Single(records);
            Assert.Equal(Fixture.Legacy, Assert.Single(fingerprints).OssPath);
            Assert.Equal(Fixture.Legacy, (await new ImageUploadRecordRepository(fresh).GetByIdAsync(id))!.ImagePaths[0].Path);
        }
        if (stage is "save-before" or "save-after" or "cancel")
        {
            Assert.All(fixture.Writes, path => Assert.True(fixture.Objects.ContainsKey(path)));
            Assert.Contains(fixture.Observations, text => text.Contains("CommitOutcomeNotConfirmed"));
            Assert.Empty(fixture.Deletes);
        }
        if (stage == "save-after")
            foreach (var record in records) await AssertPublishedAsync(fixture, record.Id);
    }

    [Fact]
    public async Task PreCommitFailure_WhenCandidateCleanupAlsoFails_LeavesSafeObservationAndNoPublication()
    {
        await using var fixture = await Fixture.CreateAsync();
        await using var context = fixture.CreateContext();
        var id = await fixture.SeedAsync(context);
        fixture.Fault = "fingerprint";
        fixture.FailDelete = true;
        Assert.False(await fixture.Service(context).RotateUploadImageAsync(id, "student-a", 0, 90));
        Assert.All(fixture.Writes, path => Assert.True(fixture.Objects.ContainsKey(path)));
        Assert.Contains(fixture.Observations, text => text.Contains("UnpublishedCandidateCleanupFailed"));
        Assert.DoesNotContain(fixture.Observations, text => fixture.Writes.Any(text.Contains));
        await AssertPublishedAsync(fixture, id);
    }

    [Fact]
    public async Task ConcurrentRotations_OnlyVersionWinnerPublishesAndBothOldAndWinnerBytesSurvive()
    {
        await using var fixture = await Fixture.CreateAsync();
        await using (var seed = fixture.CreateContext()) await fixture.SeedAsync(seed);
        await using var left = fixture.CreateContext();
        await using var right = fixture.CreateContext();
        var id = await left.ImageUploadRecords.Select(e => e.Id).SingleAsync();
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var arrived = 0;
        fixture.BeforeSave = async () =>
        {
            if (Interlocked.Increment(ref arrived) == 2) gate.SetResult();
            await gate.Task.WaitAsync(TimeSpan.FromSeconds(20));
        };
        var outcomes = await Task.WhenAll(fixture.Service(left).RotateUploadImageAsync(id, "student-a", 0, 90),
            fixture.Service(right).RotateUploadImageAsync(id, "student-a", 0, 180));
        Assert.Single(outcomes.Where(x => x));
        Assert.Equal(2, fixture.Writes.Distinct().Count());
        Assert.Empty(fixture.Deletes);
        Assert.True(fixture.Objects.ContainsKey(Fixture.Legacy));
        await AssertPublishedAsync(fixture, id);
        Assert.Empty((outcomes[0] ? right : left).ChangeTracker.Entries());
    }

    [Fact]
    public async Task RotationRacesProcessingTransition_LateEditCannotPublish()
    {
        await using var fixture = await Fixture.CreateAsync();
        await using (var seed = fixture.CreateContext()) await fixture.SeedAsync(seed);
        await using var edit = fixture.CreateContext();
        var id = await edit.ImageUploadRecords.Select(e => e.Id).SingleAsync();
        fixture.BeforeSave = async () =>
        {
            await using var worker = fixture.CreateContext();
            var repository = new ImageUploadRecordRepository(worker);
            var record = (await repository.GetByIdAsync(id))!;
            record.Status = (int)UploadStatus.Processing;
            await repository.UpdateAsync(record);
            await worker.SaveChangesAsync();
        };
        Assert.False(await fixture.Service(edit).RotateUploadImageAsync(id, "student-a", 0, 90));
        Assert.Empty(edit.ChangeTracker.Entries());
        await using var fresh = fixture.CreateContext();
        Assert.Equal((int)UploadStatus.Processing, (await fresh.ImageUploadRecords.SingleAsync()).Status);
        Assert.Equal(Fixture.Legacy, (await fresh.Set<ImageFingerprintEntity>().SingleAsync()).OssPath);
        Assert.Empty(fixture.Deletes);
        await AssertPublishedAsync(fixture, id);
    }

    private static async Task AssertPublishedAsync(Fixture fixture, Guid id)
    {
        await using var fresh = fixture.CreateContext();
        var record = (await new ImageUploadRecordRepository(fresh).GetByIdAsync(id))!;
        Assert.NotEqual(Guid.Empty, record.ContentRevision);
        var fingerprints = await fresh.Set<ImageFingerprintEntity>().Where(e => e.UploadRecordId == id).ToListAsync();
        Assert.Equal(record.ImagePaths.Count, fingerprints.Count);
        foreach (var entry in record.ImagePaths)
            Assert.Equal(Hash(fixture.Objects[entry.Path]), Assert.Single(fingerprints.Where(e => e.OssPath == entry.Path)).Hash);
    }

    private static string Hash(byte[] bytes) => Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();

    private static byte[] Jpeg(int variant)
    {
        using var image = RasterFixture.Create(13, 7, 0, 0, (byte)(variant * 35));
        using var stream = new MemoryStream();
        image.Quality = 75;
        image.Write(stream, MagickFormat.Jpeg);
        return stream.ToArray();
    }

    private sealed class Fixture : IAsyncDisposable
    {
        public const string Legacy = "uploads/student-a/2026/01/01/legacy/upload_0.jpg";
        private readonly string _admin;
        private readonly string _name;
        private readonly string _connection;
        public ConcurrentDictionary<string, byte[]> Objects { get; } = new(StringComparer.Ordinal);
        public ConcurrentBag<string> Writes { get; } = new();
        public ConcurrentBag<string> Deletes { get; } = new();
        public ConcurrentBag<string> Downloads { get; } = new();
        public ConcurrentBag<string> Observations { get; } = new();
        public string? Fault { get; set; }
        public bool FailDelete { get; set; }
        public Func<Task>? BeforeSave { get; set; }

        private Fixture(string admin, string name)
        {
            _admin = admin; _name = name;
            _connection = new NpgsqlConnectionStringBuilder(admin) { Database = name }.ConnectionString;
        }

        public static async Task<Fixture> CreateAsync()
        {
            var admin = Environment.GetEnvironmentVariable("STUDENT_SCAN_TEST_CONNECTION");
            if (string.IsNullOrWhiteSpace(admin))
                throw Xunit.Sdk.SkipException.ForSkip("Set STUDENT_SCAN_TEST_CONNECTION to a dedicated PostgreSQL 15 admin connection string.");
            var name = "student_objects_" + Guid.NewGuid().ToString("N");
            await using var connection = new NpgsqlConnection(admin);
            await connection.OpenAsync();
            await using var command = new NpgsqlCommand($"CREATE DATABASE \"{name}\"", connection);
            await command.ExecuteNonQueryAsync();
            var fixture = new Fixture(admin, name);
            await using var context = fixture.CreateContext();
            await DatabaseInitializer.InitializeAsync(context, NullLoggerFactory.Instance);
            return fixture;
        }

        public StudentDbContext CreateContext() => new(new DbContextOptionsBuilder<StudentDbContext>().UseNpgsql(_connection).Options);
        public string Stage(byte[] bytes)
        {
            var path = "uploads/staging/" + Guid.NewGuid().ToString("N") + ".jpg";
            Objects[path] = bytes;
            return path;
        }

        public async Task<Guid> SeedAsync(StudentDbContext context, string student = "student-a", byte[]? bytes = null)
        {
            Objects[Legacy] = bytes ?? Jpeg(1);
            var record = new ImageUploadRecordModel
            {
                Id = Guid.NewGuid(), StudentId = student, Status = (int)UploadStatus.Returned,
                ImagePaths = new() { new() { Path = Legacy, Type = "homework" } }, CreatedAt = DateTimeOffset.UtcNow
            };
            await context.SeedUploadAsync(record);
            await new ImageFingerprintRepository(context).AddRangeAsync(new() { new()
            {
                Id = Guid.NewGuid(), StudentId = student, UploadRecordId = record.Id,
                OssPath = Legacy, Hash = Hash(Objects[Legacy]), ImageIndex = 0, CreatedAt = DateTimeOffset.UtcNow
            } });
            await context.SaveChangesAsync();
            context.ChangeTracker.Clear();
            return record.Id;
        }

        private void ThrowAt(string stage)
        {
            if (Fault == stage) throw new IOException("Injected " + stage + " failure.");
        }

        public ImageUploadDomainService Service(StudentDbContext context)
        {
            var realRecord = new ImageUploadRecordRepository(context);
            var record = new Mock<IImageUploadRecordRepository>();
            record.Setup(x => x.GetByIdAsync(It.IsAny<Guid>())).Returns((Guid id) => realRecord.GetByIdAsync(id));
            record.Setup(x => x.GetByIdAndStudentIdAsync(It.IsAny<Guid>(), It.IsAny<string>()))
                .Returns((Guid id, string student) => realRecord.GetByIdAndStudentIdAsync(id, student));
            record.Setup(x => x.UpdateAsync(It.IsAny<ImageUploadRecordModel>())).Returns(async (ImageUploadRecordModel model) =>
            { await realRecord.UpdateAsync(model); ThrowAt("record"); });
            record.Setup(x => x.DeleteAsync(It.IsAny<Guid>())).Returns((Guid id) => realRecord.DeleteAsync(id));
            var realFingerprint = new ImageFingerprintRepository(context);
            var fingerprint = new Mock<IImageFingerprintRepository>();
            fingerprint.Setup(x => x.GetByHashesAndStudentIdAsync(It.IsAny<List<string>>(), It.IsAny<string>()))
                .Returns((List<string> hashes, string student) => realFingerprint.GetByHashesAndStudentIdAsync(hashes, student));
            fingerprint.Setup(x => x.AddRangeAsync(It.IsAny<List<ImageFingerprintModel>>())).Returns(async (List<ImageFingerprintModel> models) =>
            { await realFingerprint.AddRangeAsync(models); ThrowAt("fingerprint"); });
            fingerprint.Setup(x => x.RemoveByUploadRecordAndOssPathAsync(It.IsAny<Guid>(), It.IsAny<string>())).Returns(async (Guid id, string path) =>
            { await realFingerprint.RemoveByUploadRecordAndOssPathAsync(id, path); ThrowAt("remove-fingerprint"); });
            fingerprint.Setup(x => x.RemoveByOssPathAsync(It.IsAny<string>())).Returns((string path) => realFingerprint.RemoveByOssPathAsync(path));
            var unit = new Mock<IUnitOfWork>();
            unit.Setup(x => x.DiscardChanges()).Callback(context.ChangeTracker.Clear);
            unit.Setup(x => x.SaveChangesAsync()).Returns(async () =>
            {
                if (BeforeSave != null) await BeforeSave();
                ThrowAt("save-before");
                if (Fault == "cancel") throw new OperationCanceledException("Injected interrupted request.");
                var count = await context.SaveChangesAsync();
                ThrowAt("save-after");
                return count;
            });
            var oss = new Mock<IOssService>();
            oss.Setup(x => x.UploadAsync(It.IsAny<byte[]>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<OssBucket>(), It.IsAny<string?>()))
                .ReturnsAsync((byte[] bytes, string name, string contentType, OssBucket bucket, string? folder) =>
                {
                    ThrowAt("oss");
                    var path = $"uploads/{folder}/{name}";
                    Objects[path] = bytes.ToArray(); Writes.Add(path); return path;
                });
            oss.Setup(x => x.DownloadAsync(It.IsAny<string>())).ReturnsAsync((string path) =>
            { ThrowAt("download"); Downloads.Add(path); return (Stream)new MemoryStream(Objects[path]); });
            oss.Setup(x => x.CopyObjectAsync(It.IsAny<string>(), It.IsAny<string>())).Returns((string source, string dest) =>
            { ThrowAt("oss"); Objects[dest] = Objects[source].ToArray(); Writes.Add(dest); return Task.CompletedTask; });
            oss.Setup(x => x.DeleteAsync(It.IsAny<string>())).ReturnsAsync((string path) =>
            { if (FailDelete) throw new IOException("Injected cleanup failure."); Deletes.Add(path); return Objects.TryRemove(path, out _); });
            oss.Setup(x => x.ObjectExistsAsync(It.IsAny<string>())).ReturnsAsync((string path) => Objects.ContainsKey(path));
            var queue = new Mock<IUploadAnalysisQueue>();
            queue.Setup(x => x.Enqueue(It.IsAny<Guid>())).Callback(() => ThrowAt("queue"));
            var logger = new Mock<ILogger<ImageUploadDomainService>>();
            logger.Setup(x => x.Log(It.IsAny<LogLevel>(), It.IsAny<EventId>(), It.IsAny<It.IsAnyType>(), It.IsAny<Exception?>(),
                It.IsAny<Func<It.IsAnyType, Exception?, string>>())).Callback(new InvocationAction(call => Observations.Add(call.Arguments[2].ToString()!)));
            return new(record.Object, fingerprint.Object, unit.Object, oss.Object, queue.Object, logger.Object,
                new SourceObjectProtection(context, NullLogger<SourceObjectProtection>.Instance));
        }

        public async ValueTask DisposeAsync()
        {
            NpgsqlConnection.ClearAllPools();
            await using var connection = new NpgsqlConnection(_admin);
            await connection.OpenAsync();
            await using var command = new NpgsqlCommand($"DROP DATABASE \"{_name}\" WITH (FORCE)", connection);
            await command.ExecuteNonQueryAsync();
        }
    }
}
