using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Moq;
using Ruoyu.Study.Common.Oss;
using Ruoyu.Study.Student.Database;
using Ruoyu.Study.Student.Database.Repositories;
using Ruoyu.Study.Student.Domain.Models;
using Ruoyu.Study.Student.Domain.Repositories;
using Ruoyu.Study.Student.Domain.Services;
using Ruoyu.Study.Student.Host.Services.ImageUpload;
using Xunit;

namespace Ruoyu.Study.Student.Domain.Tests;

public class FingerprintCleanupWorkerTests : IDisposable
{
    private readonly StudentDbContext _dbContext;
    private readonly ImageUploadRecordRepository _uploadRecordRepo;
    private readonly ImageFingerprintRepository _fingerprintRepo;
    private readonly Mock<IOssService> _mockOssService;
    private readonly UnitOfWork _unitOfWork;
    private readonly Mock<ILogger<FingerprintCleanupWorker>> _loggerMock;

    public FingerprintCleanupWorkerTests()
    {
        var options = new DbContextOptionsBuilder<StudentDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;
        _dbContext = new StudentDbContext(options);
        _dbContext.Database.EnsureCreated();
        _uploadRecordRepo = new ImageUploadRecordRepository(_dbContext);
        _fingerprintRepo = new ImageFingerprintRepository(_dbContext);
        _mockOssService = new Mock<IOssService>();
        _unitOfWork = new UnitOfWork(_dbContext);
        _loggerMock = new Mock<ILogger<FingerprintCleanupWorker>>();
    }

    public void Dispose()
    {
        _dbContext.Dispose();
    }

    private FingerprintCleanupWorker CreateWorker(FingerprintCleanupOptions opts)
    {
        var services = new ServiceCollection();
        services.AddScoped<IImageUploadRecordRepository>(_ => _uploadRecordRepo);
        services.AddScoped<IImageFingerprintRepository>(_ => _fingerprintRepo);
        services.AddScoped<IUnitOfWork>(_ => _unitOfWork);
        services.AddScoped<IStudentOpenSubjectRepository>(_ => Mock.Of<IStudentOpenSubjectRepository>());
        services.AddSingleton(_mockOssService.Object);
        services.AddSingleton<IUploadAnalysisQueue>(_ => new UploadAnalysisQueue());
        services.AddSingleton(_ => Mock.Of<Microsoft.Extensions.Logging.ILogger<ImageUploadDomainService>>());
        services.AddScoped<ImageUploadDomainService>();
            services.AddSingleton<ISourceObjectProtection>(new global::Ruoyu.Study.Student.Domain.Tests.TestSourceObjectProtection());
        services.Configure<FingerprintCleanupOptions>(_ => { }); // prevent IOptions resolution error
        var sp = services.BuildServiceProvider();

        var options = Options.Create(opts);

        return new FingerprintCleanupWorker(sp, options, _loggerMock.Object);
    }

    private async Task<ImageUploadRecordModel> SeedRecordAsync(string studentId, List<string> paths, int status, DateTimeOffset createdAt)
    {
        var record = new ImageUploadRecordModel
        {
            Id = Guid.NewGuid(),
            StudentId = studentId,
            Status = status,
            ImagePaths = paths.Select(p => new ImagePathEntry { Path = p, Type = "mistake" }).ToList(),
            ImageRotations = new List<int>(),
            CreatedAt = createdAt,
            UpdatedAt = DateTimeOffset.UtcNow
        };
        await _dbContext.SeedUploadAsync(record);
        await _unitOfWork.SaveChangesAsync();
        return record;
    }

