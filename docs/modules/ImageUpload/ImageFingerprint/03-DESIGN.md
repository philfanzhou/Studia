# ImageFingerprint — 架构与设计 (DESIGN)

## 1. 目录与文件结构

```
src/services/ruoyu.student/
├── docs/modules/ImageUpload/ImageFingerprint/
│   ├── 01-FEATURE.md          ← 本功能的文档入口（本文档索引由 01-FEATURE.md 提供）
│   ├── 02-SPEC.md
│   ├── 03-DESIGN.md           ← 本文件
│   ├── 04-TASKS.md
│   ├── 05-TESTS.md
│   └── 06-CONVENTIONS.md
│
├── src/
│   ├── Domain/
│   │   ├── Models/
│   │   │   └── ImageFingerprintModel.cs         ← 领域模型 + DuplicateImageInfo + ImageExistenceResult
│   │   ├── Repositories/
│   │   │   └── IImageFingerprintRepository.cs   ← 仓储接口
│   │   └── Services/
│   │       └── ImageUploadDomainService.cs      ← 包含 ComputeSha256Hash 与所有去重/指纹维护逻辑
│   │
│   └── Database/
│       ├── Entities/
│       │   └── ImageFingerprintEntity.cs        ← EF Core 实体（映射 image_fingerprint 表）
│       ├── Repositories/
│       │   └── ImageFingerprintRepository.cs    ← 仓储实现（EF Core）
│       ├── StudentDbContext.cs                  ← DbContext + 索引/外键配置
│       └── Migrations/
│           └── 20260503023934_AddImageUploadTables.cs  ← image_fingerprint 表创建迁移
│
└── tests/
    └── (由各测试项目自行放置 ImageFingerprintTests.cs 等)
```

### 1.1 文件职责精确到每个文件

| 文件 | 职责 | 不得变更的公共 API |
|------|------|--------------------|
| `ImageFingerprintModel.cs` | 定义 `ImageFingerprintModel`、`DuplicateImageInfo`、`ImageExistenceResult` 三个 POCO | 字段名与类型不可变 |
| `IImageFingerprintRepository.cs` | 定义仓储契约 | 6 个方法签名不可变 |
| `ImageFingerprintRepository.cs` | 将领域模型与 EF Core 实体互相映射，实现仓储接口 | 内部实现可重构，对外契约不变 |
| `ImageFingerprintEntity.cs` | EF Core 实体类，表名为 `image_fingerprint` | 列名、约束、索引在 DbContext 中配置 |
| `StudentDbContext.cs` | 定义 `DbSet<ImageFingerprintEntity>`，配置 `(hash, student_id)` 索引与 `upload_record_id` 外键+级联删除 | 变更需走迁移 |
| `ImageUploadDomainService.cs` | 暴露 `UploadImagesFromStagingAsync` / `AppendImagesToRecordAsync` / `CheckImagesExistAsync` / `RemoveImagesFromRecordAsync` / `RemoveImageFromRecordAsync` / `RotateUploadImageAsync` / `DeleteUploadRecordAsync` 等入口，内部使用 `ComputeSha256Hash` + `IImageFingerprintRepository` 完成去重与指纹维护。`UploadImagesFromStagingAsync` 与 `AppendImagesToRecordAsync` 接受可选参数 `clientHashes`，非空且数量匹配时直接采用、跳过 OSS 下载；为空或数量不匹配时回退到下载 staging 文件计算哈希 | 公开方法签名改变需评审 |

---

## 2. 关键接口签名与数据结构

### 2.1 领域模型

```csharp
// src/Domain/Models/ImageFingerprintModel.cs
public class ImageFingerprintModel
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Hash { get; set; } = string.Empty;          // 64 位小写 hex
    public string StudentId { get; set; } = string.Empty;
    public Guid UploadRecordId { get; set; }
    public int ImageIndex { get; set; }
    public string OssPath { get; set; } = string.Empty;
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
}

public class DuplicateImageInfo
{
    public int ImageIndex { get; set; }
    public Guid UploadRecordId { get; set; }                  // 历史记录 Id；同批内重复时为 Guid.Empty
    public DateTimeOffset CreatedAt { get; set; }
}

public class ImageExistenceResult
{
    public int ImageIndex { get; set; }
    public bool Exists { get; set; }
    public Guid UploadRecordId { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
}
```

### 2.2 仓储接口

