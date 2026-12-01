# OssObjectMove — 规格与功能要求 (SPEC)

## 1. 功能概述

OssObjectMove 模块负责将 OSS 对象从一个位置移动到指定桶，采用"计算目标路径 → 复制到目标 → 删除源文件"的执行顺序。其核心职责是：**在保证数据安全的前提下完成对象跨桶移动，仅允许移动到 Mistakes 或 Questions 桶**。

模块提供 1 类能力：

1. 移动 OSS 对象（`MoveOssObject`）

相关用户故事见 [01-FEATURE.md](./01-FEATURE.md)。

---

## 2. 功能要求清单

### 2.1 对象移动

- [ ] **REQ-MOVE-01**：给定有效的 `source_path` 和 `dest_bucket`（Mistakes/Questions），将对象从源路径移动到目标桶。
- [ ] **REQ-MOVE-02**：`source_path` 为空或空白时返回 `InvalidArgument` 错误。
- [ ] **REQ-MOVE-03**：`dest_bucket` 为 Unspecified 或 Uploads 时返回 `InvalidArgument` 错误。
- [ ] **REQ-MOVE-04**：路径转换规则：源路径以 `uploads/` 开头时，替换前缀为目标桶前缀；否则在路径前添加 `{destPrefix}/`。
- [ ] **REQ-MOVE-05**：执行顺序：先 `CopyObjectAsync`，成功后 `DeleteAsync` 源文件。
- [ ] **REQ-MOVE-06**：复制失败时抛出异常，不删除源文件。
- [ ] **REQ-MOVE-07**：删除源文件失败时抛出异常，但目标文件已存在。
- [ ] **REQ-MOVE-08**：移动成功后返回 `MoveOssObjectResponse { Success=true, NewPath=newPath }`。
- [ ] **REQ-MOVE-09**：仅管理员可调用此接口。

---

## 3. 详细验收标准（可自动验证）

### 3.1 正常移动

**场景 A：从 Uploads 移动到 Mistakes**
- 给定 `source_path = "uploads/student1/2024/01/img.jpg"`, `dest_bucket = Mistakes`
- 当调用 `MoveOssObject`
- 则 `newPath = "mistakes/student1/2024/01/img.jpg"`
- 且 `CopyObjectAsync("uploads/student1/2024/01/img.jpg", "mistakes/student1/2024/01/img.jpg")` 被调用
- 且 `DeleteAsync("uploads/student1/2024/01/img.jpg")` 被调用
- 且返回 `Success=true, NewPath="mistakes/student1/2024/01/img.jpg"`

**场景 B：从非 Uploads 路径移动到 Questions**
- 给定 `source_path = "others/file.dat"`, `dest_bucket = Questions`
- 当调用 `MoveOssObject`
- 则 `newPath = "questions/others/file.dat"`
- 且 `CopyObjectAsync("others/file.dat", "questions/others/file.dat")` 被调用
- 且 `DeleteAsync("others/file.dat")` 被调用

### 3.2 参数校验

**场景 C：空源路径**
- 给定 `source_path = ""`
- 当调用 `MoveOssObject`
- 则抛出 `RpcException(InvalidArgument, "source_path is required")`

**场景 D：Unspecified 目标桶**
- 给定 `dest_bucket = Unspecified`
- 当调用 `MoveOssObject`
- 则抛出 `RpcException(InvalidArgument, "dest_bucket must be Mistakes or Questions")`

**场景 E：Uploads 目标桶**
- 给定 `dest_bucket = Uploads`
- 当调用 `MoveOssObject`
- 则抛出 `RpcException(InvalidArgument, "dest_bucket must be Mistakes or Questions")`

### 3.3 复制失败

**场景 F：复制抛出异常**
- 给定 `CopyObjectAsync` 抛出 `IOException`
- 当调用 `MoveOssObject`
- 则抛出 `RpcException(Internal, "Failed to copy object: ...")`
- 且 `DeleteAsync` **未**被调用

### 3.4 删除源文件失败

**场景 G：删除源文件抛出异常**
- 给定 `CopyObjectAsync` 成功，`DeleteAsync` 抛出 `IOException`
- 当调用 `MoveOssObject`
- 则抛出 `RpcException(Internal, "Object copied but failed to delete source: ...")`
- 且目标文件已存在于 OSS

---

## 4. 非功能需求

### 4.1 性能

| 指标 | 目标 | 备注 |
|------|------|------|
| 移动操作响应时间 | P95 < 2s | 依赖 CopyObjectAsync + DeleteAsync |
| 大文件移动 | 10MB 以内 < 5s | 依赖 OSS 服务端复制性能 |

### 4.2 安全

- **仅管理员可执行**：通过 gRPC 拦截器鉴权。
- **禁止移动到 Uploads 桶**：参数校验拒绝。
- **操作日志审计**：移动操作应记录源路径和目标路径。

### 4.3 可靠性 / 一致性

- **先复制后删除**：保证源文件在复制成功前不被删除。
- **部分失败处理**：复制成功但删除失败时，目标文件已存在，需手动处理。
- **不可逆操作**：移动完成后源文件被删除，无法自动恢复。

### 4.4 可观测性

- 监控对象移动成功率。
- 监控移动操作耗时。
- 复制失败和删除失败分别记录 Error 日志。

---

## 5. 测试策略

### 5.1 覆盖率目标

- 对 `MoveOssObject` gRPC 方法的所有分支 **100% 覆盖**。

### 5.2 必须测试的错误路径

1. `source_path` 为空时返回 `InvalidArgument`。
2. `dest_bucket` 为 Unspecified/Uploads 时返回 `InvalidArgument`。
3. `CopyObjectAsync` 抛出异常时，`DeleteAsync` 未被调用。
4. `DeleteAsync` 抛出异常时，异常消息包含"copied but failed to delete source"。
5. 路径转换规则（`uploads/` 前缀替换 vs 添加前缀）。

### 5.3 测试环境要求

- **单元测试**：使用 `xUnit` + `Moq`，通过 `Mock<IOssService>` 提供模拟数据。

### 5.4 禁止事项

- 禁止使用真实 OSS 账号跑单元测试。
- 禁止测试依赖特定执行时间。
