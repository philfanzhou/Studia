# OssObjectDelete — 规格与功能要求 (SPEC)

## 1. 功能概述

OssObjectDelete 模块负责删除指定的 OSS 对象及其关联的指纹数据。其核心职责是：**在保证数据一致性的前提下安全删除 OSS 对象，先清理指纹再删对象**。

模块提供 1 类能力：

1. 删除 OSS 对象及关联指纹（`DeleteOssObject`）

相关用户故事见 [01-FEATURE.md](./01-FEATURE.md)。

---

## 2. 功能要求清单

### 2.1 对象删除

- [ ] **REQ-DEL-01**：给定有效的 `object_path`，删除对应的 OSS 对象及关联的指纹数据。
- [ ] **REQ-DEL-02**：执行顺序为：清理指纹 → 保存数据库 → 删除 OSS 对象。
- [ ] **REQ-DEL-03**：指纹清理失败（如指纹不存在）不阻塞 OSS 删除，异常被静默捕获（不记录日志）。
- [ ] **REQ-DEL-04**：`object_path` 为空或空白时返回 `InvalidArgument` 错误。
- [ ] **REQ-DEL-05**：删除操作幂等：OSS 对象不存在时 `DeleteAsync` 返回 false，但 `BoolResponse.Success` 应反映实际删除结果。
- [ ] **REQ-DEL-06**：仅管理员可调用此接口。
- [ ] **REQ-DEL-07**：`object_path` 以 `uploads/` 开头时返回 `InvalidArgument` 错误，保护 Uploads 桶不被直接删除。

---

## 3. 详细验收标准（可自动验证）

### 3.1 正常删除

**场景 A：删除非 Uploads 桶对象**
- 给定 `object_path = "mistakes/img1.jpg"`，指纹存在
- 当调用 `DeleteOssObject`
- 则 `_fingerprintRepository.RemoveByOssPathAsync("mistakes/img1.jpg")` 被调用
- 且 `_unitOfWork.SaveChangesAsync()` 被调用
- 且 `_ossService.DeleteAsync("mistakes/img1.jpg")` 被调用
- 且返回 `BoolResponse { Success = true }`

**场景 B：删除无指纹关联的对象**
- 给定 `object_path = "others/file.dat"`，指纹不存在
- 当调用 `DeleteOssObject`
- 则 `RemoveByOssPathAsync` 被调用（但无记录被删除）
- 且 `SaveChangesAsync` 被调用
- 且 `DeleteAsync` 被调用
- 且返回 `BoolResponse { Success = true }`

### 3.2 参数校验

**场景 C：空路径**
- 给定 `object_path = ""`
- 当调用 `DeleteOssObject`
- 则抛出 `RpcException(StatusCode.InvalidArgument, "object_path is required")`

**场景 D：Uploads 桶保护**
- 给定 `object_path = "uploads/student-1/test.jpg"`
- 当调用 `DeleteOssObject`
- 则抛出 `RpcException(StatusCode.InvalidArgument, "Cannot delete objects from uploads bucket")`

### 3.3 OSS 删除失败

**场景 E：OSS 删除返回 false**
- 给定 `_ossService.DeleteAsync` 返回 false
- 当调用 `DeleteOssObject`
- 则返回 `BoolResponse { Success = false, ErrorMessage = "Failed to delete object" }`

---

## 4. 非功能需求

### 4.1 性能

| 指标 | 目标 | 备注 |
|------|------|------|
| 删除操作响应时间 | P95 < 1s | 依赖 IOssService.DeleteAsync |
| OSS 操作失败率 | < 1% | 超过时告警 |

### 4.2 安全

- **仅管理员可执行**：通过 gRPC 拦截器鉴权。
- **操作日志审计**：删除操作应完整记录对象路径和结果。

### 4.3 可靠性 / 一致性

- **先落库、再删对象**：指纹清理与数据库保存在同一事务内，OSS 删除在事务外。
- **指纹清理容错**：指纹清理异常被静默捕获，不影响 OSS 删除。
- **幂等性**：对象不存在时操作不报错。

### 4.4 可观测性

- 监控 OSS 操作失败率。
- 监控删除操作日志。
- OSS 操作失败率 > 1% 时告警。

---

## 5. 测试策略

### 5.1 覆盖率目标

- 对 `DeleteOssObject` gRPC 方法的所有分支 **100% 覆盖**。

### 5.2 必须测试的错误路径

1. `object_path` 为空时返回 `InvalidArgument`。
2. 指纹清理抛出异常时，OSS 删除仍被执行。
3. `IOssService.DeleteAsync` 返回 false 时，返回失败响应。
4. `IOssService.DeleteAsync` 抛出异常时，异常冒泡。

### 5.3 测试环境要求

- **单元测试**：使用 `xUnit` + `Moq`，通过 `Mock<IOssService>` 和 `Mock<IImageFingerprintRepository>` 提供模拟数据。

### 5.4 禁止事项

- 禁止使用真实 OSS 账号跑单元测试。
- 禁止测试依赖特定执行时间。
