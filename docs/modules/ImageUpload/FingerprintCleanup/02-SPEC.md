# 指纹清理后台服务 — 功能规格（SPEC）

> 文档版本：v1.0  
> 对应代码：`src/Host/Services/ImageUpload/FingerprintCleanupWorker.cs`  
> 对应测试：`test/Workers/FingerprintCleanupWorkerTests.cs`

---

## 1. 功能概述

`FingerprintCleanupWorker` 是一个继承自 ASP.NET Core `BackgroundService` 的后台定时服务。它的职责是：

1. 周期性地扫描 `ImageUploadRecords` 表；
2. 根据 `UploadStatus` 枚举和配置的保留天数识别"过期"记录；
3. 按批次清除每条过期记录所关联的：`ImageFingerprints` 表行、`ImageUploadRecords` 表行，以及 OSS 上的图片文件。

核心思想：**数据库先行、OSS 随后、异常隔离、批量处理。**

### 用户故事映射

- **US1：** 系统管理员希望自动清理，防止数据堆积。→ 对应 FR-1 ~ FR-4。
- **US2：** 应用开发者希望多状态差异化保留，清理过程稳定。→ 对应 FR-2、FR-5、FR-6。

---

## 2. 功能要求清单（Functional Requirements）

每一项均可通过单元测试或集成测试独立验证。

- [ ] **FR-1 后台服务注册与启动** — 服务成功注册为 `AddHostedService`，在应用启动后被宿主框架启动并进入 `ExecuteAsync` 主循环。
- [ ] **FR-2 四种状态的过期识别** — 分别以 `CompletedRetentionDays`（对应 UnderReview 状态）/ `FailedRetentionDays` / `ReturnedRetentionDays` / `StalePendingRetentionDays` 作为保留期，用 `CreatedAt < now - retentionDays` 判断过期。
- [ ] **FR-3 UnderReview 状态记录的清理** — Status = UnderReview 且超过保留期的记录被删除。
- [ ] **FR-4 Failed 状态记录的清理** — Status = Failed 且超过保留期的记录被删除。
- [ ] **FR-5 Returned 状态记录的清理** — Status = Returned 且超过保留期的记录被删除。
- [ ] **FR-6 长期 Pending（Stale）的清理** — Status = Pending 且超过 `StalePendingRetentionDays` 的记录被删除（用于处理"卡住"的记录）。
- [ ] **FR-7 保留期内的记录不被清理** — 未达到 cutoff 时间的记录（无论状态）在清理后仍然存在于数据库中。
- [ ] **FR-8 关联指纹记录的级联删除** — 删除上传记录前，必须先通过 `IImageFingerprintRepository.RemoveByUploadRecordIdAsync(record.Id)` 删除其指纹。
- [ ] **FR-9 上传记录的删除** — 通过 `IImageUploadRecordRepository.DeleteAsync(record.Id)` 删除记录主体。
- [ ] **FR-10 SaveChanges 提交** — 每次单条记录的指纹+记录删除后立即调用 `IUnitOfWork.SaveChangesAsync`，使得数据库变更在 OSS 删除之前落盘。
- [ ] **FR-11 OSS 文件删除** — 对 `ImagePaths` 列表中的每个路径调用 `IOssService.DeleteAsync(path)`。
- [ ] **FR-12 无图片路径的记录** — `ImagePaths.Count == 0` 的记录仍然能被正常清理，不抛异常。
- [ ] **FR-13 批量分页循环** — 使用 `BatchSize`（默认 500）作为每批条数，循环查询 `GetExpiredRecordsAsync(status, cutoff, batchSize)`，直到返回空列表为止。
- [ ] **FR-14 启动延迟** — 首次清理在服务进入 `ExecuteAsync` 后延迟 2 分钟（`TimeSpan.FromMinutes(2)`）再开始。
- [ ] **FR-15 循环间隔** — 相邻两次清理之间等待 `IntervalHours` 配置的小时数（默认 6 小时）。
- [ ] **FR-16 支持 CancellationToken** — 主循环、Task.Delay、各子方法均检查 `stoppingToken`，收到取消信号后尽快退出。
- [ ] **FR-17 清理周期异常隔离** — 单次 `CleanupAsync` 抛出异常被 `try/catch` 捕获并记录 `LogError`，不会终止整个后台服务。
- [ ] **FR-18 OSS 删除异常隔离** — 单个 OSS `DeleteAsync` 抛出异常被吞掉（safe delete），不影响后续记录或其他文件。
- [ ] **FR-19 可配置项** — 通过 `IOptions<FingerprintCleanupOptions>` 读取，允许 `appsettings.json` 中 `FingerprintCleanup` 配置节覆盖默认值。
- [ ] **FR-20 日志输出** — 至少在：服务启动、每次清理开始、每个状态清理完成（带数量和 cutoff 日期）、每次清理结束（带总数）、异常发生时输出日志。

---

## 3. 详细验收标准

以下每条场景都可通过"准备数据库种子 → 触发清理 → 断言数据库 / mock 调用"来自动验证。

### 场景 1 — UnderReview 过期记录被删除

**Req:** FR-2, FR-3  
**Given:**
- 配置 `CompletedRetentionDays = 30`
- 数据库中存在一条 `Status = UnderReview`、`CreatedAt = now - 35 days` 的记录 R1，附带一条指纹 F1 和 OSS 路径 `uploads/r1.jpg`
- 同时存在一条 `Status = UnderReview`、`CreatedAt = now - 10 days` 的记录 R2

**When:**
- 触发一次完整的 `CleanupAsync`

