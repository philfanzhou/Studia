# 指纹清理后台服务 — 测试方案与代码骨架（TESTS）

> 对应测试文件：`test/Workers/FingerprintCleanupWorkerTests.cs`  
> 运行命令：`dotnet test --filter "FullyQualifiedName~FingerprintCleanupWorkerTests"`

---

## 1. 测试场景总览（Given-When-Then）

### TC-01 过期 UnderReview 记录被清理（SPEC-FR-3）

**Given**
- `FingerprintCleanupOptions { CompletedRetentionDays = 30, BatchSize = 100 }`
- 数据库种子：一条 `Status=UnderReview, CreatedAt=now-35d, ImagePaths=["uploads/s1/old.jpg"]` 的记录 R1；一条 `Status=UnderReview, CreatedAt=now-10d` 的记录 R2

**When**
- 触发一次 `CleanupAsync`

**Then**
- `uploadRecordRepo.GetByIdAsync(R1.Id) == null`
- `uploadRecordRepo.GetByIdAsync(R2.Id) != null`
- `ossService.DeleteAsync("uploads/s1/old.jpg")` 被调用 1 次

---

### TC-02 指纹记录与上传记录一起被删除（SPEC-FR-8）

**Given**
- 一条 UnderReview 过期记录 R1，同时在 `ImageFingerprints` 表中插入一条 `UploadRecordId = R1.Id, OssPath="uploads/s1/img.jpg"` 的指纹

**When**
- 触发一次 `CleanupAsync`

**Then**
- `uploadRecordRepo.GetByIdAsync(R1.Id) == null`
- `fingerprintRepo.ExistsByOssPathAsync("uploads/s1/img.jpg") == false`

---

### TC-03 OSS 文件被删除（SPEC-FR-11）

**Given**
- 一条 UnderReview 过期记录，`ImagePaths = ["uploads/s1/delete-me.jpg"]`

**When**
- 触发一次 `CleanupAsync`

**Then**
- `mockOssService.Verify(x => x.DeleteAsync("uploads/s1/delete-me.jpg"), Times.Once)`

---

### TC-04 Failed 记录保留期内不被删除（SPEC-FR-4 / FR-7）

**Given**
- `FailedRetentionDays = 7`
- 一条 `Status=Failed, CreatedAt=now-5d` 的记录

**When**
- 触发一次 `CleanupAsync`

**Then**
- `record.Status == (int)UploadStatus.Failed`
- `uploadRecordRepo.GetByIdAsync(record.Id) != null`

---

### TC-05 长期 Pending 记录被清理（SPEC-FR-6）

**Given**
- `StalePendingRetentionDays = 7`
- 一条 `Status=Pending, CreatedAt=now-10d` 的记录

**When**
- 触发一次 `CleanupAsync`

**Then**
- `uploadRecordRepo.GetByIdAsync(record.Id) == null`

---

### TC-06 空 ImagePaths 记录也能清理（SPEC-FR-12）

**Given**
- 一条 UnderReview 过期记录，`ImagePaths = new List<string>()`

**When**
- 触发一次 `CleanupAsync`

**Then**
- 不抛异常
- 记录被删除
- `ossService.DeleteAsync` 从未被调用

---

### TC-07 OSS 删除失败不中断数据库清理（SPEC-FR-18）

**Given**
- 两条 UnderReview 过期记录 R1 和 R2
- `mockOssService.Setup(x => x.DeleteAsync(R1.path)).ThrowsAsync(new Exception("OSS down"))`
- `mockOssService.Setup(x => x.DeleteAsync(R2.path)).ReturnsAsync(true)`

**When**
- 触发一次 `CleanupAsync`

**Then**
- R1 与 R2 均已从数据库删除
- 未向外抛出未处理异常

---

### TC-08 批量分页循环直到无更多记录（SPEC-FR-13）

**Given**
- `BatchSize = 5`
- 插入 13 条 UnderReview 过期记录

**When**
- 触发一次 `CleanupAsync`

**Then**
- 全部 13 条被删除
- `GetExpiredRecordsAsync` 被调用 ≥ 3 次

---

### TC-09 CancellationToken 立即退出（SPEC-FR-16）

**Given**
- `var cts = new CancellationTokenSource(); cts.Cancel();`

**When**
- 以已取消 token 调用 `CleanupAsync`

**Then**
- 方法在 1 秒内返回，不做任何删除

---

### TC-10 配置项绑定正确（SPEC-FR-19）

**Given**
- 通过内存配置提供 `{"FingerprintCleanup:IntervalHours":"2", "FingerprintCleanup:CompletedRetentionDays":"14"}`

**When**
- 构建 `IServiceProvider` 并解析 `IOptions<FingerprintCleanupOptions>`

**Then**
- `options.Value.IntervalHours == 2`
- `options.Value.CompletedRetentionDays == 14`

---

## 2. 测试代码骨架（xUnit + Moq）

