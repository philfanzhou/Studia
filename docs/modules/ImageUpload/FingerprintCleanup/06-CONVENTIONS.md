# 指纹清理后台服务 — 命名与代码规范（CONVENTIONS）

> 适用于：`FingerprintCleanupWorker.cs`、`FingerprintCleanupWorkerTests.cs`，以及未来扩展到该功能的所有相关文件。

---

## 1. 命名约定

### 1.1 文件与命名空间

- **文件名**：`FingerprintCleanupWorker.cs`（主服务）、`FingerprintCleanupWorkerTests.cs`（测试）。命名规则为 `{Feature}{Role}`，不使用下划线、不使用缩写如 `FpCleanup`。
- **命名空间**：
  - 主文件放在 `Ruoyu.Study.Student.Host.Services.ImageUpload` 命名空间下；
  - 测试文件放在 `Ruoyu.Study.Student.Domain.Tests` 命名空间下。

### 1.2 类与方法

| 元素 | 约定 | 示例 |
|------|------|------|
| Worker 类 | `PascalCase`，以 `Worker` 结尾 | `FingerprintCleanupWorker` |
| 配置类 | `PascalCase`，以 `Options` 结尾 | `FingerprintCleanupOptions` |
| 主循环方法 | 使用 ASP.NET Core 约定方法名 | `ExecuteAsync` |
| 核心清理方法 | 使用动宾短语，`Async` 后缀 | `CleanupAsync`、`CleanupByStatusAsync` |
| 辅助方法 | 描述动作 + 范围 + `Async` | `SafeDeleteOssFilesAsync` |

### 1.3 字段与局部变量

- **私有字段**：`_` 前缀 + `camelCase`。示例：`_serviceProvider`、`_logger`、`_interval`。
- **局部变量**：`camelCase`，语义清晰。示例：`now`、`totalDeleted`、`records`、`cutoff`、`statusLabel`。
- **常量 / 只读字段**：如未来提取为 `const`，使用 `PascalCase`。当前实现中保留期默认值直接以属性初始值器声明。

### 1.4 配置项命名

- C# 属性：`PascalCase`，如 `IntervalHours`、`CompletedRetentionDays`（对应 UnderReview 状态）。
- `appsettings.json` key：与属性同名，首字母也为大写（与 Microsoft Options 绑定行为默认一致），例如：
  ```json
  "FingerprintCleanup": {
    "IntervalHours": 6,
    "CompletedRetentionDays": 30,
    "BatchSize": 500
  }
  ```
  > 注：`CompletedRetentionDays` 配置键名保留历史命名，实际对应 `UnderReview` 状态的保留天数。

---

## 2. 日志与安全要求

### 2.1 日志消息模板

- **模板变量使用 PascalCase 并以花括号包裹**（符合 Serilog / Microsoft.Extensions.Logging 结构化日志约定）。
- 禁止使用字符串拼接 `$"..."` 嵌入日志消息；必须使用占位符。

| 位置 | 模板示例 |
|------|----------|
| 启动 | `_logger.LogInformation("Fingerprint cleanup background service started")` |
| 状态清理完成 | `_logger.LogInformation("Cleaned up {Count} {Status} upload records (cutoff: {Cutoff:yyyy-MM-dd})", totalDeleted, statusLabel, cutoff)` |
| 本次全部清理完成 | `_logger.LogInformation("Fingerprint cleanup completed. Total records deleted: {TotalDeleted}", totalDeleted)` |
| 异常 | `_logger.LogError(ex, "Fingerprint cleanup task failed")` |

### 2.2 敏感信息处理

- 不得在日志中记录学生真实姓名、手机号等 PII；当前实现已仅记录 `count`、`status`、`cutoff`、`totalDeleted` 等非敏感字段。
- OSS 路径可以记录（因为路径由内部 ID 组成）。

### 2.3 日志级别

| 级别 | 使用场景 |
|------|----------|
| `Information` | 正常周期：启动、开始、按状态完成、整体完成 |
| `Warning` | （可选）OSS 删除失败率异常高时 |
| `Error` | `CleanupAsync` 抛出未预期异常 |
| `Critical` | 不使用 |

