# OssObjectDelete — 规范约定 (CONVENTIONS)

## 1. 命名约定

### 1.1 类型命名

| 类别 | 规则 | 示例 |
|------|------|------|
| gRPC 服务方法 | PascalCase，与 proto rpc 名称一致 | `DeleteOssObject` |
| Proto 消息 | PascalCase | `DeleteOssObjectRequest`, `BoolResponse` |
| 仓储方法 | PascalCase + Async 后缀 | `RemoveByOssPathAsync` |
| 测试类 | 被测方法名 + `Tests` | `OssObjectDeleteTests` |
| 测试方法 | `方法名_场景_预期行为` | `DeleteOssObject_FingerprintCleanupFails_StillDeletesOssObject` |

### 1.2 字段 / 属性命名

- Proto 字段：**snake_case** — `object_path`, `success`, `error_message`
- C# 属性：**PascalCase** — `ObjectPath`, `Success`, `ErrorMessage`
- 私有字段：**camelCase 前加下划线** — `_fingerprintRepository`, `_ossService`, `_unitOfWork`

### 1.3 OSS 路径约定

- Uploads 桶路径前缀：`uploads/`
- 当前实现不做桶类型校验，允许删除任意路径的对象

---

## 2. 日志和安全要求

### 2.1 日志级别

| 级别 | 使用场景 |
|------|----------|
| `Information` | 正常删除操作完成 |
| `Warning` | OSS 删除失败（建议补充指纹清理失败日志，当前实现无日志） |
| `Error` | OSS 服务异常，必须附带 `ex` 参数 |

### 2.2 日志模板

```csharp
// 好
_logger.LogInformation("Deleted OSS object: {ObjectPath}", objectPath);
// 注意：当前实现中指纹清理失败无日志记录，建议补充：
// _logger.LogWarning(ex, "Fingerprint cleanup failed for {ObjectPath}, proceeding with OSS deletion", objectPath);
_logger.LogError(ex, "Failed to delete OSS object: {ObjectPath}", objectPath);

// 禁止：使用字符串拼接
_logger.LogError($"Failed: {objectPath}");
```

### 2.3 禁止记录的内容

- OSS 访问密钥 / SecretKey
- 用户原始密码、Token

### 2.4 允许记录的内容

- `object_path`（对象存储路径，不含敏感内容）
- 删除结果（成功/失败）
- 指纹清理异常信息（建议补充 Warning 级别日志，当前实现无日志）

### 2.5 安全要点

- **仅管理员可执行删除**：通过 gRPC 拦截器鉴权。
- **操作日志审计**：删除操作应完整记录，便于事后追溯。

---

## 3. 错误消息格式约定

### 3.1 gRPC 错误

| 场景 | StatusCode | Message |
|------|------------|---------|
| `object_path` 为空 | `InvalidArgument` | `"object_path is required"` |
| OSS 删除失败 | — | `BoolResponse.ErrorMessage = "Failed to delete object"` |
| OSS 服务异常 | `Internal` | 由异常消息决定 |

### 3.2 BoolResponse 约定

- `Success=true` 时 `ErrorMessage=""`
- `Success=false` 时 `ErrorMessage` 包含人类可读的错误描述

### 3.3 异常路径

- OSS 真实异常不被模块吞掉；冒泡给 gRPC 框架转为 Internal 错误。
- 指纹清理异常被静默捕获，当前实现无日志记录（建议补充 Warning 日志）。

---

## 4. 测试工具要求

### 4.1 强制框架

| 用途 | 工具 | 最低版本 |
|------|------|----------|
| 测试框架 | **xUnit** | 2.6+ |
| Mock | **Moq** | 4.20+ |
| 断言 | xunit `Assert` | 内置 |

### 4.2 测试项目命名

- `Ruoyu.Study.Student.Tests.Unit` — 单元测试
- `Ruoyu.Study.Student.Tests.Integration` — 集成测试

### 4.3 测试分类

- 所有测试类放在 `OssManagement/OssObjectDelete*Tests.cs`
- 通过 `--filter FullyQualifiedName~OssObjectDelete` 一键执行

### 4.4 禁止事项

- 禁止使用真实 OSS 账号跑单元测试；必须 mock `IOssService`。
- 禁止测试依赖特定执行时间或时区。

---

## 5. 代码风格

### 5.1 一般性规则

- 缩进：**4 空格**，不使用 Tab
- 行宽：建议 ≤ 120 字符
- 文件编码：**UTF-8 without BOM**
- `using` 分组：先 System / BCL，再第三方，再本项目内部
- `namespace` 使用文件顶层命名空间（C# 10+）
- `async Task` 方法全部使用后缀 `Async`

### 5.2 可空性

- 启用 `<Nullable>enable</Nullable>`
- `DeleteOssObjectRequest.ObjectPath` 为 `string`，空白时由校验拦截

### 5.3 异步与并发

- 所有 I/O 方法返回 `Task` / `Task<T>`，遵循 `Async` 后缀
- 调用方使用 `await`，**禁止** `.Result` / `.Wait()`
- 使用 `.ConfigureAwait(false)`

### 5.4 事务与一致性

- 指纹清理 + 数据库保存在同一 `SaveChangesAsync` 事务内
- OSS 删除在事务外，失败不回滚数据库
- 指纹清理异常被捕获，不阻塞 OSS 删除

### 5.5 注释

- 不写"做了什么"类的表面注释
- 如需注释，用单行 `// ...` 形式
- 对"指纹清理失败不阻塞 OSS 删除"这种非直觉行为应加注释说明

---

## 6. 变更审批

- 对 `DeleteOssObject` gRPC 方法签名、proto 消息定义的任何变更，需要：
  1. 更新本文件与 `02-SPEC.md` / `03-DESIGN.md`
  2. 新增或调整对应的单元/集成测试，确保通过
