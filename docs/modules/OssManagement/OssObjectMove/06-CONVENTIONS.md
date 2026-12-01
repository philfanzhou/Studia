# OssObjectMove — 规范约定 (CONVENTIONS)

## 1. 命名约定

### 1.1 类型命名

| 类别 | 规则 | 示例 |
|------|------|------|
| gRPC 服务方法 | PascalCase，与 proto rpc 名称一致 | `MoveOssObject` |
| Proto 消息 | PascalCase | `MoveOssObjectRequest`, `MoveOssObjectResponse` |
| Proto 枚举值 | UPPER_SNAKE_CASE | `MISTAKES`, `UPLOADS`, `QUESTIONS` |
| 测试类 | 被测方法名 + `Tests` | `OssObjectMoveTests` |
| 测试方法 | `方法名_场景_预期行为` | `MoveOssObject_FromUploadsToMistakes_ReplacesPrefix` |

### 1.2 字段 / 属性命名

- Proto 字段：**snake_case** — `source_path`, `dest_bucket`, `new_path`, `success`
- C# 属性：**PascalCase** — `SourcePath`, `DestBucket`, `NewPath`, `Success`
- 私有字段：**camelCase 前加下划线** — `_ossService`

### 1.3 OSS 路径约定

- 桶路径前缀：`mistakes/`、`uploads/`、`questions/`
- 路径转换规则：
  - `uploads/xxx` → `{destPrefix}/xxx`（替换前缀）
  - `其他/xxx` → `{destPrefix}/其他/xxx`（添加前缀）
- 路径大小写比较使用 `StringComparison.OrdinalIgnoreCase`

---

## 2. 日志和安全要求

### 2.1 日志级别

| 级别 | 使用场景 |
|------|----------|
| `Information` | 正常移动操作完成 |
| `Warning` | 部分失败（复制成功但删除源文件失败） |
| `Error` | 复制失败、OSS 服务异常，必须附带 `ex` 参数 |

### 2.2 日志模板

```csharp
// 好
_logger.LogInformation("Moved OSS object: {SourcePath} → {NewPath}", sourcePath, newPath);
_logger.LogWarning(ex, "Object copied but failed to delete source: {SourcePath}", sourcePath);
_logger.LogError(ex, "Failed to copy object: {SourcePath} → {NewPath}", sourcePath, newPath);

// 禁止：使用字符串拼接
_logger.LogError($"Failed: {sourcePath}");
```

### 2.3 禁止记录的内容

- OSS 访问密钥 / SecretKey
- 用户原始密码、Token

### 2.4 允许记录的内容

- `source_path`（源路径）
- `new_path`（目标路径）
- `dest_bucket`（目标桶类型）
- 操作结果（成功/失败）

### 2.5 安全要点

- **仅管理员可执行移动**：通过 gRPC 拦截器鉴权。
- **禁止移动到 Uploads 桶**：参数校验拒绝 Unspecified 和 Uploads 桶。
- **操作日志审计**：移动操作应记录源路径和目标路径，便于事后追溯。

---

## 3. 错误消息格式约定

### 3.1 gRPC 错误

| 场景 | StatusCode | Message |
|------|------------|---------|
| `source_path` 为空 | `InvalidArgument` | `"source_path is required"` |
| `dest_bucket` 非法 | `InvalidArgument` | `"dest_bucket must be Mistakes or Questions"` |
| 复制失败 | `Internal` | `"Failed to copy object: {ex.Message}"` |
| 删除源文件失败 | `Internal` | `"Object copied but failed to delete source: {ex.Message}"` |

### 3.2 异常路径

- 复制失败：异常被捕获转为 `RpcException(Internal)`，不删除源文件。
- 删除源文件失败：异常被捕获转为 `RpcException(Internal)`，目标文件已存在。
- 两种失败场景的错误消息不同，便于调用方区分。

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

- 所有测试类放在 `OssManagement/OssObjectMove*Tests.cs`
- 通过 `--filter FullyQualifiedName~OssObjectMove` 一键执行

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
- `MoveOssObjectRequest.SourcePath` 为 `string`，空白时由校验拦截

### 5.3 异步与并发

- 所有 I/O 方法返回 `Task` / `Task<T>`，遵循 `Async` 后缀
- 调用方使用 `await`，**禁止** `.Result` / `.Wait()`
- 使用 `.ConfigureAwait(false)`

### 5.4 事务与一致性

- 移动操作非事务性：复制和删除是两个独立的 OSS 操作
- 复制成功但删除失败时，目标文件已存在，需运维手动处理
- 不涉及数据库事务

### 5.5 注释

- 不写"做了什么"类的表面注释
- 如需注释，用单行 `// ...` 形式
- 对"先复制后删除"和"部分失败处理"等非直觉行为应加注释说明

---

## 6. 变更审批

- 对 `MoveOssObject` gRPC 方法签名、proto 消息定义的任何变更，需要：
  1. 更新本文件与 `02-SPEC.md` / `03-DESIGN.md`
  2. 新增或调整对应的单元/集成测试，确保通过
- 对路径转换规则的变更是重大变更，可能导致已移动对象的路径不一致，**必须提交单独设计评审**。
- 对 `IOssService.CopyObjectAsync` / `DeleteAsync` 签名的变更属于 ruoyu.common 包，需跨仓库评审。
