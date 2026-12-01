using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Moq;
using Npgsql;
using Ruoyu.Study.Common.Oss;
using Ruoyu.Study.Student.Database;
using Ruoyu.Study.Student.Database.Repositories;
using Ruoyu.Study.Student.Domain.Models;
using Ruoyu.Study.Student.Domain.Repositories;
using Ruoyu.Study.Student.Domain.Services;
using Ruoyu.Study.Student.Host.Services.ImageUpload;
using Xunit;
using Ruoyu.Study.Student.Database.Entities;

namespace Ruoyu.Study.Student.Domain.Tests;

/// <summary>
/// IKJFIW provider-side PostgreSQL tests: the Guid-shape hash filter must translate
/// to real SQL on Npgsql, the row-scoped hash update/delete must persist, and the
/// worker pass must collapse two same-batch Guid rows of one student pointing at
/// identical bytes into a single repaired row (pending unsaved changes are invisible
/// to SQL queries, so the in-pass repaired-hash registry is what keeps the
/// one-fingerprint-per-student-and-hash invariant on the real provider).
/// Requires STUDENT_SCAN_TEST_CONNECTION (same dedicated-admin contract as
/// the other Student PostgreSQL suites).
/// </summary>
public sealed class SyntheticHashFingerprintPostgresTests
{
    [Fact]
    public async Task GetSyntheticHashRowsAsync_ShouldSelectOnlyGuidFormRowsOnRealProvider()
    {
        await using var database = await IsolatedDatabase.CreateAsync();
        await using var context = database.CreateContext();
        // Dual-track initializer: the canonical schema creator for tests (three legacy
        // migrations lack Designer files, so the EF migration chain alone is incomplete).
        await DatabaseInitializer.InitializeAsync(context, NullLoggerFactory.Instance);

        var guidHash = Guid.NewGuid().ToString();
        context.Set<ImageFingerprintEntity>().AddRange(
            Row(guidHash, "uploads/synth-pg/guid.jpg"),
            Row(new string('a', 64), "uploads/synth-pg/real.jpg"),
            Row(new string('b', 36), "uploads/synth-pg/nonguid36.jpg"));
        await context.SaveChangesAsync();

        var repository = new ImageFingerprintRepository(context);

        var rows = await repository.GetSyntheticHashRowsAsync(100);

        Assert.Single(rows);
        Assert.Equal(guidHash, rows[0].Hash);
        Assert.Equal("uploads/synth-pg/guid.jpg", rows[0].OssPath);
    }

    [Fact]
    public async Task ReconcileSyntheticHashRows_ShouldCollapseSameBatchDuplicatesOnRealProvider()
    {
        await using var database = await IsolatedDatabase.CreateAsync();
        await using var context = database.CreateContext();
        // Dual-track initializer: the canonical schema creator for tests (three legacy
        // migrations lack Designer files, so the EF migration chain alone is incomplete).
        await DatabaseInitializer.InitializeAsync(context, NullLoggerFactory.Instance);

        var imageBytes = new byte[] { 7, 8, 9, 10 };
        var realHash = Convert.ToHexString(SHA256.HashData(imageBytes)).ToLowerInvariant();

        var firstRowId = Guid.NewGuid();
        var secondRowId = Guid.NewGuid();
        var firstRecordId = Guid.NewGuid();
        var secondRecordId = Guid.NewGuid();
        context.ImageUploadRecords.AddRange(
            new Database.Entities.ImageUploadRecordEntity
            {
                Id = firstRecordId,
                StudentId = "student-synth-pg",
                Status = (int)UploadStatus.Returned,
                ImagePaths = "[{\"path\":\"uploads/synth-pg/guid-a.jpg\",\"type\":\"mistake\"}]",
                ImageRotations = "[]",
                CreatedAt = DateTimeOffset.UtcNow,
                Version = 0
            },
            new Database.Entities.ImageUploadRecordEntity
            {
                Id = secondRecordId,
                StudentId = "student-synth-pg",
                Status = (int)UploadStatus.Returned,
                ImagePaths = "[{\"path\":\"mistakes/synth-pg/guid-b.jpg\",\"type\":\"mistake\"}]",
                ImageRotations = "[]",
                CreatedAt = DateTimeOffset.UtcNow,
                Version = 0
            });
        context.Set<ImageFingerprintEntity>().AddRange(
            RowWithRecord(Guid.NewGuid().ToString(), "uploads/synth-pg/guid-a.jpg", firstRowId, firstRecordId),
            RowWithRecord(Guid.NewGuid().ToString(), "mistakes/synth-pg/guid-b.jpg", secondRowId, secondRecordId));
        await context.SaveChangesAsync();

        var oss = new Mock<IOssService>();
        oss.Setup(x => x.DownloadAsync("uploads/synth-pg/guid-a.jpg")).ReturnsAsync(new MemoryStream(imageBytes));
        oss.Setup(x => x.DownloadAsync("mistakes/synth-pg/guid-b.jpg")).ReturnsAsync(new MemoryStream(imageBytes));

        var worker = CreateWorker(context, oss.Object);
        await worker.InvokeCleanupForTestingAsync(CancellationToken.None);

        // Exactly one row survives with the real hash; whichever row was processed first.
        var fingerprintRepo = new ImageFingerprintRepository(context);
        var rows = await fingerprintRepo.GetByHashesAndStudentIdAsync(
            new List<string> { realHash }, "student-synth-pg");
        Assert.Single(rows);
        Assert.Contains(rows[0].Id, new[] { firstRowId, secondRowId });

        // No Guid-form row remains.
        Assert.Empty(await fingerprintRepo.GetSyntheticHashRowsAsync(100));
    }