    [Fact]
    public async Task TransientFailureKeepsRowAndAdvancesToNextPage()
    {
        var worker = CreateWorker(new FingerprintCleanupOptions { IntervalHours = 1, BatchSize = 1 });
        await SeedFingerprintAsync(Guid.Parse("10000000-0000-0000-0000-000000000001"),
            Guid.NewGuid().ToString(), "s1", Guid.NewGuid(), "uploads/s1/slow.jpg");
        await SeedFingerprintAsync(Guid.Parse("20000000-0000-0000-0000-000000000002"),
            Guid.NewGuid().ToString(), "s1", Guid.NewGuid(), "uploads/s1/ok.jpg");
        _mockOssService.Setup(x => x.DownloadAsync("uploads/s1/slow.jpg")).ThrowsAsync(new IOException("timeout"));
        _mockOssService.Setup(x => x.DownloadAsync("uploads/s1/ok.jpg")).ReturnsAsync(new MemoryStream([1, 2]));

        await worker.InvokeCleanupForTestingAsync(CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(10));

        var remaining = Assert.Single(await _fingerprintRepo.GetSyntheticHashRowsAsync(10));
        Assert.Equal("uploads/s1/slow.jpg", remaining.OssPath);
        Assert.True(await _fingerprintRepo.ExistsByOssPathAsync("uploads/s1/ok.jpg"));
        _mockOssService.Verify(x => x.DownloadAsync("uploads/s1/slow.jpg"), Times.Once);
    }

    [Fact]
    public async Task CleanupByStatusAsync_ShouldDeleteExpiredProcessingRecords()
    {
        var opts = new FingerprintCleanupOptions
        {
            IntervalHours = 1,
            CompletedRetentionDays = 30,
            ReturnedRetentionDays = 30,
            StalePendingRetentionDays = 7,
            BatchSize = 100
        };
        var worker = CreateWorker(opts);

        // Create a Processing record older than 30 days
        var oldRecord = await SeedRecordAsync("s1", new List<string> { "uploads/s1/old.jpg" },
            (int)UploadStatus.Processing,
            DateTimeOffset.UtcNow.AddDays(-35));

        // Create a Processing record within retention
        var recentRecord = await SeedRecordAsync("s2", new List<string> { "uploads/s2/recent.jpg" },
            (int)UploadStatus.Processing,
            DateTimeOffset.UtcNow.AddDays(-10));

        _mockOssService.Setup(x => x.DeleteAsync(It.IsAny<string>())).ReturnsAsync(true);

        await worker.InvokeCleanupForTestingAsync(CancellationToken.None);

        // Old record should be deleted
        var deleted = await _uploadRecordRepo.GetByIdAsync(oldRecord.Id);
        Assert.Null(deleted);

        // Recent record should remain
        var kept = await _uploadRecordRepo.GetByIdAsync(recentRecord.Id);
        Assert.NotNull(kept);
    }

    [Fact]
    public async Task CleanupByStatusAsync_ShouldDeleteFingerprintsAlongWithRecords()
    {
        var opts = new FingerprintCleanupOptions
        {
            IntervalHours = 1,
            CompletedRetentionDays = 30,
            BatchSize = 100
        };
        var worker = CreateWorker(opts);

        var record = await SeedRecordAsync("s1", new List<string> { "uploads/s1/img.jpg" },
            (int)UploadStatus.Processing,
            DateTimeOffset.UtcNow.AddDays(-35));

        await _fingerprintRepo.AddRangeAsync(new List<ImageFingerprintModel>
        {
            new ImageFingerprintModel { Id = Guid.NewGuid(), Hash = "h1", StudentId = "s1", UploadRecordId = record.Id, OssPath = "uploads/s1/img.jpg", CreatedAt = DateTimeOffset.UtcNow }
        });
        await _unitOfWork.SaveChangesAsync();

        await worker.InvokeCleanupForTestingAsync(CancellationToken.None);

        var deleted = await _uploadRecordRepo.GetByIdAsync(record.Id);
        Assert.Null(deleted);

        var fpExists = await _fingerprintRepo.ExistsByOssPathAsync("uploads/s1/img.jpg");
        Assert.False(fpExists);
    }