```csharp
// src/Domain/Repositories/IImageFingerprintRepository.cs
public interface IImageFingerprintRepository
{
    Task AddRangeAsync(List<ImageFingerprintModel> models);
    Task<List<ImageFingerprintModel>> GetByHashesAndStudentIdAsync(List<string> hashes, string studentId);
    Task RemoveByUploadRecordIdAsync(Guid uploadRecordId);
    Task RemoveByOssPathAsync(string ossPath);
    Task<bool> ExistsByOssPathAsync(string ossPath);
    Task<List<string>> GetAllOssPathsAsync();
}
```

### 2.3 核心私有方法

```csharp
// src/Domain/Services/ImageUploadDomainService.cs
private static string ComputeSha256Hash(byte[] imageBytes)
{
    var hashBytes = SHA256.HashData(imageBytes);
    return Convert.ToHexString(hashBytes).ToLowerInvariant();
}

// Hash source resolver: prefer BFF-supplied clientHashes, fallback to download+hash
private async Task<List<string>> ResolveImageHashes(
    List<string> stagingPaths,
    List<string>? clientHashes)
{
    if (clientHashes != null
        && clientHashes.Count == stagingPaths.Count
        && clientHashes.All(h => !string.IsNullOrWhiteSpace(h)))
    {
        return new List<string>(clientHashes);
    }
    // Fallback: download staging files and compute hashes locally
    var hashes = new List<string>(stagingPaths.Count);
    foreach (var stagingPath in stagingPaths)
    {
        using var stream = await _ossService.DownloadAsync(stagingPath);
        var bytes = new byte[stream.Length];
        await stream.ReadAsync(bytes, 0, bytes.Length);
        hashes.Add(ComputeSha256Hash(bytes));
    }
    return hashes;
}
```

### 2.4 数据库依赖

本功能依赖 `image_fingerprint` 表，完整字段定义、索引和约束见 [database/tables/image_fingerprint.md](../../../database/tables/image_fingerprint.md)。

关键依赖项：

- 表：`image_fingerprint`
- 核心字段：`hash`、`student_id`、`upload_record_id`（可空）、`image_index`、`oss_path`
- 关键索引：`(hash, student_id)` 用于去重查询、`upload_record_id` 用于孤儿指纹扫描、`oss_path` 用于僵尸文件检测
- 外键：`upload_record_id` → `image_upload_record(id)` ON DELETE SET NULL（上传记录删除时指纹保留，`upload_record_id` 置 NULL，后续由懒验证或对账任务清理）
- 事务边界：指纹写入与上传记录写入在同一 `SaveChangesAsync` 中提交

### 2.5 依赖注入链

| 类型 | 来源 |
|------|------|
| `ImageUploadDomainService` | 构造函数注入以下 5 项 + 配置 + Logger |
| `IImageUploadRecordRepository` | 由 DI 提供（Scoped） |
| `IImageFingerprintRepository` | 由 DI 提供 → 实现为 `ImageFingerprintRepository` (Scoped) |
| `IUnitOfWork` | 由 DI 提供 → `StudentDbContext` 本身即为 SaveChanges 的执行者 |
| `IOssService` | `Ruoyu.Study.Common.Oss` 包 |
| `IUploadAnalysisQueue` / `IUploadDispatcher` | 由 DI 提供（与指纹逻辑无直接耦合） |
| `ILogger<ImageUploadDomainService>` | Microsoft.Extensions.Logging |

---

## 3. 数据流描述

### 3.1 上传路径（以 `UploadImagesAsync` 为例）

> 注：接收原始字节数组的 `UploadImagesAsync` 已随 gRPC 下线移除，下图仅保留为去重流程的历史示意；现行路径见 3.1.1，同批/跨批去重步骤相同。