    // Orphan-shaped row (upload_record_id NULL): fine for the pure query test, which
    // invokes the repository directly without the worker's orphan pass.
    private static Database.Entities.ImageFingerprintEntity Row(string hash, string ossPath) =>
        new()
        {
            Id = Guid.NewGuid(),
            Hash = hash,
            StudentId = "student-synth-pg",
            UploadRecordId = null,
            ImageIndex = 0,
            OssPath = ossPath,
            CreatedAt = DateTimeOffset.UtcNow
        };

    private static Database.Entities.ImageFingerprintEntity RowWithRecord(
        string hash, string ossPath, Guid id, Guid recordId) =>
        new()
        {
            Id = id,
            Hash = hash,
            StudentId = "student-synth-pg",
            UploadRecordId = recordId,
            ImageIndex = 0,
            OssPath = ossPath,
            CreatedAt = DateTimeOffset.UtcNow
        };

    private static FingerprintCleanupWorker CreateWorker(StudentDbContext context, IOssService oss)
    {
        var services = new ServiceCollection();
        services.AddScoped<IImageUploadRecordRepository>(_ => new ImageUploadRecordRepository(context));
        services.AddScoped<IImageFingerprintRepository>(_ => new ImageFingerprintRepository(context));
        services.AddScoped<IUnitOfWork>(_ => new UnitOfWork(context));
        services.AddScoped<IStudentOpenSubjectRepository>(_ => Mock.Of<IStudentOpenSubjectRepository>());
        services.AddSingleton(oss);
        services.AddSingleton<IUploadAnalysisQueue>(_ => new UploadAnalysisQueue());
        services.AddSingleton<Microsoft.Extensions.Logging.ILogger<ImageUploadDomainService>>(
            _ => NullLogger<ImageUploadDomainService>.Instance);
        services.AddScoped<ImageUploadDomainService>();
        services.AddScoped<ISourceObjectProtection>(_ => new SourceObjectProtection(context, NullLogger<SourceObjectProtection>.Instance));
        services.Configure<FingerprintCleanupOptions>(_ => { });
        var sp = services.BuildServiceProvider();

        return new FingerprintCleanupWorker(
            sp,
            Options.Create(new FingerprintCleanupOptions { IntervalHours = 1, BatchSize = 100 }),
            NullLogger<FingerprintCleanupWorker>.Instance);
    }

    private sealed class IsolatedDatabase : IAsyncDisposable
    {
        private readonly string _admin;
        private readonly string _name;
        private readonly string _connection;

        private IsolatedDatabase(string admin, string name)
        {
            _admin = admin;
            _name = name;
            _connection = new NpgsqlConnectionStringBuilder(admin) { Database = name }.ConnectionString;
        }

        public static async Task<IsolatedDatabase> CreateAsync()
        {
            var admin = Environment.GetEnvironmentVariable("STUDENT_SCAN_TEST_CONNECTION");
            if (string.IsNullOrWhiteSpace(admin))
                throw Xunit.Sdk.SkipException.ForSkip("Set STUDENT_SCAN_TEST_CONNECTION to a dedicated PostgreSQL admin connection string.");
            var name = "student_synthetic_hash_" + Guid.NewGuid().ToString("N");
            await using var connection = new NpgsqlConnection(admin);
            await connection.OpenAsync();
            await using var command = new NpgsqlCommand($"CREATE DATABASE \"{name}\"", connection);
            await command.ExecuteNonQueryAsync();
            return new IsolatedDatabase(admin, name);
        }

        public StudentDbContext CreateContext() =>
            new(new DbContextOptionsBuilder<StudentDbContext>().UseNpgsql(_connection).Options);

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