```csharp
using System;
using System.Collections.Generic;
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
    }

    public void Dispose() => _dbContext.Dispose();

    // ---------- 辅助方法 ----------

    private FingerprintCleanupWorker CreateWorker(FingerprintCleanupOptions opts)
    {
        var services = new ServiceCollection();
        services.AddScoped<IImageUploadRecordRepository>(_ => _uploadRecordRepo);
        services.AddScoped<IImageFingerprintRepository>(_ => _fingerprintRepo);
        services.AddScoped<IUnitOfWork>(_ => _unitOfWork);
        services.AddSingleton(_mockOssService.Object);
        services.Configure<FingerprintCleanupOptions>(_ => { });
        var sp = services.BuildServiceProvider();

        var options = Options.Create(opts);
        var logger = new Mock<ILogger<FingerprintCleanupWorker>>();
        return new FingerprintCleanupWorker(sp, options, logger.Object);
    }

    private async Task<ImageUploadRecordModel> SeedRecordAsync(
        string studentId, List<string> paths, int status, DateTimeOffset createdAt)
    {
        var record = new ImageUploadRecordModel
        {
            Id = Guid.NewGuid(),
            StudentId = studentId,
            Status = status,
            ImagePaths = paths,
            ImageRotations = new List<int>(),
            CreatedAt = createdAt,
            UpdatedAt = createdAt
        };
        await _uploadRecordRepo.AddAsync(record);
        await _unitOfWork.SaveChangesAsync();
        return record;
    }

    // ---------- 测试方法 ----------

    [Fact]
    public async Task Cleanup_ShouldDeleteExpiredUnderReviewRecords()
    {
        // TC-01
        var worker = CreateWorker(new FingerprintCleanupOptions
        {
            IntervalHours = 1,
            CompletedRetentionDays = 30,
            BatchSize = 100
        });
        var oldRecord = await SeedRecordAsync("s1",
            new List<string> { "uploads/s1/old.jpg" },
            (int)UploadStatus.UnderReview,
            DateTimeOffset.UtcNow.AddDays(-35));
        var recent = await SeedRecordAsync("s2",
            new List<string> { "uploads/s2/recent.jpg" },
            (int)UploadStatus.UnderReview,
            DateTimeOffset.UtcNow.AddDays(-10));
        _mockOssService.Setup(x => x.DeleteAsync(It.IsAny<string>())).ReturnsAsync(true);

        await worker.InvokeCleanupForTestingAsync(CancellationToken.None);

        Assert.Null(await _uploadRecordRepo.GetByIdAsync(oldRecord.Id));
        Assert.NotNull(await _uploadRecordRepo.GetByIdAsync(recent.Id));
        _mockOssService.Verify(x => x.DeleteAsync("uploads/s1/old.jpg"), Times.Once);
    }

    [Fact]
    public async Task Cleanup_ShouldDeleteFingerprintsAlongWithRecords()
    {
        // TC-02
        var worker = CreateWorker(new FingerprintCleanupOptions
        {
            IntervalHours = 1, CompletedRetentionDays = 30, BatchSize = 100
        });
        var record = await SeedRecordAsync("s1",
            new List<string> { "uploads/s1/img.jpg" },
            (int)UploadStatus.UnderReview,
            DateTimeOffset.UtcNow.AddDays(-35));
        await _fingerprintRepo.AddRangeAsync(new List<ImageFingerprintModel>
        {
            new ImageFingerprintModel
            {
                Id = Guid.NewGuid(),
                Hash = "h1",
                StudentId = "s1",
                UploadRecordId = record.Id,
                OssPath = "uploads/s1/img.jpg",
                CreatedAt = DateTimeOffset.UtcNow
            }
        });
        await _unitOfWork.SaveChangesAsync();

        await worker.InvokeCleanupForTestingAsync(CancellationToken.None);

        Assert.Null(await _uploadRecordRepo.GetByIdAsync(record.Id));
        Assert.False(await _fingerprintRepo.ExistsByOssPathAsync("uploads/s1/img.jpg"));
    }

    // TC-03 ~ TC-10 以此类推，按照 Given-When-Then 补全。
}

// ---------- 反射扩展：调用私有方法 CleanupAsync ----------
public static class FingerprintCleanupWorkerTestExtensions
{
    public static async Task InvokeCleanupForTestingAsync(
        this FingerprintCleanupWorker worker, CancellationToken ct)
    {
        var method = typeof(FingerprintCleanupWorker).GetMethod(
            "CleanupAsync",
            System.Reflection.BindingFlags.NonPublic
          | System.Reflection.BindingFlags.Instance);

        if (method != null)
        {
            await (Task)method.Invoke(worker, new object[] { ct })!;
        }
    }
}
```

## 3. 测试数据准备要点

1. **时间计算**：一律使用 `DateTimeOffset.UtcNow.AddDays(-X)` 作为种子数据的 `CreatedAt/UpdatedAt`，因为 Worker 内部使用 `DateTimeOffset.UtcNow` 计算 cutoff。
2. **`UpdatedAt` 与 `CreatedAt` 保持一致**：`GetExpiredRecordsAsync` 语义上比较 `UpdatedAt`，测试数据中同时赋值可避免边界意外。
3. **状态枚举转 int**：使用 `(int)UploadStatus.UnderReview` 等显式转换，避免魔法数字。
4. **每个测试方法独立数据库**：`UseInMemoryDatabase(Guid.NewGuid().ToString())` 为每个测试实例创建独立数据库，测试之间互不影响。

## 4. 运行方式

```bash
# 全量单元测试
cd src/services/ruoyu.student
dotnet test --filter "FullyQualifiedName~FingerprintCleanupWorkerTests" -v normal

# 仅运行单个场景（例如 TC-07 OSS 失败）
dotnet test --filter "FullyQualifiedName~ShouldContinueWhenOssDeleteFails"
```

预期退出码：`0`，所有 `[Fact]` 通过。
