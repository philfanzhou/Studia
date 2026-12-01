# OssPathQuery — 规格与功能要求 (SPEC)

## 1. 功能概述

OssPathQuery 模块负责查询所有已在数据库中注册的 OSS 路径，从 `image_fingerprint` 表的 `oss_path` 列获取去重后的路径集合。其核心职责是：**为管理员提供数据库中已注册路径的可见性，支撑孤立对象识别与存储清理**。

模块提供 1 类能力：

1. 获取所有已注册 OSS 路径（`GetRegisteredOssPaths`）

相关用户故事见 [01-FEATURE.md](./01-FEATURE.md)。

---

## 2. 功能要求清单

### 2.1 路径查询

- [ ] **REQ-PATH-01**：调用 `GetRegisteredOssPaths` 返回所有去重后的 `oss_path` 列表。
- [ ] **REQ-PATH-02**：路径来源为 `image_fingerprint` 表的 `oss_path` 列，经 `DISTINCT` 去重。
- [ ] **REQ-PATH-03**：无已注册路径时返回空列表。
- [ ] **REQ-PATH-04**：仅管理员可调用此接口。
- [ ] **REQ-PATH-05**：查询使用 `idx_image_fingerprint_oss_path` 索引保证性能。

---

## 3. 详细验收标准（可自动验证）

### 3.1 正常查询

**场景 A：返回已注册路径**
- 给定 `image_fingerprint` 表中存在 5 条记录（其中 2 条 `oss_path` 相同）
- 当调用 `GetRegisteredOssPaths`
- 则返回 4 条去重后的路径

**场景 B：空表**
- 给定 `image_fingerprint` 表为空
- 当调用 `GetRegisteredOssPaths`
- 则返回空列表

### 3.2 权限

**场景 C：非管理员调用**
- 给定非管理员身份
- 当调用 `GetRegisteredOssPaths`
- 则被 gRPC 拦截器拒绝

---

## 4. 非功能需求

### 4.1 性能

| 指标 | 目标 | 备注 |
|------|------|------|
| 查询响应时间 | P95 < 200ms | 依赖 `idx_image_fingerprint_oss_path` 索引 |
| 大量路径时 | 路径数量 > 10000 时仍需满足性能目标 | 需验证索引命中 |

### 4.2 安全

- **仅管理员可访问**：通过 gRPC 拦截器鉴权。
- **路径信息不敏感**：`oss_path` 不含用户隐私，但应避免暴露给非管理员。

### 4.3 可靠性

- 依赖数据库可用性；数据库不可用时异常向上冒泡。
- 返回的路径为查询时刻的快照，不保证强一致性。

### 4.4 可观测性

- 查询耗时 > 200ms 时应记录 Warning 日志。

---

## 5. 测试策略

### 5.1 覆盖率目标

- 对 `GetRegisteredOssPaths` gRPC 方法 **100% 覆盖**。
- 对 `ImageFingerprintRepository.GetAllOssPathsAsync` **100% 覆盖**。

### 5.2 必须测试的错误路径

1. `GetAllOssPathsAsync` 抛出数据库异常时，异常正确冒泡。
2. 返回空列表时的处理。
3. 路径去重正确性。

### 5.3 测试环境要求

- **单元测试**：使用 `xUnit` + `Moq`，通过 `Mock<IImageFingerprintRepository>` 提供模拟数据。
- **集成测试**：使用 InMemory 或 Testcontainers PostgreSQL 验证真实数据库行为。

### 5.4 禁止事项

- 禁止在单元测试中直接访问 `StudentDbContext`。
- 禁止使用真实 OSS 账号（本模块不涉及 OSS 调用）。
