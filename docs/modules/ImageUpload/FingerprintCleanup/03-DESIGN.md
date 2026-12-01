# 指纹清理后台服务 — 技术设计（DESIGN）

---

## 1. 目录与文件结构

```
src/services/ruoyu.student/
├── src/
│   ├── Host/
│   │   ├── Program.cs                                    # AddHostedService 注册入口
│   │   └── Services/ImageUpload/
│   │       └── FingerprintCleanupWorker.cs               # ★ 本功能核心文件（BackgroundService + Options）
│   ├── Database/
│   │   ├── StudentDbContext.cs                           # EF Core DbContext
│   │   └── Repositories/
│   │       ├── ImageUploadRecordRepository.cs            # IImageUploadRecordRepository 实现
│   │       ├── ImageFingerprintRepository.cs             # IImageFingerprintRepository 实现
│   │       └── UnitOfWork.cs                             # IUnitOfWork 实现
│   └── Domain/
│       ├── Models/
│       │   ├── ImageUploadRecordModel.cs                 # 上传记录实体
│       │   └── ImageFingerprintModel.cs                  # 指纹实体
│       └── Repositories/
│           ├── IImageUploadRecordRepository.cs           # ★ Worker 依赖的接口
│           ├── IImageFingerprintRepository.cs            # ★ Worker 依赖的接口
│           └── IUnitOfWork.cs                            # ★ Worker 依赖的接口
└── test/
    └── Workers/
        └── FingerprintCleanupWorkerTests.cs              # ★ 单元测试（xUnit + Moq + InMemory）

docs/modules/ImageUpload/FingerprintCleanup/                      # ★ 本文件所在目录
├── 01-FEATURE.md
├── 02-SPEC.md
├── 03-DESIGN.md                                             # 本文件
├── 04-TASKS.md
├── 05-TESTS.md
└── 06-CONVENTIONS.md
```

---

## 2. 关键接口签名与数据结构

### 2.1 配置类

```csharp
public class FingerprintCleanupOptions
{
    public int IntervalHours             { get; set; } = 6;   // 两次清理之间的间隔
    public int CompletedRetentionDays    { get; set; } = 30;  // UnderReview 状态保留天数（配置键名保留历史命名）
    public int FailedRetentionDays       { get; set; } = 7;   // Failed    状态保留天数
    public int ReturnedRetentionDays     { get; set; } = 30;  // Returned  状态保留天数
    public int StalePendingRetentionDays { get; set; } = 7;   // Pending   状态保留天数
    public int BatchSize                 { get; set; } = 500; // 每批条数
}
```

### 2.2 Worker 主类

```csharp
public class FingerprintCleanupWorker : BackgroundService
{
    // 构造注入：IServiceProvider（用于创建 scope）、IOptions<FingerprintCleanupOptions>、ILogger
    public FingerprintCleanupWorker(
        IServiceProvider serviceProvider,
        IOptions<FingerprintCleanupOptions> options,
        ILogger<FingerprintCleanupWorker> logger);

    // BackgroundService 入口
    protected override async Task ExecuteAsync(CancellationToken stoppingToken);

    // --- 私有核心方法（单元测试通过反射调用） ---
    private async Task CleanupAsync(CancellationToken cancellationToken);

    private async Task<int> CleanupByStatusAsync(
        IImageUploadRecordRepository uploadRecordRepo,
        IImageFingerprintRepository  fingerprintRepo,
        IOssService                  ossService,
        IUnitOfWork                 unitOfWork,
        int                          status,
        DateTimeOffset               cutoff,
        string                       statusLabel,
        int                          batchSize,
        CancellationToken            cancellationToken);

    private static async Task SafeDeleteOssFilesAsync(
        IOssService ossService,
        IEnumerable<string> paths,
        string operation);
}
```

### 2.3 依赖的 Repository 接口

```csharp
// src/Domain/Repositories/IImageUploadRecordRepository.cs
public interface IImageUploadRecordRepository
{
    Task AddAsync(ImageUploadRecordModel model);
    Task<ImageUploadRecordModel?> GetByIdAsync(Guid id);
    Task<bool> DeleteAsync(Guid id);
    // ★ Worker 调用：按状态+cutoff 取最多 limit 条过期记录
    Task<List<ImageUploadRecordModel>> GetExpiredRecordsAsync(int status, DateTimeOffset cutoff, int limit);
}

// src/Domain/Repositories/IImageFingerprintRepository.cs
public interface IImageFingerprintRepository
{
    Task AddRangeAsync(List<ImageFingerprintModel> models);
    // ★ Worker 调用：按上传记录ID删除其全部指纹
    Task RemoveByUploadRecordIdAsync(Guid uploadRecordId);
    Task<bool> ExistsByOssPathAsync(string ossPath);
}

// src/Domain/Repositories/IUnitOfWork.cs
public interface IUnitOfWork
{
    Task<int> SaveChangesAsync();
}

// 外部包接口（Ruoyu.Study.Common.Oss）
public interface IOssService
{
    Task<bool> DeleteAsync(string path);     // ★ Worker 调用
    // ... 其他方法（上传、下载等，本功能不关心）
}
```