**Then:**
- `uploadRecordRepo.GetByIdAsync(R1.Id)` 返回 `null`
- `fingerprintRepo.ExistsByOssPathAsync("uploads/r1.jpg")` 返回 `false`
- `ossService.DeleteAsync("uploads/r1.jpg")` 被调用恰好 1 次
- `uploadRecordRepo.GetByIdAsync(R2.Id)` 非 null

---

### 场景 2 — Failed 记录保留期内不被删

**Req:** FR-2, FR-4, FR-7  
**Given:**
- 配置 `FailedRetentionDays = 7`
- 存在一条 `Status = Failed`、`CreatedAt = now - 5 days` 的记录

**When:**
- 触发一次完整的 `CleanupAsync`

**Then:**
- 记录在数据库中仍然存在，`Status == Failed`

---

### 场景 3 — Stale Pending 记录被清理

**Req:** FR-6  
**Given:**
- 配置 `StalePendingRetentionDays = 7`
- 存在一条 `Status = Pending`、`CreatedAt = now - 10 days` 的记录

**When:**
- 触发一次完整的 `CleanupAsync`

**Then:**
- 记录被删除

---

### 场景 4 — 无图片路径的记录也能被清理

**Req:** FR-12  
**Given:**
- 一条 `Status = UnderReview`、`CreatedAt = now - 35 days`、`ImagePaths = []` 的记录

**When:**
- 触发一次完整的 `CleanupAsync`

**Then:**
- 方法不抛异常
- 记录被删除
- `ossService.DeleteAsync` 从未被调用

---

### 场景 5 — OSS 删除失败不影响数据库清理

**Req:** FR-18  
**Given:**
- 两条过期 UnderReview 记录 R1、R2
- mock `ossService.DeleteAsync(R1.path)` 抛出 `Exception("OSS down")`
- mock `ossService.DeleteAsync(R2.path)` 返回 `true`

**When:**
- 触发一次完整的 `CleanupAsync`

**Then:**
- R1 与 R2 均已从数据库删除
- 不抛出未处理异常

---

### 场景 6 — 批量循环直到耗尽

**Req:** FR-13  
**Given:**
- `BatchSize = 5`
- 数据库中插入 13 条 UnderReview 过期记录

**When:**
- 触发一次完整的 `CleanupAsync`

**Then:**
- 13 条全部被删除
- `GetExpiredRecordsAsync` 至少被调用 3 次（5 + 5 + 3）

---

### 场景 7 — CancellationToken 可取消

**Req:** FR-16  
**Given:**
- 已设置 `CancellationTokenSource.CancelAfter(50ms)`
- `GetExpiredRecordsAsync` 故意慢返回

**When:**
- 以取消中的 token 调用 `CleanupAsync`

**Then:**
- 方法在合理时间内返回，不无限阻塞

---

### 场景 8 — 配置项绑定

**Req:** FR-19  
**Given:**
- `appsettings.json` 中 `FingerprintCleanup:IntervalHours = 2`、`CompletedRetentionDays = 14`

**When:**
- 通过宿主启动并解析 `IOptions<FingerprintCleanupOptions>`

**Then:**
- `options.Value.IntervalHours == 2`
- `options.Value.CompletedRetentionDays == 14`
- 其他项保持默认值

---

## 4. 非功能需求（NFR）

- **NFR-1 性能**：单次清理能处理 ≥ 10 000 条过期记录（分 20 批，每批 500）。单条记录清理（不含 OSS 网络 I/O）应 ≤ 10 ms。
- **NFR-2 稳定性**：服务生命周期内单次清理失败率 ≤ 0.1%（OSS 端失败单独计，不计入整体失败）。
- **NFR-3 可观测性**：每次清理产出至少 1 条 INFO 级日志，包含 `status`、`count`、`cutoff`、`totalDeleted` 字段，方便接入结构化日志系统（ELK / Loki）。
- **NFR-4 安全**：不将学生 ID、图片原始文件名等敏感信息以明文写入日志（OSS 路径可记录，因为路径本身为内部 ID）。
- **NFR-5 可配置**：所有保留期、间隔、批大小均可通过 `appsettings.json` 覆盖，无需重新编译。
- **NFR-6 并发安全**：本服务作为单例 HostedService 运行，内部通过创建 DI Scope 解析 Scoped Repository，避免 DbContext 并发问题。
- **NFR-7 优雅关闭**：主循环响应 `stoppingToken`，在主机 StopAsync 触发时 5 秒内退出。

---

## 5. 测试策略

| 层面 | 工具 | 覆盖范围 |
|------|------|----------|
| 单元测试 | xUnit + Moq + EF Core InMemory | FR-2 ~ FR-13, FR-17, FR-18 |
| 集成测试 | TestServer + 真实 PostgreSQL（可选） | FR-1, FR-19, NFR-6 |
| 手工验证 | 观察生产日志 / 指标 | NFR-1, NFR-3 |

### 推荐的测试组合

1. **正向用例**：四种状态各一条过期 + 各一条未过期，验证仅过期被删。
2. **边界用例**：时间正好等于 cutoff 的记录不删；时间仅差 1 秒过期的记录不删。
3. **批量用例**：构造 `2 * BatchSize + 1` 条数据，验证分页循环。
4. **异常用例**：Repository 抛异常、OSS 抛异常、SaveChanges 抛异常三种场景。
5. **取消用例**：提前触发 `CancellationToken`，观察循环立即退出。

测试命令：

```bash
dotnet test --filter "FullyQualifiedName~FingerprintCleanupWorkerTests"
```
