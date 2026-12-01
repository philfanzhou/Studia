# ImageFingerprint — 规范约定 (CONVENTIONS)

## 1. 命名约定

### 1.1 类型命名

| 类别 | 规则 | 示例 |
|------|------|------|
| 领域模型 | PascalCase，后缀 `Model` | `ImageFingerprintModel` |
| 数据库实体 | PascalCase，后缀 `Entity` | `ImageFingerprintEntity` |
| 仓储接口 | 前缀 `I` + PascalCase，后缀 `Repository` | `IImageFingerprintRepository` |
| 仓储实现 | 与接口同名（去 `I`） | `ImageFingerprintRepository` |
| 领域服务 | PascalCase，后缀 `DomainService` / `Service` | `ImageUploadDomainService` |
| 结果对象 / DTO | PascalCase，后缀 `Result` / `Info` | `DuplicateImageInfo`, `ImageExistenceResult`, `UploadImagesResult`, `RemoveImagesFromRecordResult` |
| 枚举 | PascalCase | `UploadStatus` |
| 测试类 | 被测类名 + `Tests` | `ImageFingerprintRepositoryTests`, `ImageUploadDomainServiceFingerprintTests` |
| 测试方法 | `方法名_场景_预期行为` | `UploadImagesAsync_SameImageTwiceInBatch_ReturnsFailureWithDuplicateIndex` |
| Region / 逻辑分组 | 使用 `#region PascalCase`（可选） | `#region UploadPaths`, `#region RemovalPaths` |

### 1.2 字段 / 属性命名

- 公开属性：**PascalCase**（`Hash`, `StudentId`, `UploadRecordId`, `ImageIndex`, `OssPath`, `CreatedAt`）
- 私有字段：**camelCase 前加下划线**（`_dbContext`, `_logger`, `_uploadRecordRepository`, `_imageFingerprintRepository`）
- 方法参数：**camelCase**（`hashes`, `studentId`, `models`, `uploadRecordId`, `ossPath`）

### 1.3 数据库命名

- 表名：**snake_case** 复数（或单数，视现有约定）— 当前为 `image_fingerprint`
- 列名：**snake_case** — `id`, `hash`, `student_id`, `upload_record_id`, `image_index`, `oss_path`, `created_at`
- 索引：`IX_{table}_{col1}_{col2}_...` — `IX_image_fingerprint_hash_student_id`, `IX_image_fingerprint_upload_record_id`
- 外键：`FK_{child}_{parent}_{col}` — `FK_image_fingerprint_image_upload_record_upload_record_id`

### 1.4 Hash 表示约定

- 存储在 `Hash` 字段中的字符串必须是 **64 位小写十六进制**（`0-9`, `a-f`）
- 生成方式固定使用 `Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant()`
- **不允许**出现大写、不允许带分隔符、不允许截断或填充

### 1.5 OSS 路径约定

- 采用 `"{studentId}/{yyyy}/{MM}/{dd}/{uploadRecordId}/upload_{index}.jpg"` 形式
- 路径大小写保持与对象存储一致（本项目使用全小写片段）
- 日志和错误信息中允许打印完整 `ossPath`（其本身不含敏感信息）

---

## 2. 日志和安全要求

### 2.1 日志级别

| 级别 | 使用场景 |
|------|----------|
| `Information` | 正常流程的关键决策点（如"上传成功，recordId = x"） |
| `Warning` | 非致命但需留意（如 OSS 删除失败、记录仍有图片被保留） |
| `Error` | 异常路径（如 OSS 下载抛异常、旋转图片失败），必须附带 `ex` 参数 |
| `Critical` | 暂不在本模块使用 |

### 2.2 日志模板

```csharp
// 好
_logger.LogError(ex, "Failed to rotate image: RecordId={RecordId}, ImageIndex={ImageIndex}", id, imageIndex);
_logger.LogWarning(ex, "Failed to delete OSS file '{ObjectPath}' during '{Operation}'. Manual cleanup may be required.", objectPath, operation);
_logger.LogInformation("Upload record {RecordId} still has {Count} remaining images after review, keeping record", id, record.ImagePaths.Count);

// 禁止：使用字符串拼接（性能 & 结构化日志兼容问题）
_logger.LogError($"Failed: {id}");
```