---

## 3. 错误消息格式约定

- **异常抛出**：本 Worker 本身不主动 `throw`，但会让来自 Repository/OSS 的异常向上冒泡到 `ExecuteAsync` 的顶层 `try/catch`。
- **异常消息**：遵循 `"{Feature}: {operation} failed: {detail}"` 的样式。目前顶层 catch 日志为：
  ```csharp
  _logger.LogError(ex, "Fingerprint cleanup task failed");
  ```
- **静默失败的位置**（如 `SafeDeleteOssFilesAsync`）禁止 swallow 后悄悄忽略——如果未来需要排查，至少可通过 `LogWarning` 记录。当前设计为纯静默，属于"宁可丢 OSS 文件也不阻塞数据库"的明确决策，需要在评审时明确确认。

---

## 4. 测试工具要求

- **测试框架**：xUnit（`[Fact]` / `[Theory]`）。
- **Mock 库**：Moq（`Mock<IOssService>` / `Mock<ILogger<>>`）。
- **数据库替身**：`Microsoft.EntityFrameworkCore.InMemory`，每个测试实例 `new Guid().ToString()` 作为 DB 名称，保证隔离。
- **测试方法命名**：`{被测行为}_Should{预期结果}`，例如：
  - `Cleanup_ShouldDeleteExpiredUnderReviewRecords`
  - `Cleanup_ShouldDeleteFingerprintsAlongWithRecords`
  - `Cleanup_ShouldContinueWhenOssDeleteFails`
- **访问私有方法**：通过 `this` 扩展方法 + `GetMethod(BindingFlags.NonPublic | BindingFlags.Instance)` 调用 `CleanupAsync`，不建议为测试把核心方法改成 `public`。

---

## 5. 代码风格

- **缩进**：4 空格，不混用 tab。
- **`async/await`**：所有异步方法使用 `await` + `.ConfigureAwait(false)`（当前实现已遵循）。
- **`using` 语句**：`using var scope = ...`（C# 8.0 using declaration 风格）。
- **类型声明**：优先使用 `var`，但返回 `Task<T>` / `List<T>` 等在 foreach 时可显式声明以增强可读性。
- **方法顺序**（自上而下）：构造函数 → 重写方法（如 `ExecuteAsync`）→ 内部核心方法（`CleanupAsync`）→ 循环体方法（`CleanupByStatusAsync`）→ 辅助静态方法（`SafeDeleteOssFilesAsync`）。
- **注释**：
  - 方法级 `//` 注释描述"做什么"而非"怎么做"；
  - 公共 API 使用 XML doc comment（当前类为内部类，XML doc 可选）；
  - 避免行尾注释；关键决策点（如"OSS 删除失败静默吞掉"）用 `//` 注释说明设计意图。
- **可空引用类型**：本项目已启用 `<Nullable>enable</Nullable>`。实体类中非空字段应使用 `= null!` 或构造函数初始值。
- **返回值**：`CleanupByStatusAsync` 返回 `int`（本状态实际删除条数），`CleanupAsync` 将其累加，便于日志与将来接入指标系统。

---

## 6. 审批清单（Review Checklist）

提交/合入本功能相关代码前，至少确认：

- [ ] 方法命名遵循"动宾短语 + `Async`"约定
- [ ] 日志使用占位符模板，不使用 `$""` 拼接
- [ ] 日志未记录学生姓名、手机号等 PII
- [ ] 异常路径：顶层有 `try/catch`，OSS 删除失败被隔离
- [ ] 所有依赖通过构造注入或 DI Scope 获取，无硬编码 `new`
- [ ] 异步方法全部使用 `.ConfigureAwait(false)`
- [ ] 新增测试方法命名符合 `{行为}_Should{结果}`
- [ ] 测试文件引用 `FingerprintCleanupWorkerTestExtensions` 扩展
- [ ] `dotnet build -c Release` 无错误
- [ ] `dotnet test --filter "FullyQualifiedName~FingerprintCleanupWorkerTests"` 全部通过