```
[Caller]
    │
    ▼
ImageUploadDomainService.UploadImagesAsync(record, images)
    │
    ├─ 1. 对每张图片计算 hash = ComputeSha256Hash(imageBytes)
    │
    ├─ 2. 在本批内部查重（Dictionary<string, int> seenHashes）
    │     └─ 若命中 → return Success=false, Duplicates=[{ImageIndex}]
    │
    ├─ 3. 调用 IImageFingerprintRepository.GetByHashesAndStudentIdAsync(hashes, record.StudentId)
    │     └─ 若返回 Count > 0 → return Success=false, Duplicates=[...]
    │
    ├─ 4. 对每张图片调用 IOssService.UploadAsync，得到 ossPath 列表
    │
    ├─ 5. 为每张图片构造 ImageFingerprintModel
    │     ├─ Id = Guid.NewGuid()
    │     ├─ Hash = 第 1 步得到的 hash
    │     ├─ StudentId = record.StudentId
    │     ├─ UploadRecordId = record.Id
    │     ├─ ImageIndex = i
    │     ├─ OssPath = 第 4 步得到的路径
    │     └─ CreatedAt = DateTimeOffset.UtcNow
    │
    ├─ 6. 调用 IImageFingerprintRepository.AddRangeAsync(fingerprints)
    │
    ├─ 7. 调用 IImageUploadRecordRepository.AddAsync(record)
    │
    ├─ 8. 调用 IUnitOfWork.SaveChangesAsync  —— 上述 6/7 在同一事务提交
    │
    └─ 9. 若途中抛异常 → SafeDeleteOssFilesAsync 回滚 OSS 文件
```

### 3.1.1 staging 上传路径（`UploadImagesFromStagingAsync` / `AppendImagesToRecordAsync`，含 client_hashes 透传）

```
[BFF upload-part]                     [BFF upload / append-images]         [Student gRPC Service]
    │                                       │                                    │
    ├─ 读取图片字节                          │                                    │
    ├─ SHA256.HashData → hex hash           │                                    │
    ├─ gRPC StageImage → stagingPath        │                                    │
    ├─ IMemoryCache.Set(stagingPath, hash,  │                                    │
    │                     TTL=1h)           │                                    │
    └─ return { partId, ossPath, size }     │                                    │
                                            │                                    │
                                            ├─ 逐个从 IMemoryCache 读 hash        │
                                            ├─ all-or-nothing: 全命中才填          │
                                            │  UploadImagesByPathsRequest          │
                                            │  .client_hashes                      │
                                            ├─ gRPC UploadImagesByPaths ──────────┤
                                            │                                    │
                                            │                                    ▼
                                            │              ResolveImageHashes(stagingPaths, clientHashes)
                                            │                    │
                                            │                    ├─ clientHashes 非空且 Count 匹配且无空项
                                            │                    │   → 直接用 clientHashes（不下载 staging）
                                            │                    │
                                            │                    └─ 否则（null / 数量不匹配 / 含空项）
                                            │                        → 回退：逐个 DownloadAsync(stagingPath)
                                            │                          + ComputeSha256Hash(bytes)
                                            │                                    │
                                            │                                    ▼
                                            │              后续去重 / OSS 迁移 / 指纹写入流程与 3.1 相同
```

**关键约定**：

- BFF 在 `upload-part` 阶段已经拿到完整图片字节（用于转发给 gRPC `StageImage`），顺便算 SHA-256，避免后端回下载。
- `IMemoryCache` 的 key 为 `stagingPath`（如 `uploads/staging/{partId}/upload.jpg`），TTL 1 小时。
- BFF 采用 **all-or-nothing** 策略：本次 commit 的所有 stagingPath 的 hash 都在缓存里才透传 `client_hashes`；任一缺失则不填（后端兜底下载算哈希）。
- 后端 `ResolveImageHashes` 是唯一的哈希来源决策点：clientHashes 合法时直接用，否则回退下载。去重语义不变。
- BFF 重启后缓存丢失 → `client_hashes` 为空 → 后端兜底，去重仍然生效。

### 3.2 删除路径（以 `DeleteUploadRecordAsync` 为例）

```
[Caller]
    │
    ▼
DeleteUploadRecordAsync(id, studentId, deleteOssFiles=true)
    │
    ├─ 1. 校验记录存在、且状态非 Processing
    │
    ├─ 2. IImageUploadRecordRepository.DeleteAsync(id)
    │     └─ 数据库外键 ON DELETE SET NULL 自动将该 record 的指纹 upload_record_id 置 NULL（指纹保留）
    │
    ├─ 3. IUnitOfWork.SaveChangesAsync
    │
    └─ 4. 若 deleteOssFiles=true → SafeDeleteOssFilesAsync(record.ImagePaths)
```

> **说明**：删除路径不再显式调 `RemoveByUploadRecordIdAsync`，由数据库外键 SET NULL 处理。指纹保留后，其 `oss_path` 可能已失效（OSS 文件被删），后续由懒验证（3.6）或对账任务（3.7）清理。

### 3.2.1 已处理图片清理路径