### 2.4 实体模型（关键字段）

```csharp
public class ImageUploadRecordModel
{
    public Guid           Id           { get; set; }
    public string         StudentId    { get; set; } = null!;
    public int            Status       { get; set; }   // 映射 UploadStatus 枚举
    public List<string>   ImagePaths   { get; set; } = new();   // OSS 路径集合
    public List<int>      ImageRotations { get; set; } = new();
    public DateTimeOffset CreatedAt    { get; set; }
    public DateTimeOffset? UpdatedAt   { get; set; }   // 记录最后更新时间
}

public class ImageFingerprintModel
{
    public Guid   Id            { get; set; }
    public string Hash          { get; set; } = null!; // 感知哈希
    public string StudentId     { get; set; } = null!;
    public Guid   UploadRecordId { get; set; }          // ★ FK，级联删除锚点
    public string OssPath       { get; set; } = null!;
    public DateTimeOffset CreatedAt { get; set; }
}

public enum UploadStatus
{
    Pending   = 1,
    Processing = 2,
    Completed = 3,  // 已重命名为 UnderReview，保留旧值以兼容数据库
    Failed    = 4,
    Returned  = 5
}
```

---

## 3. 数据流描述（步骤序列）

```
Host 启动
  │
  ▼
BackgroundService.StartAsync
  │
  ▼
ExecuteAsync(stoppingToken)
  │
  ├── LogInformation("started")
  │
  ├── await Task.Delay(2 min, stoppingToken)   ← 启动延迟
  │
  └── while (!stoppingToken.IsCancellationRequested)
        │
        ├── try { await CleanupAsync(stoppingToken); }
        ├── catch (Exception ex) { LogError(ex, "task failed"); }
        │                                         ↑ 单次失败不终止服务
        └── await Task.Delay(IntervalHours, stoppingToken)


CleanupAsync(cancellationToken)
  │
  ├── using var scope = _serviceProvider.CreateScope();     ← 为 Scoped Repository 创建范围
  ├── 从 scope 获取：options / uploadRecordRepo / fingerprintRepo / ossService / unitOfWork
  ├── var now = DateTimeOffset.UtcNow;
  ├── totalDeleted = 0;
  │
  ├── totalDeleted += CleanupByStatusAsync(Status=UnderReview, cutoff=now.AddDays(-30))   // 用 CreatedAt 判断过期
  ├── totalDeleted += CleanupByStatusAsync(Status=Failed,     cutoff=now.AddDays(-7))     // 用 CreatedAt 判断过期
  ├── totalDeleted += CleanupByStatusAsync(Status=Returned,   cutoff=now.AddDays(-30))    // 用 CreatedAt 判断过期
  ├── totalDeleted += CleanupByStatusAsync(Status=Pending,    cutoff=now.AddDays(-7), label="StalePending")  // 用 CreatedAt 判断过期
  │
  └── LogInformation("completed. Total={TotalDeleted}")


CleanupByStatusAsync(status, cutoff, batchSize, ...)
  │
  └── while (!cancellationRequested)
        │
        ├── records = uploadRecordRepo.GetExpiredRecordsAsync(status, cutoff, batchSize)
        │
        ├── if (records.Count == 0) break;   ← 本状态无更多过期记录
        │
        └── foreach (var record in records)
              │
              ├── 1. uploadRecordRepo.DeleteAsync(record.Id)
              │     └─ 数据库外键 ON DELETE SET NULL 自动将该 record 的指纹 upload_record_id 置 NULL（指纹保留）
              ├── 2. await unitOfWork.SaveChangesAsync()        ← DB 落盘
              │
              ├── 3. if (record.ImagePaths.Count > 0)
              │       SafeDeleteOssFilesAsync(ossService, record.ImagePaths, label)
              │
              └── totalDeleted++
                    └── SafeDeleteOssFilesAsync:
                        foreach (path in paths)
                            try { await ossService.DeleteAsync(path); }
                            catch { /* swallow */ }

ReconcileOrphanedFingerprintsAsync(batchSize)   ← 孤儿指纹对账（新增）
  │
  └── while (!cancellationRequested)
        │
        ├── orphans = fingerprintRepo.GetOrphanedAsync(batchSize)   ← WHERE upload_record_id IS NULL
        │
        ├── if (orphans.Count == 0) break;
        │
        └── foreach (var fp in orphans)
              │
              ├── ValidateAndUpdateFingerprintAsync(fp)   ← 与去重热路径相同的懒验证
              │     ├─ ObjectExistsAsync(fp.OssPath) 在 → 保留
              │     ├─ 遍历 OssPathPrefixConstants.All（ruoyu.common），候选路径在 → UpdateOssPathAsync 修正路径，保留
              │     └─ 都不在 → RemoveByOssPathAsync 删除（僵尸指纹清理）
              │
              └── unitOfWork.SaveChangesAsync()
```

