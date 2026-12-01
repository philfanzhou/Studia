# OssObjectList — 规范约定 (CONVENTIONS)

## 1. 命名约定

### 1.1 类型命名

| 类别 | 规则 | 示例 |
|------|------|------|
| gRPC 服务方法 | PascalCase，与 proto rpc 名称一致 | `ListOssObjects` |
| Proto 消息 | PascalCase | `ListOssObjectsRequest`, `ListOssObjectsResponse`, `OssObjectInfo` |
| Proto 枚举 | UPPER_SNAKE_CASE 值 | `OSS_BUCKET_UNSPECIFIED`, `MISTAKES`, `UPLOADS`, `QUESTIONS` |
| 测试类 | 被测方法名 + `Tests` | `OssObjectListTests` |
| 测试方法 | `方法名_场景_预期行为` | `ListOssObjects_MistakesBucket_ReturnsMappedObjects` |

### 1.2 字段 / 属性命名

- Proto 字段：**snake_case** — `object_path`, `size`, `last_modified`
- C# 属性：**PascalCase** — `ObjectPath`, `Size`, `LastModified`
- 私有字段：**camelCase 前加下划线** — `_ossService`

### 1.3 OSS 路径约定

- 桶路径前缀：`mistakes/`、`uploads/`、`questions/`、`others/`
- 路径大小写保持与对象存储一致（本项目使用全小写片段）

---

## 2. 日志和安全要求

### 2.1 日志级别

| 级别 | 使用场景 |
|------|----------|
| `Information` | 正常列表查询（可选） |
| `Warning` | OSS 服务延迟 > 1s |
| `Error` | OSS 服务异常，必须附带 `ex` 参数 |

### 2.2 日志模板

```csharp
// 好
_logger.LogInformation("ListOssObjects called for bucket={Bucket}", bucket);
_logger.LogError(ex, "Failed to list OSS objects for bucket={Bucket}", bucket);

// 禁止：使用字符串拼接
_logger.LogError($"Failed: {bucket}");
```

### 2.3 禁止记录的内容

- OSS 访问密钥 / SecretKey
- 用户原始密码、Token

### 2.4 允许记录的内容

- 桶类型（`OssBucket` 枚举值）
- 对象数量
- 查询耗时

### 2.5 安全要点

- **仅管理员可访问**：通过 gRPC 拦截器鉴权，非管理员调用返回 PermissionDenied。
- **桶类型不做额外校验**：直接透传给 `IOssService`，由底层实现决定行为。

---

## 3. 错误消息格式约定

### 3.1 gRPC 错误

| 场景 | StatusCode | Message |
|------|------------|---------|
| OSS 服务异常 | `Internal` | 由异常消息决定 |
| 非管理员访问 | `PermissionDenied` | 由拦截器统一处理 |

### 3.2 异常路径

- OSS 真实异常不被模块吞掉；冒泡给 gRPC 框架转为 Internal 错误。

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

- 所有测试类放在 `OssManagement/OssObjectList*Tests.cs`
- 通过 `--filter FullyQualifiedName~OssObjectList` 一键执行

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
- `OssObjectInfo.LastModified` 为 `DateTimeOffset?`，映射到 proto 时 null → 0

### 5.3 异步与并发

- 所有 I/O 方法返回 `Task` / `Task<T>`，遵循 `Async` 后缀
- 调用方使用 `await`，**禁止** `.Result` / `.Wait()`
- 使用 `.ConfigureAwait(false)`

### 5.4 注释

- 不写"做了什么"类的表面注释
- 如需注释，用单行 `// ...` 形式

---

## 6. 变更审批

- 对 `ListOssObjects` gRPC 方法签名、proto 消息定义的任何变更，需要：
  1. 更新本文件与 `02-SPEC.md` / `03-DESIGN.md`
  2. 新增或调整对应的单元/集成测试，确保通过
- 对 `IOssService.ListObjectsWithBucketAsync` 签名的变更属于 ruoyu.common 包，需跨仓库评审。