已退役（2026-11-30）：`RemoveProcessedImagesAsync` 与 `/api/uploads/{recordId}/remove-processed` 随 Mistake 来源集成一并删除（Emenda #23 已删除调用方）。已有指纹的保留与懒验证仍按 REQ-LAZY / REQ-RECON 执行。

### 3.3 旋转图片路径

```
RotateUploadImageAsync(id, studentId, imageIndex, rotation)
    │
    ├─ 1. 下载 OSS 原图 → Common GuardedImageDecoder 旋转 → 保存回 byte[]
    │
    ├─ 2. 重新上传到 OSS（可能覆盖原路径）
    │
    ├─ 3. ComputeSha256Hash(newBytes) 得到新 hash
    │
    ├─ 4. RemoveByOssPathAsync(oldPath)
    │    └─ 同时 AddRangeAsync([ newFingerprint ])
    │
    ├─ 5. 更新 record.ImagePaths[imageIndex] = newPath
    │    └─ 更新 record.UpdatedAt
    │
    └─ 6. IUnitOfWork.SaveChangesAsync
```

### 3.4 存在性预检

```
CheckImagesExistAsync(studentId, hashes)
    │
    ├─ 1. GetByHashesAndStudentIdAsync(hashes, studentId)
    │
    ├─ 2. 构造 Dictionary(hash → fingerprint)
    │
    └─ 3. 对每个输入 hash 按原索引构造 ImageExistenceResult 返回
```

### 3.5 Staging 上传路径（`UploadImagesFromStagingAsync` / `AppendImagesToRecordAsync`）— 接收 `client_hashes`

为避免后端把已上传到 OSS staging 的图片再次下载回来算哈希，BFF（user_portal）在 `upload-part` 阶段转发字节给 `StageImage` 时顺手计算 SHA-256，缓存到 BFF 进程内 `IMemoryCache`（key=stagingPath，TTL=1h）。在 `upload` / `append-images` 阶段 BFF 把缓存命中的哈希通过 gRPC 字段 `client_hashes` 透传给后端。

```
UploadImagesFromStagingAsync(record, stagingPaths, clientHashes?)
    │
    ├─ 1. 计算 imageHashes：
    │     ├─ 若 clientHashes != null && clientHashes.Count == stagingPaths.Count && 全部非空
    │     │     → 直接采用 clientHashes，跳过 OSS 下载
    │     │     （日志：Debug，记录跳过下载的条数）
    │     └─ 否则（null / 数量不匹配 / 含空项）
    │           → 回退：逐个 _ossService.DownloadAsync(stagingPath) → ComputeSha256Hash(bytes)
    │
    ├─ 2. 本批内部查重（Dictionary<string,int> seenHashes）
    │     └─ 命中 → SafeDeleteOssFilesAsync(stagingPaths) → return Success=false, Duplicates=[{ImageIndex}]
    │
    ├─ 3. 跨批查重 IImageFingerprintRepository.GetByHashesAndStudentIdAsync(imageHashes, record.StudentId)
    │     └─ 命中 → SafeDeleteOssFilesAsync(stagingPaths) → return Success=false, Duplicates=[...]
    │
    ├─ 4. 逐个 _ossService.CopyObjectAsync(stagingPath → uploads/{folder}/upload_{i}.jpg)
    │
    ├─ 5. SafeDeleteOssFilesAsync(stagingPaths)（清理 staging）
    │
    ├─ 6. 构造 ImageFingerprintModel（Hash = imageHashes[i]）→ AddRangeAsync
    │
    ├─ 7. 写入/更新 record → SaveChangesAsync
    │
    ├─ 8. _analysisQueue.Enqueue(recordId)
    │
    └─ 9. 异常 → SafeDeleteOssFilesAsync(finalPaths) 回滚
```

`AppendImagesToRecordAsync` 的 `clientHashes` 处理逻辑与上述完全一致，区别仅在于写入的是既有 record（`ImageIndex = startIndex + i`，状态重置为 Pending）。

**兜底原则**：`clientHashes` 仅为性能优化通道，永远不改变去重语义。任何缺失/不匹配都回退到"下载 staging + 本地 ComputeSha256Hash"，保证指纹计算结果与历史完全一致。

### 3.6 懒验证路径（去重命中时）

去重热路径 `GetByHashesAndStudentIdAsync` 返回命中指纹后，不能盲目信任 `oss_path` 仍有效（上传记录删除后指纹保留，但图片可能已迁移到 `mistakes/` 或已从 OSS 删除）。命中后必须做懒验证。