---

## 4. 错误处理策略

| 位置 | 可能异常 | 处理方式 | 日志级别 |
|------|----------|----------|----------|
| `ExecuteAsync` 主循环体（`CleanupAsync` 调用） | 任意 `Exception`（DB 连接失败、网络中断、配置错误等） | `try/catch` 捕获，记录错误；**不重抛**，服务继续存活，等待下一次循环 | `LogError` |
| `SafeDeleteOssFilesAsync` 内部的 `ossService.DeleteAsync` | OSS 文件不存在、OSS 鉴权过期、网络超时、Bucket 权限变更等 | **静默吞掉**，不向上抛出；数据库记录仍然完成清理 | 无日志（如需可改为 `LogWarning`） |
| `RemoveByUploadRecordIdAsync` / `DeleteAsync` / `SaveChangesAsync` | DbUpdateException、DbConcurrencyException、数据库不可用 | **沿调用链向上抛**，最终由 `ExecuteAsync` 的 `try/catch` 捕获，整次 `CleanupAsync` 中止 | `LogError`（由顶层） |
| `Task.Delay` / `GetExpiredRecordsAsync` 等异步点 | `OperationCanceledException` | 不捕获，由 `BackgroundService` 基类处理，用于响应主机优雅关闭 | - |

> **设计权衡**：数据库操作失败采取"整轮中止、日志留痕、下轮再试"策略；OSS 操作失败采取"忽略、数据库先行"策略。两种策略的组合含义是——宁可留下少量"数据库记录已删但 OSS 文件还在"的孤儿文件（可由运维级 OSS 生命周期策略兜底），也不要让 OSS 故障阻塞数据库清理，更不要让单次数据库故障导致后台服务彻底死亡。

---

## 5. 依赖的外部模块接口

| 模块 | 接口 | 用途 |
|------|------|------|
| ASP.NET Core Hosting | `Microsoft.Extensions.Hosting.BackgroundService` | 作为定时服务的生命周期载体 |
| DI 容器 | `IServiceProvider.CreateScope()` | 从单例 Worker 中解析 Scoped 的 Repository / DbContext |
| 配置系统 | `Microsoft.Extensions.Options.IOptions<TOptions>` | 读取保留期、间隔、批大小 |
| 日志 | `Microsoft.Extensions.Logging.ILogger<T>` | 结构化日志输出 |
| Domain 层 | `IImageUploadRecordRepository` | 过期记录查询与记录删除 |
| Domain 层 | `IImageFingerprintRepository` | 按上传记录ID删除指纹 |
| Domain 层 | `IUnitOfWork` | 事务提交（SaveChanges） |
| Common.Oss | `Ruoyu.Study.Common.Oss.IOssService` | 物理删除 OSS 文件 |

---

## 6. 可测试性设计

1. **依赖通过构造注入** — Worker 不直接 `new` 任何 Repository 或 `OssService`，所有外部协作者均可在测试中替换为 mock / fake。
2. **`IServiceProvider.CreateScope()` 间接依赖** — 测试时构造 `ServiceCollection`，注册 `IImageUploadRecordRepository` / `IImageFingerprintRepository` / `IUnitOfWork` / `IOssService` 的测试替身，然后构建 `IServiceProvider` 注入 Worker。
3. **核心逻辑在私有方法 `CleanupAsync`** — 测试通过反射扩展方法 `InvokeCleanupForTestingAsync(this FingerprintCleanupWorker, CancellationToken)` 调用，避免走 `ExecuteAsync` 的 `Task.Delay` 主循环。
4. **EF Core InMemory 提供轻量级数据库替身** — 测试中用 `UseInMemoryDatabase(Guid.NewGuid().ToString())` 创建独立的 DbContext，每个测试方法相互隔离。
5. **时间依赖显式化** — 过期判断使用 `DateTimeOffset.UtcNow`，测试通过种子数据 `CreatedAt = DateTimeOffset.UtcNow.AddDays(-X)` 构造过期/未过期场景，避免引入额外的 `IClock` 抽象（当前实现复杂度已足够）。
6. **`CancellationToken` 贯穿** — 主循环、分页循环、`Task.Delay` 均接收 token，便于测试"取消场景"。