### 2.3 禁止记录的内容

- 图片字节 / `byte[]` 内容
- 任何完整 EXIF（如有）
- 用户原始密码、Token 等（本模块不涉及）

### 2.4 允许记录的内容

- `studentId`（字符串 ID）
- `recordId` / `uploadRecordId`（Guid）
- `imageIndex`（int）
- `hash`（64 位 hex，不可逆）
- `ossPath`（对象存储路径，不含敏感内容）
- 操作名（`"UploadImages rollback"`, `"RemoveImageFromRecord"` 等字面量）

### 2.5 安全要点

- **永远不暴露给前端** `ImageFingerprint` 整个表；仅通过业务结果对象（`DuplicateImageInfo`、`ImageExistenceResult`）间接暴露最小必要字段。
- 所有按 `studentId` 访问的仓储方法必须同时带 `studentId` 过滤条件，**不得**只按 hash 查询，否则会越权暴露其他学生的存在性。
- 对外公开 API 不暴露 `GetAllOssPathsAsync`（运维专用）；如需要，必须走管理员鉴权。
- `ComputeSha256Hash` 的算法是 **SHA256**；禁止替换为 MD5 / 自定义哈希。

---

## 3. 错误消息格式约定

### 3.1 人类可读消息（面向调用方 UI / 上层 Service）

| 方法 | 失败场景 | Message / 字段设置 |
|------|----------|--------------------|
| `RemoveImageFromRecordAsync` | 记录不存在 | `Message = "记录不存在"` |
| | Processing 状态 | `Message = "记录正在处理中，无法删除图片"` |
| | 索引越界 | `Message = "图片索引无效"` |
| `RemoveImagesFromRecordAsync` | 记录不存在 | `ErrorMessage = "Record not found"` |
| | Processing 状态 | `ErrorMessage = "Record is being processed"` |
| 其他（上传去重） | 通过 `UploadImagesResult` 返回 —— 不设置字符串 Message，**由 `Duplicates` 列表承载信息** | — |

### 3.2 异常路径

- I/O / 数据库 / OSS **真实异常**不被模块吞掉；应在最外层（Controller / Host）由异常中间件统一转成 500，并以 `Problem Details` 形式返给调用方。
- 仅对"可恢复、不影响主事务"的子操作（如 `SafeDeleteOssFileAsync`）做吞异常 + 日志 Warning。

### 3.3 布尔返回值

- 简单"是否成功"使用 `bool` 返回（如 `RotateUploadImageAsync`, `MarkUploadRecordUnderReviewAsync`, `ResetUploadRecordStatusAsync`）
- 需附带上文信息时使用 `{ bool Success, string? Message, ... }` 对象返回

---

## 4. 测试工具要求

### 4.1 强制框架

| 用途 | 工具 | 最低版本 |
|------|------|----------|
| 测试框架 | **xUnit** | 2.6+ |
| Mock | **Moq** | 4.20+ |
| 断言 | xunit `Assert` | 内置 |
| 覆盖率 | `coverlet.collector` / `XPlat Code Coverage` | 随 SDK |
| 数据库集成（可选） | **Testcontainers.PostgreSql**（首选）或 `Microsoft.EntityFrameworkCore.InMemory`（仅查询/写入路径） | 随 NuGet |

### 4.2 测试项目命名

- `Ruoyu.Study.Student.Tests.Unit` — 单元测试（默认）
- `Ruoyu.Study.Student.Tests.Integration` — 涉及真实 DbContext / OSS 模拟器

### 4.3 测试分类

- 所有测试类放在对应命名空间子目录下：`ImageUpload/ImageFingerprint*Tests.cs`
- 通过 `--filter FullyQualifiedName~ImageFingerprint` 即可一键执行所有相关测试
- 集成测试可使用 `[Trait("Category", "Integration")]` 做额外筛选

### 4.4 禁止事项