```
GetByHashesAndStudentIdAsync(hashes, studentId) 返回 existingFingerprints
    │
    └─ 对每条命中指纹 fp 调 ValidateAndUpdateFingerprintAsync(fp)
          │
          ├─ 1. IOssService.ObjectExistsAsync(fp.OssPath)
          │     └─ 在 → return true（真重复，保留原 oss_path）
          │
          ├─ 2. 不在 → 遍历 OssPathPrefixConstants.All（来自 ruoyu.common，["uploads/", "mistakes/", "homework/"]）
          │     │  对每个前缀 p：
          │     │    取 fp.OssPath 去掉当前匹配前缀后的后缀 suffix
          │     │    候选路径 = p + suffix
          │     │    IOssService.ObjectExistsAsync(候选路径)
          │     │      └─ 在 → IImageFingerprintRepository.UpdateOssPathAsync(fp.OssPath, 候选路径)
          │     │              fp.OssPath = 候选路径
          │     │              return true（真重复，已修正路径）
          │     │
          │     └─ 所有前缀都不在 → IImageFingerprintRepository.RemoveByOssPathAsync(fp.OssPath)
          │                       return false（僵尸指纹，删除，不算命中）
          │
          └─ 过滤掉 return false 的指纹，剩余的才视为真重复
```

**前缀替换规则（REQ-LAZY-05）**：取 `oss_path` 去掉当前匹配前缀后的后缀部分，拼接新前缀。如 `uploads/student-1/img.jpg` 的当前前缀为 `uploads/`，后缀为 `student-1/img.jpg`，替换为 `mistakes/` 得到 `mistakes/student-1/img.jpg`。