    [Fact]
    public async Task CleanupByStatusAsync_ShouldDeleteOssFiles()
    {
        var opts = new FingerprintCleanupOptions
        {
            IntervalHours = 1,
            CompletedRetentionDays = 30,
            BatchSize = 100
        };
        var worker = CreateWorker(opts);

        var record = await SeedRecordAsync("s1", new List<string> { "uploads/s1/delete-me.jpg" },
            (int)UploadStatus.Processing,
            DateTimeOffset.UtcNow.AddDays(-35));

        await worker.InvokeCleanupForTestingAsync(CancellationToken.None);

        _mockOssService.Verify(x => x.DeleteAsync("uploads/s1/delete-me.jpg"), Times.Once);
    }

    [Fact]
    public async Task CleanupByStatusAsync_ShouldDeleteStalePendingRecords()
    {
        var opts = new FingerprintCleanupOptions
        {
            IntervalHours = 1,
            CompletedRetentionDays = 30,
            ReturnedRetentionDays = 30,
            StalePendingRetentionDays = 7,
            BatchSize = 100
        };
        var worker = CreateWorker(opts);

        // Pending record older than 7 days (stale)
        var stalePending = await SeedRecordAsync("s1", new List<string> { "uploads/s1/stale.jpg" },
            (int)UploadStatus.Pending,
            DateTimeOffset.UtcNow.AddDays(-10));

        await worker.InvokeCleanupForTestingAsync(CancellationToken.None);

        var deleted = await _uploadRecordRepo.GetByIdAsync(stalePending.Id);
        Assert.Null(deleted);
    }

    [Fact]
    public async Task CleanupByStatusAsync_ShouldHandleEmptyPathsGracefully()
    {
        var opts = new FingerprintCleanupOptions
        {
            IntervalHours = 1,
            CompletedRetentionDays = 30,
            BatchSize = 100
        };
        var worker = CreateWorker(opts);

        // Record with no images
        var record = await SeedRecordAsync("s1", new List<string>(),
            (int)UploadStatus.Processing,
            DateTimeOffset.UtcNow.AddDays(-35));

        // Should not throw
        await worker.InvokeCleanupForTestingAsync(CancellationToken.None);

        var deleted = await _uploadRecordRepo.GetByIdAsync(record.Id);
        Assert.Null(deleted);
    }

    [Fact]
    public async Task CleanupByStatusAsync_ShouldContinueWhenOssDeleteFails()
    {
        var opts = new FingerprintCleanupOptions
        {
            IntervalHours = 1,
            CompletedRetentionDays = 30,
            BatchSize = 100
        };
        var worker = CreateWorker(opts);

        var record1 = await SeedRecordAsync("s1", new List<string> { "uploads/s1/fail.jpg" },
            (int)UploadStatus.Processing, DateTimeOffset.UtcNow.AddDays(-35));
        var record2 = await SeedRecordAsync("s2", new List<string> { "uploads/s2/ok.jpg" },
            (int)UploadStatus.Processing, DateTimeOffset.UtcNow.AddDays(-40));

        _mockOssService.Setup(x => x.DeleteAsync("uploads/s1/fail.jpg")).ThrowsAsync(new Exception("OSS down"));
        _mockOssService.Setup(x => x.DeleteAsync("uploads/s2/ok.jpg")).ReturnsAsync(true);

        await worker.InvokeCleanupForTestingAsync(CancellationToken.None);

        // Both records should be deleted from DB even if OSS delete failed
        Assert.Null(await _uploadRecordRepo.GetByIdAsync(record1.Id));
        Assert.Null(await _uploadRecordRepo.GetByIdAsync(record2.Id));
    }