- 禁止在单元测试中 new `StudentDbContext`（通过 Moq `DbSet<>` 或 InMemory 二选一，但 InMemory 应归类为集成测试）。
- 禁止使用真实 OSS 账号跑单元测试；必须 mock `IOssService`。
- 禁止用 `DateTimeOffset.Now`（应使用 `UtcNow`，并以宽松区间断言）。
- 禁止测试使用 `[Fact(Skip = "...")]` 作为长期状态；应修复或删除。

---

## 5. 代码风格

### 5.1 一般性规则（遵循现有代码风格 + .NET 默认约定）

- 缩进：**4 空格**，不使用 Tab
- 行宽：建议 ≤ 120 字符
- 文件编码：**UTF-8 without BOM**
- 行尾：LF（与仓库 `.gitattributes` 保持一致）
- `using` 分组：先 System / BCL，再第三方，再本项目内部；组之间空行
- `namespace` 使用 **文件顶层命名空间**（C# 10+）
- 字段声明放在类顶部；构造函数紧随其后；公开方法在前、私有方法在后
- `async Task` 方法全部使用后缀 `Async`

### 5.2 可空性

- 启用 `<Nullable>enable</Nullable>`，对数据库/模型/仓储中所有可能为空的字段显式标注 `?`
- `Hash`、`StudentId`、`OssPath` 在模型中默认 `string.Empty`，在实体中标注 `[Required]` 以配合 EF Core
- 返回值对象中（如 `UploadImagesResult.Record`, `RemoveImageFromRecordResult.Message`）允许为 `null`，显式写 `string?`

### 5.3 异步与并发

- 所有 I/O 方法返回 `Task` / `Task<T>`，遵循 `Async` 后缀
- 调用方使用 `await`，**禁止** `.Result` / `.Wait()`
- 对非 UI 线程场景使用 `.ConfigureAwait(false)`（仓储实现中统一采用）
- 领域服务**不单独**加 `lock`；数据库 `(hash, student_id)` 索引与事务作为并发去重的最后防线

### 5.4 事务与一致性

- "写入记录 + 写入指纹" 必须在**同一次 `IUnitOfWork.SaveChangesAsync`** 中提交（当前实现满足）
- 删除顺序：先删指纹（`RemoveByUploadRecordIdAsync`），再删记录（`DeleteAsync`），最后 `SaveChangesAsync`
- OSS 删除放在事务外，由 `SafeDeleteOssFile(s)Async` 兜底
- 图片旋转：新 hash 写入、旧路径删除、`record.ImagePaths[i]` 更新，必须在一次 `SaveChangesAsync` 中完成

### 5.5 纯函数优先

- `ComputeSha256Hash` 保持为 `private static`，无外部依赖
- 若后续新增"批量 hash 计算"或"重复索引查找"等工具函数，也应抽取为纯函数，便于独立测试与复用

### 5.6 注释

- **不写**"做了什么"类的表面注释；除非是需要向读者提醒的陷阱（例：OSS 删除失败不能回滚数据库事务）
- 如需注释，用单行 `// ...` 形式；禁止行尾注释（`; // ...`），除非极短句

### 5.7 使用 Regions（可选）

- 对 `ImageUploadDomainService` 这类大文件，建议使用 `#region` 分组：
  - `#region Constructors & Dependencies`
  - `#region Upload Paths (Images & Staging)`
  - `#region Append & Returned Record`
  - `#region Removal Paths`
  - `#region Status Operations`
  - `#region Rotation`
  - `#region Existence Checks`
  - `#region Private Helpers`

---

## 6. 变更审批

- 对 `IImageFingerprintRepository` 接口签名、`ImageFingerprintModel` 公共字段的任何变更，需要：
  1. 更新本文件与 `02-SPEC.md` / `03-DESIGN.md`
  2. 新增或调整对应的单元/集成测试，确保通过
  3. 数据库结构变更必须通过 EF Core Migration，**禁止手工改表**
- 对 `ComputeSha256Hash` 的算法调整是重大变更，会导致"历史指纹全部失效"，**必须提交单独设计评审**