**前缀来源**：`Ruoyu.Study.Common.Constants.OssPathPrefixConstants.All`（来自 `ruoyu.common`），值为 `["uploads/", "mistakes/", "homework/"]`。前缀是系统内部命名空间约定（`uploads/` 上传中、`mistakes/` 已审核错题、`homework/` 作业图片预留），不随环境变化，故提取到共享常量类硬编码，详见 [common constants.md](https://gitee.com/philfanzhou/Ruoyu.Study/blob/ee58b013057858e9e17b4073be5131fdecebc046/src/ruoyu.common/docs/constants.md#osspathprefixconstants--oss-路径前缀)。

**与现有去重的衔接**：`UploadImagesFromStagingAsync` / `AppendImagesToRecordAsync` 两处跨批查重入口在拿到 `existingFingerprints` 后，统一调 `ValidateAndUpdateFingerprintAsync` 过滤；验证失败的指纹不计入 `Duplicates`。

### 3.7 对账路径（FingerprintCleanupWorker 孤儿指纹扫描）

`FingerprintCleanupWorker` 在原有的过期上传记录清理之外，新增孤儿指纹对账逻辑。孤儿指纹 = `upload_record_id IS NULL` 的指纹（上传记录已被删除但指纹保留）。

```
FingerprintCleanupWorker.CleanupAsync
    │
    ├─ 1. 原有的过期上传记录清理（CleanupByStatusAsync）
    │     └─ 不再调 RemoveByUploadRecordIdAsync（SET NULL 自动处理）
    │
    └─ 2. 孤儿指纹对账（ReconcileOrphanedFingerprintsAsync）
          │
          ├─ fingerprintRepo.GetOrphanedAsync(batchSize)
          │   └─ WHERE upload_record_id IS NULL，分批取
          │
          └─ 对每条孤儿指纹执行与 3.6 相同的 ValidateAndUpdateFingerprintAsync 逻辑
                ├─ OSS 在 → 保留（已通过懒验证修正过路径的保留）
                ├─ 其他前缀在 → UpdateOssPathAsync 修正路径，保留
                └─ 都不在 → RemoveByOssPathAsync 删除（僵尸指纹清理）
```

**设计权衡**：对账任务作为懒验证的兜底，周期性清理懒验证未触达的孤儿指纹（例如某张图片再也不被人上传相同字节，其孤儿指纹无法通过热路径被清理）。

## 4. 错误处理策略

| 错误场景 | 处理方式 | 返回值 / 异常 |
|----------|----------|----------------|
| `ComputeSha256Hash(null)` | 不主动捕获 | 抛 `ArgumentNullException`（由调用方上层 `try/catch`） |
| 同批上传内重复 | 立即返回 | `UploadImagesResult { Success=false, Duplicates=[{ImageIndex, UploadRecordId=Guid.Empty}] }` |
| 历史记录冲突 | 立即返回 | `UploadImagesResult { Success=false, Duplicates=[{ImageIndex, UploadRecordId, CreatedAt}] }` |
| OSS 上传失败 | `try/catch` + 回滚已上传文件 → 重新抛出 | 原始 `IOException` 或 `HttpRequestException` 冒泡给调用方 |
| DbUpdateException（数据库唯一冲突兜底） | 冒泡给调用方；由上层转 500 / 业务异常 | `DbUpdateException` |
| `RemoveImageFromRecordAsync` 越界索引 | 返回 `{ Success=false, Message="图片索引无效" }` | 不抛异常 |
| `RotateUploadImageAsync` 非法角度 | 返回 `false`，不修改数据库 | 不抛异常 |
| OSS 删除失败 | `SafeDeleteOssFile(s)Async` 捕获并记录 `Warning` 日志 | 不影响数据库事务结果 |
| `CheckImagesExistAsync` 空集合输入 | 返回空列表 | 不抛异常 |

**原则**：业务预期内的失败（如重复、越界）通过返回对象承载；不可预期的 I/O / 数据库异常向上抛出，由最外层中间件统一日志与响应。

---

## 5. 依赖的外部模块接口

| 接口 | 提供方 | 本模块用到的方法 |
|------|--------|------------------|
| `Ruoyu.Study.Common.Oss.IOssService` | `Ruoyu.Study.Common.Oss` 包 | `UploadAsync`, `DownloadAsync`, `CopyObjectAsync`, `DeleteAsync` |
| `Ruoyu.Study.Student.Domain.Repositories.IImageUploadRecordRepository` | 本仓库 Domain | `AddAsync`, `GetByIdAndStudentIdAsync`, `UpdateAsync`, `DeleteAsync`, `GetListAsync` |
| `Ruoyu.Study.Student.Domain.IUnitOfWork` | 本仓库 Domain | `SaveChangesAsync` |
| `System.Security.Cryptography.SHA256` | BCL | `HashData(byte[])` |
| `Common GuardedImageDecoder` (仅 Rotate 路径) | NuGet | `LoadAsync`, `Rotate`, `ToJpeg` |
| `Microsoft.Extensions.Logging.ILogger<>` | ASP.NET Core | `LogInformation`, `LogWarning`, `LogError` |

---

## 6. 可测试性设计

### 6.1 外部依赖必须通过接口注入

- `IImageFingerprintRepository`、`IImageUploadRecordRepository`、`IUnitOfWork`、`IOssService`、`IUploadAnalysisQueue`、`IUploadDispatcher` 全部为接口，可被 Moq 完全替代。
- `ImageUploadDomainService` 的构造函数公开，测试中可以直接 `new ImageUploadDomainService(mockRecordRepo.Object, mockFingerprintRepo.Object, ...)`。

### 6.2 时间与随机数

- `DateTimeOffset.UtcNow` 直接使用于"创建时间"字段；测试中通过"时间必须位于调用前后 5 秒内"的宽松断言验证，不引入额外 `TimeProvider` 抽象（当前约定，如日后需要可单独评估）。
- `Guid.NewGuid()` 用于主键与失败时上传记录 id；测试中通过 mock 间接验证（如 `AddRangeAsync` 被调用时传入的条数）。

### 6.3 复杂算法拆分为纯函数

- `ComputeSha256Hash` 为 `private static string ComputeSha256Hash(byte[])`，无外部依赖、无副作用；测试中通过公开入口路径覆盖。
- 去重逻辑（同批 `seenHashes` + 跨批 `GetByHashesAndStudentIdAsync`）拆分为独立步骤，每步的输入输出可单独断言。

### 6.4 测试友好的公开 API 形状

- 所有去重路径返回 `UploadImagesResult`，字段 `Success / Record / Duplicates` 均为公开可读属性，便于断言。
- `CheckImagesExistAsync` 返回 `List<ImageExistenceResult>`，索引与输入顺序一致，便于逐项断言。
- `RemoveImagesFromRecordResult` 暴露 `RemainingImageCount`，便于验证"删除后剩余图片数"。

### 6.5 禁止的反模式

- 禁止在 `ImageFingerprintRepository` 中直接 `new StudentDbContext()`；必须通过构造注入。
- 禁止在领域层直接访问 `DbSet<ImageFingerprintEntity>`。
- 禁止在与指纹相关的公开方法上使用 `static`（会破坏依赖注入与可测性）。
