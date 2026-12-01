# OssObjectList — 规格与功能要求 (SPEC)

## 1. 功能概述

OssObjectList 模块负责列出指定 OSS 存储桶中的所有对象，返回每个对象的路径、大小和最后修改时间。其核心职责是：**为管理员提供存储桶内容的可见性，支撑存储管理与孤立对象排查**。

模块提供 1 类能力：

1. 按桶类型列出对象（`ListOssObjects`）

相关用户故事见 [01-FEATURE.md](./01-FEATURE.md)。

---

## 2. 功能要求清单

### 2.1 对象列表查询

- [x] **REQ-LIST-01**：给定桶类型，直接透传给 `IOssService.ListObjectsWithBucketAsync`，返回该桶内所有对象的列表。
- [x] **REQ-LIST-02**：每个对象信息包含 `ObjectPath`（string）、`Size`（long，字节）、`LastModified`（long，Unix 秒时间戳）。
- [x] **REQ-LIST-03**：`LastModified` 不存在时返回 0。
- [x] **REQ-LIST-04**：桶类型通过 `MapOssBucket` 正确映射 proto `OssBucket` 到 `Common.Oss.OssBucket` 枚举后透传。
- [x] **REQ-LIST-05**：仅管理员可调用此接口。
- [x] **REQ-LIST-06**：支持可选的 `prefix` 参数，按前缀筛选对象列表；prefix 为空时返回全部对象。

---

## 3. 详细验收标准（可自动验证）

### 3.1 正常查询

**场景 A：列出 Mistakes 桶**
- 给定桶类型 = Mistakes
- 当调用 `ListOssObjects`
- 则 `IOssService.ListObjectsWithBucketAsync(OssBucket.Mistakes)` 被调用，返回的对象逐个映射为 `OssObjectInfo` proto 消息

**场景 B：空桶**
- 给定桶类型 = Questions，桶内无对象
- 当调用 `ListOssObjects`
- 则返回 `ListOssObjectsResponse`，`Objects` 列表为空

### 3.2 桶类型透传

**场景 C：任意桶类型直接透传**
- 给定桶类型 = 任意 `OssBucket` 枚举值
- 当调用 `ListOssObjects`
- 则 `(Common.Oss.OssBucket)request.Bucket` 被直接传给 `IOssService.ListObjectsWithBucketAsync`，结果取决于 IOssService 实现

### 3.3 权限

**场景 D：非管理员调用**
- 给定非管理员身份
- 当调用 `ListOssObjects`
- 则被 gRPC 拦截器拒绝（非本模块代码，由基础设施保证）

---

## 4. 非功能需求

### 4.1 性能

| 指标 | 目标 | 备注 |
|------|------|------|
| 对象列表查询响应时间 | P95 < 500ms | 依赖 IOssService.ListObjectsWithBucketAsync |
| 大量对象时 | 建议分页查询（当前未实现） | 未来优化项 |

### 4.2 安全

- **仅管理员可访问**：通过 gRPC 拦截器在入口层鉴权。
- **桶类型不做额外校验**：直接透传给 `IOssService`，由底层实现决定行为。
- **操作日志审计**：列表操作应被记录。

### 4.3 可靠性

- 依赖 `IOssService` 的可用性；OSS 服务不可用时异常向上冒泡。
- 返回的对象信息为查询时刻的快照，不保证强一致性。

### 4.4 可观测性

- 对象列表延迟 > 1s 时应告警。
- 监控存储桶使用率（> 80% 告警）。

---

## 5. 测试策略

### 5.1 覆盖率目标

- 对 `ListOssObjects` gRPC 方法的所有分支 **100% 覆盖**。

### 5.2 必须测试的错误路径

1. `IOssService.ListObjectsWithBucketAsync` 抛出异常时，异常正确冒泡。
2. 返回的对象列表为空时的处理。
3. `LastModified` 为 null 时映射为 0。

### 5.3 测试环境要求

- **单元测试**：使用 `xUnit` + `Moq`，通过 `Mock<IOssService>` 提供模拟数据。
- **集成测试**：使用 `LocalFileOssService` 或 Testcontainers 验证真实 OSS 行为。

### 5.4 禁止事项

- 禁止在单元测试中使用真实 OSS 账号。
- 禁止测试依赖特定执行时间。