    private static string Sha256Hex(byte[] bytes) =>
        Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(bytes)).ToLowerInvariant();

    private async Task SeedFingerprintAsync(Guid id, string hash, string studentId, Guid? uploadRecordId, string ossPath)
    {
        await _fingerprintRepo.AddRangeAsync(new List<ImageFingerprintModel>
        {
            new ImageFingerprintModel { Id = id, Hash = hash, StudentId = studentId, UploadRecordId = uploadRecordId, OssPath = ossPath, CreatedAt = DateTimeOffset.UtcNow }
        });
        await _unitOfWork.SaveChangesAsync();
    }

    [Fact]
    public async Task ReconcileOrphanedFingerprints_ShouldTerminateWhenKeptOrphansStillMatch()
    {
        // Two orphans whose objects still exist. Each stays an orphan after validation, so a
        // pass that re-reads its first batch would never end.
        var opts = new FingerprintCleanupOptions { IntervalHours = 1, BatchSize = 1 };
        var worker = CreateWorker(opts);
        var first = Guid.NewGuid();
        var second = Guid.NewGuid();
        var low = first.CompareTo(second) < 0 ? first : second;
        var high = low == first ? second : first;
        await SeedFingerprintAsync(low, Sha256Hex([1]), "s1", null, "mistakes/s1/kept-a.jpg");
        await SeedFingerprintAsync(high, Sha256Hex([2]), "s1", null, "mistakes/s1/kept-b.jpg");
        _mockOssService.Setup(x => x.ObjectExistsAsync(It.IsAny<string>()))
            .ReturnsAsync(true);

        await worker.InvokeCleanupForTestingAsync(CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(10));

        var remaining = await _fingerprintRepo.GetOrphanedAsync(10);
        Assert.Equal(2, remaining.Count);
        Assert.Contains(remaining, row => row.Id == low);
        Assert.Contains(remaining, row => row.Id == high);
    }

    [Fact]
    public async Task ReconcileSyntheticHashRows_ShouldRecomputeRealHashForReadableObjects()
    {
        var opts = new FingerprintCleanupOptions { IntervalHours = 1, BatchSize = 100 };
        var worker = CreateWorker(opts);

        var imageBytes = new byte[] { 1, 2, 3, 4, 5 };
        var rowId = Guid.NewGuid();
        var guidHash = Guid.NewGuid().ToString();
        await SeedFingerprintAsync(rowId, guidHash, "s1", Guid.NewGuid(), "uploads/s1/guid-row.jpg");
        _mockOssService.Setup(x => x.DownloadAsync("uploads/s1/guid-row.jpg"))
            .ReturnsAsync(new MemoryStream(imageBytes));

        await worker.InvokeCleanupForTestingAsync(CancellationToken.None);

        var updated = await _fingerprintRepo.GetByHashesAndStudentIdAsync(
            new List<string> { Sha256Hex(imageBytes) }, "s1");
        Assert.Single(updated);
        Assert.Equal(rowId, updated[0].Id);
        Assert.Equal("uploads/s1/guid-row.jpg", updated[0].OssPath);

        // The Guid form is gone: the row no longer matches the Guid-shape selection.
        var guidRows = await _fingerprintRepo.GetSyntheticHashRowsAsync(100);
        Assert.Empty(guidRows);
    }

    [Fact]
    public async Task ReconcileSyntheticHashRows_ShouldDeleteGuidRowWhenRealHashAlreadyExists()
    {
        var opts = new FingerprintCleanupOptions { IntervalHours = 1, BatchSize = 100 };
        var worker = CreateWorker(opts);

        var imageBytes = new byte[] { 9, 8, 7, 6 };
        var realHash = Sha256Hex(imageBytes);
        var existingRowId = Guid.NewGuid();
        var guidRowId = Guid.NewGuid();
        // uploadRecordId non-null keeps the orphan reconciliation pass away from these rows.
        await SeedFingerprintAsync(existingRowId, realHash, "s1", Guid.NewGuid(), "mistakes/s1/existing.jpg");
        await SeedFingerprintAsync(guidRowId, Guid.NewGuid().ToString(), "s1", Guid.NewGuid(), "uploads/s1/guid-row.jpg");
        _mockOssService.Setup(x => x.DownloadAsync("uploads/s1/guid-row.jpg"))
            .ReturnsAsync(new MemoryStream(imageBytes));

        await worker.InvokeCleanupForTestingAsync(CancellationToken.None);

        // Exactly one row holds the real hash: the pre-existing one, the Guid row is deleted.
        var rows = await _fingerprintRepo.GetByHashesAndStudentIdAsync(new List<string> { realHash }, "s1");
        Assert.Single(rows);
        Assert.Equal(existingRowId, rows[0].Id);
        Assert.Equal("mistakes/s1/existing.jpg", rows[0].OssPath);
    }

    [Fact]
    public async Task ReconcileSyntheticHashRows_ShouldCollapseSameBatchDuplicates()
    {
        var opts = new FingerprintCleanupOptions { IntervalHours = 1, BatchSize = 100 };
        var worker = CreateWorker(opts);

        var imageBytes = new byte[] { 11, 22, 33 };
        var realHash = Sha256Hex(imageBytes);
        var firstRowId = Guid.NewGuid();
        var secondRowId = Guid.NewGuid();
        await SeedFingerprintAsync(firstRowId, Guid.NewGuid().ToString(), "s1", Guid.NewGuid(), "uploads/s1/guid-a.jpg");
        await SeedFingerprintAsync(secondRowId, Guid.NewGuid().ToString(), "s1", Guid.NewGuid(), "mistakes/s1/guid-b.jpg");
        _mockOssService.Setup(x => x.DownloadAsync("uploads/s1/guid-a.jpg"))
            .ReturnsAsync(new MemoryStream(imageBytes));
        _mockOssService.Setup(x => x.DownloadAsync("mistakes/s1/guid-b.jpg"))
            .ReturnsAsync(new MemoryStream(imageBytes));

        await worker.InvokeCleanupForTestingAsync(CancellationToken.None);

        var rows = await _fingerprintRepo.GetByHashesAndStudentIdAsync(new List<string> { realHash }, "s1");
        Assert.Single(rows);
        Assert.Contains(rows[0].Id, new[] { firstRowId, secondRowId });
    }

    [Fact]
    public async Task ReconcileSyntheticHashRows_ShouldDeleteGuidRowWhenConfirmedMissing()
    {
        var opts = new FingerprintCleanupOptions { IntervalHours = 1, BatchSize = 100 };
        var worker = CreateWorker(opts);

        var guidHash = Guid.NewGuid().ToString();
        await SeedFingerprintAsync(Guid.NewGuid(), guidHash, "s1", Guid.NewGuid(), "uploads/s1/zombie.jpg");
        _mockOssService.Setup(x => x.DownloadAsync("uploads/s1/zombie.jpg"))
            .ThrowsAsync(new FileNotFoundException("object not found"));

        await worker.InvokeCleanupForTestingAsync(CancellationToken.None);

        Assert.False(await _fingerprintRepo.ExistsByOssPathAsync("uploads/s1/zombie.jpg"));
    }

    [Fact]
    public async Task ReconcileSyntheticHashRows_ShouldNotTouchRealHexRows()
    {
        var opts = new FingerprintCleanupOptions { IntervalHours = 1, BatchSize = 100 };
        var worker = CreateWorker(opts);

        var realHash = Sha256Hex(new byte[] { 42 });
        var rowId = Guid.NewGuid();
        // uploadRecordId is non-null so the orphan pass does not lazy-validate this row.
        await SeedFingerprintAsync(rowId, realHash, "s1", Guid.NewGuid(), "uploads/s1/real.jpg");
        _mockOssService.Setup(x => x.DownloadAsync("uploads/s1/real.jpg"))
            .ThrowsAsync(new IOException("must not be downloaded"));

        await worker.InvokeCleanupForTestingAsync(CancellationToken.None);

        var rows = await _fingerprintRepo.GetByHashesAndStudentIdAsync(new List<string> { realHash }, "s1");
        Assert.Single(rows);
        Assert.Equal(rowId, rows[0].Id);
        _mockOssService.Verify(x => x.DownloadAsync("uploads/s1/real.jpg"), Times.Never);
    }

    [Fact]
    public async Task ReconcileSyntheticHashRows_SecondRunShouldBeNoOp()
    {
        var opts = new FingerprintCleanupOptions { IntervalHours = 1, BatchSize = 100 };
        var worker = CreateWorker(opts);

        var imageBytes = new byte[] { 1, 2, 3, 4, 5 };
        var realHash = Sha256Hex(imageBytes);
        await SeedFingerprintAsync(Guid.NewGuid(), Guid.NewGuid().ToString(), "s1", Guid.NewGuid(), "uploads/s1/guid-row.jpg");
        _mockOssService.Setup(x => x.DownloadAsync("uploads/s1/guid-row.jpg"))
            .ReturnsAsync(new MemoryStream(imageBytes));

        await worker.InvokeCleanupForTestingAsync(CancellationToken.None);
        await worker.InvokeCleanupForTestingAsync(CancellationToken.None);

        var rows = await _fingerprintRepo.GetByHashesAndStudentIdAsync(new List<string> { realHash }, "s1");
        Assert.Single(rows);
        _mockOssService.Verify(x => x.DownloadAsync("uploads/s1/guid-row.jpg"), Times.Once);
    }

    [Fact]
    public async Task ReconcileSyntheticHashRows_EmptyTableShouldBeNoOp()
    {
        var opts = new FingerprintCleanupOptions { IntervalHours = 1, BatchSize = 100 };
        var worker = CreateWorker(opts);

        await worker.InvokeCleanupForTestingAsync(CancellationToken.None);

        Assert.Empty(await _fingerprintRepo.GetSyntheticHashRowsAsync(100));
        _mockOssService.Verify(x => x.DownloadAsync(It.IsAny<string>()), Times.Never);
    }

    [Fact]
    public async Task ReconcileSyntheticHashRows_ShouldLogDispositionCounts()
    {
        var opts = new FingerprintCleanupOptions { IntervalHours = 1, BatchSize = 100 };
        var worker = CreateWorker(opts);

        var imageBytes = new byte[] { 5, 4, 3 };
        await SeedFingerprintAsync(Guid.NewGuid(), Guid.NewGuid().ToString(), "s1", Guid.NewGuid(), "uploads/s1/repair.jpg");
        await SeedFingerprintAsync(Guid.NewGuid(), Guid.NewGuid().ToString(), "s1", Guid.NewGuid(), "uploads/s1/zombie.jpg");
        _mockOssService.Setup(x => x.DownloadAsync("uploads/s1/repair.jpg"))
            .ReturnsAsync(new MemoryStream(imageBytes));
        _mockOssService.Setup(x => x.DownloadAsync("uploads/s1/zombie.jpg"))
            .ThrowsAsync(new FileNotFoundException("object not found"));

        await worker.InvokeCleanupForTestingAsync(CancellationToken.None);

        _loggerMock.Verify(l => l.Log(
            LogLevel.Information,
            It.IsAny<EventId>(),
            It.Is<It.IsAnyType>((state, type) =>
                state.ToString()!.Contains("Synthetic-hash fingerprint reconciliation completed")),
            It.IsAny<Exception?>(),
            It.IsAny<Func<It.IsAnyType, Exception?, string>>()), Times.Once);
    }
}

// Expose private method for testing via reflection-free public method
public static class FingerprintCleanupWorkerTestExtensions
{
    public static async Task InvokeCleanupForTestingAsync(this FingerprintCleanupWorker worker, CancellationToken ct)
    {
        // Use reflection to invoke the private CleanupAsync method
        var method = typeof(FingerprintCleanupWorker).GetMethod("CleanupAsync",
            System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
        if (method != null)
        {
            await (Task)method.Invoke(worker, new object[] { ct })!;
        }
    }
}
