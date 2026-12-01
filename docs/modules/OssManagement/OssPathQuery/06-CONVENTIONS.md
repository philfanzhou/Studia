# OssPathQuery — 规范约定 (CONVENTIONS)

## 1. 命名约定

### 1.1 类型命名

| 类别 | 规则 | 示例 |
|------|------|------|
| gRPC 服务方法 | PascalCase，与 proto rpc 名称一致 | `GetRegisteredOssPaths` |
| Proto 消息 | PascalCase | `GetRegisteredOssPathsResponse` |
| 仓储方法 | PascalCase + Async 后缀 | `GetAllOssPathsAsync` |
| 测试类 | 被测方法名 + `Tests` | `OssPathQueryTests` |
| 测试方法 | `方法名_场景_预期行为` | `GetRegisteredOssPaths_EmptyTable_ReturnsEmptyList` |

### 1.2 字段 / 属性命名

- Proto 字段：**snake_case** — `paths`
- C# 属性：**PascalCase** — `Paths`
- 私有字段：**camelCase 前加下划线** — `_fingerprintRepository`

### 1.3 数据库命名

- 索引：`idx_image_fingerprint_oss_path` ON (`oss_path`)

---

## 2. 日志和安全要求

### 2.1 日志级别

| 级别 | 使用场景 |
|------|----------|
| `Information` | 正常路径查询（可选） |
| `Warning` | 查询耗时 > 200ms |
| `Error` | 数据库异常，必须附带 `ex` 参数 |

### 2.2 日志模板

```csharp
// 好
_logger.LogInformation("GetRegisteredOssPaths returned {Count} paths", paths.Count);
_logger.LogWarning("GetRegisteredOssPaths took {Elapsed}ms, exceeding threshold", elapsed);

// 禁止：使用字符串拼接
_logger.LogError($"Failed: {ex.Message}");
```

### 2.3 禁止记录的内容

- OSS 访问密钥 / SecretKey
- 用户原始密码、Token

### 2.4 允许记录的内容

- 路径数量
- 查询耗时
- 数据库异常信息（Error 级别）

### 2.5 安全要点

- **仅管理员可访问**：通过 gRPC 拦截器鉴权。
- **路径信息不暴露给非管理员**：`oss_path` 虽不含敏感信息，但应限制访问范围。

---

## 3. 错误消息格式约定

### 3.1 gRPC 错误

| 场景 | StatusCode | Message |
|------|------------|---------|
| 数据库异常 | `Internal` | 由异常消息决定 |
| 非管理员访问 | `PermissionDenied` | 由拦截器统一处理 |

### 3.2 异常路径

- 数据库真实异常不被模块吞掉；冒泡给 gRPC 框架转为 Internal 错误。

---

## 4. 测试工具要求

### 4.1 强制框架

| 用途 | 工具 | 最低版本 |
|------|------|----------|
| 测试框架 | **xUnit** | 2.6+ |
| Mock | **Moq** | 4.20+ |
| 断言 | xunit `Assert` | 内置 |
| 数据库集成（可选） | **Testcontainers.PostgreSql** 或 `Microsoft.EntityFrameworkCore.InMemory` | 随 NuGet |

### 4.2 测试项目命名

- `Ruoyu.Study.Student.Tests.Unit` — 单元测试
- `Ruoyu.Study.Student.Tests.Integration` — 集成测试

### 4.3 测试分类

- 所有测试类放在 `OssManagement/OssPathQuery*Tests.cs`
- 通过 `--filter FullyQualifiedName~OssPathQuery` 一键执行

### 4.4 禁止事项

- 禁止在单元测试中直接 new `StudentDbContext`。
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
- `GetAllOssPathsAsync` 返回 `List<string>`，不包含 null 元素（EF Core Distinct 保证）

### 5.3 异步与并发

- 所有 I/O 方法返回 `Task` / `Task<T>`，遵循 `Async` 后缀
- 调用方使用 `await`，**禁止** `.Result` / `.Wait()`
- 使用 `.ConfigureAwait(false)`

### 5.4 注释

- 不写"做了什么"类的表面注释
- 如需注释，用单行 `// ...` 形式

---

## 6. 变更审批

- 对 `GetRegisteredOssPaths` gRPC 方法签名、proto 消息定义的任何变更，需要：
  1. 更新本文件与 `02-SPEC.md` / `03-DESIGN.md`
  2. 新增或调整对应的单元/集成测试，确保通过
- 对 `IImageFingerprintRepository.GetAllOssPathsAsync` 签名的变更需要评审，因为影响多个模块。
