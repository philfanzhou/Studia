# ImageFingerprint — 规格与功能要求 (SPEC)

## 1. 功能概述

ImageFingerprint 模块负责为每位学生上传的图片生成基于 SHA256 的哈希指纹，并在 `image_fingerprint` 表中持久化存储。其核心职责是：**在上传路径上做精确去重，在删除/修改路径上同步维护指纹与上传记录、OSS 文件的一致性**。

模块提供 6 类能力：

1. 计算图片指纹（`ComputeSha256Hash`，私有静态方法）
2. 批量检测重复（`GetByHashesAndStudentIdAsync`）
3. 保存指纹记录（`AddRangeAsync`）
4. 按上传记录移除指纹（`RemoveByUploadRecordIdAsync`）
5. 按 OSS 路径移除指纹（`RemoveByOssPathAsync`）
6. 图片存在性预检（`CheckImagesExistAsync`，Domain Service 公开方法）

相关用户故事见 [01-FEATURE.md](./01-FEATURE.md)。

---

## 2. 功能要求清单

以下每项均可作为一条独立的测试用例或验收条目。

### 2.1 指纹计算

- [ ] **REQ-HASH-01**：给定任意非空 `byte[]`，返回长度为 64 的小写十六进制字符串。
- [ ] **REQ-HASH-02**：相同 `byte[]` 在两次调用中返回完全一致的字符串。
- [ ] **REQ-HASH-03**：不同 `byte[]`（仅差 1 字节）返回不同字符串。
- [ ] **REQ-HASH-04**：空 `byte[]`（`new byte[0]`）返回 SHA256 对空串的标准值 `e3b0c44298fc1c149afbf4c8996fb92427ae41e4649b934ca495991b7852b855`。
- [ ] **REQ-HASH-05**：输入为 `null` 时由调用方判空处理；`ComputeSha256Hash` 不单独防御 `null`，交由 `SHA256.HashData` 抛出 `ArgumentNullException`。

### 2.2 指纹仓储

- [ ] **REQ-REPO-01**：`AddRangeAsync(List<ImageFingerprintModel>)` 能够批量写入多条指纹记录，每条都有独立 `Guid` 作为主键。
- [ ] **REQ-REPO-02**：`GetByHashesAndStudentIdAsync(hashes, studentId)` 仅返回同时匹配 `studentId` 且 hash 在输入列表中的记录。
- [ ] **REQ-REPO-03**：`GetByHashesAndStudentIdAsync` 对不存在的 hash / 不属于该学生的 hash 不返回任何记录。
- [ ] **REQ-REPO-04**：`RemoveByUploadRecordIdAsync(uploadRecordId)` 删除所有 `upload_record_id` 等于给定值的记录。
- [ ] **REQ-REPO-05**：`RemoveByOssPathAsync(ossPath)` 删除所有 `oss_path` 等于给定值的记录。
- [ ] **REQ-REPO-06**：`ExistsByOssPathAsync(ossPath)` 返回该 OSS 路径是否有对应指纹记录。
- [ ] **REQ-REPO-07**：`GetAllOssPathsAsync()` 返回表中所有去重后的 `oss_path` 集合（供运维工具用）。

### 2.3 上传路径去重

- [ ] **REQ-UPLOAD-01**：一次调用 `UploadImagesFromStagingAsync` 传入两张相同字节图片的 staging 路径时，`Success=false`，`Duplicates` 中至少返回一条，对应重复图片在当次 batch 中的索引。
- [ ] **REQ-UPLOAD-02**：一次调用 `UploadImagesFromStagingAsync` 传入 staging 路径下相同图片时，同上拒绝。
- [ ] **REQ-UPLOAD-03**：一次调用 `AppendImagesToRecordAsync` 追加相同图片时，同上拒绝。
- [ ] **REQ-UPLOAD-04**：历史记录中已有某张图片 hash，本次新上传相同图片时，`Success=false`，`Duplicates` 中返回对应的历史 `UploadRecordId` 与 `CreatedAt`。
- [ ] **REQ-UPLOAD-05**：上传失败时（同批去重、跨批去重、或异常回滚），已上传到 OSS 的临时文件会被 `SafeDeleteOssFile(s)Async` 清理。
- [ ] **REQ-UPLOAD-06**：上传成功时，调用 `AddRangeAsync` 写入的指纹条数与 `record.ImagePaths.Count` 完全一致，且每条指纹的 `image_index` 等于其在 `ImagePaths` 中的下标。

### 2.3.1 client_hashes 透传（性能优化通道，不改变去重语义）

- [ ] **REQ-CLIENTHASH-01**：`UploadImagesFromStagingAsync` 与 `AppendImagesToRecordAsync` 接受可选参数 `clientHashes`（gRPC 字段 `client_hashes`，由 BFF 在 `upload-part` 阶段计算并缓存后透传）。
- [ ] **REQ-CLIENTHASH-02**：当 `clientHashes != null` 且 `clientHashes.Count == stagingPaths.Count` 且每项均为非空字符串时，后端**直接采用** `clientHashes` 做同批/跨批去重，**不调用** `IOssService.DownloadAsync(stagingPath)`。
- [ ] **REQ-CLIENTHASH-03**：当 `clientHashes` 为 `null`、数量与 `stagingPaths` 不匹配、或包含空/空白项时，后端**回退**到下载 staging 文件并本地 `ComputeSha256Hash` 的原有逻辑，去重结果必须与历史完全一致。
- [ ] **REQ-CLIENTHASH-04**：`clientHashes` 通道不影响 `Duplicates`、`Success`、指纹写入字段（`hash` / `student_id` / `upload_record_id` / `image_index` / `oss_path`）的语义；同一字节流经两条通道得到的 `hash` 必须相同。
- [ ] **REQ-CLIENTHASH-05**：`client_hashes` 字段为可选，BFF 重启/缓存未命中时不发送（或发送空列表），后端必须能独立完成去重，不依赖 BFF 缓存。

### 2.4 删除 / 修改路径的级联一致性

- [ ] **REQ-DELETE-01**：调用 `DeleteUploadRecordAsync` 后，该 `upload_record_id` 对应的指纹记录的 `upload_record_id` 被置为 NULL（而非删除），指纹保留。后续由懒验证（见 2.7 节）或对账任务（见 2.7 节 REQ-RECON-01~03）决定是否清理。
- [ ] **REQ-DELETE-02**：调用 `RemoveImagesFromRecordAsync` 移除图片时，被移除图片对应的指纹记录同步删除（按 OssPath 删，图片确实从 OSS 删除）；剩余图片的指纹保留。
- [ ] **REQ-DELETE-03**：调用 `RemoveImageFromRecordAsync` 按索引删除单张图片时，该图片对应指纹同步删除（按 OssPath 删）。
- [ ] **REQ-DELETE-04**：调用 `RotateUploadImageAsync` 旋转图片后，旧路径指纹被删除，新路径指纹被写入，旋转前后同一记录的指纹总数不变。
- **REQ-DELETE-05**：已退役（2026-11-30）：`RemoveProcessedImagesAsync` 与 `/api/uploads/{recordId}/remove-processed` 随 Mistake 来源集成一并删除（Emenda #23 已删除调用方）。已有指纹的保留与懒验证仍按 REQ-LAZY / REQ-RECON 执行。

### 2.5 存在性预检

- [ ] **REQ-CHECK-01**：`CheckImagesExistAsync(studentId, hashes)` 返回的 `List<ImageExistenceResult>` 长度等于输入 hashes 长度。
- [ ] **REQ-CHECK-02**：结果集合的第 `i` 项 `ImageIndex == i`，与输入顺序严格一致。
- [ ] **REQ-CHECK-03**：若第 `i` 个 hash 已存在，则 `Exists=true`，`UploadRecordId` 与 `CreatedAt` 为首次命中指纹对应记录的值。
- [ ] **REQ-CHECK-04**：若第 `i` 个 hash 不存在，则 `Exists=false`，`UploadRecordId=Guid.Empty`，`CreatedAt=DateTimeOffset.MinValue`。

### 2.6 数据库约束

- [ ] **REQ-DB-01**：`image_fingerprint` 表存在主键 `id`（Guid）。
- [ ] **REQ-DB-02**：`image_fingerprint` 表存在 `(hash, student_id)` 联合索引 `IX_image_fingerprint_hash_student_id`。
- [ ] **REQ-DB-03**：`image_fingerprint.upload_record_id` 存在非唯一索引 `IX_image_fingerprint_upload_record_id`。
- [ ] **REQ-DB-04**：`image_fingerprint.upload_record_id` 有外键指向 `image_upload_record.id`，删除策略为 `SetNull`，且 `upload_record_id` 允许为 NULL。
- [ ] **REQ-DB-05**：`image_fingerprint.hash` 字段长度为 64，`student_id` 字段长度为 36。

### 2.7 懒验证与对账

去重热路径命中指纹时，不能盲目信任 `oss_path` 仍有效（上传记录删除后指纹保留，但图片可能已迁移到 `mistakes/` 或已从 OSS 删除）。命中后必须做懒验证。

- [ ] **REQ-LAZY-01**：去重查询命中指纹时，对每条命中指纹调 `IOssService.ObjectExistsAsync(oss_path)` 验证 OSS 存在性。
- [ ] **REQ-LAZY-02**：若 `oss_path` 在 OSS 不存在，遍历 `OssPathPrefixConstants.All`（来自 `ruoyu.common`，值为 `["uploads/", "mistakes/", "homework/"]`），用相同后缀替换前缀后 HEAD 检查。前缀是系统内部约定，硬编码不可配置，详见 [common constants.md](https://gitee.com/philfanzhou/Ruoyu.Study/blob/ee58b013057858e9e17b4073be5131fdecebc046/src/ruoyu.common/docs/constants.md#osspathprefixconstants--oss-路径前缀)。
- [ ] **REQ-LAZY-03**：任一前缀路径在 OSS 存在 → 更新指纹 `oss_path` 为新路径，视为真重复。
- [ ] **REQ-LAZY-04**：所有前缀路径都不在 OSS → 删除该指纹，不算命中。
- [ ] **REQ-LAZY-05**：前缀替换规则为：取 `oss_path` 去掉当前前缀后的后缀部分，拼接新前缀。如 `uploads/student-1/img.jpg` → `mistakes/student-1/img.jpg`。
- [ ] **REQ-RECON-01**：`FingerprintCleanupWorker` 定时扫描 `upload_record_id IS NULL` 的孤儿指纹。
- [ ] **REQ-RECON-02**：对每条孤儿指纹执行与 REQ-LAZY-01~04 相同的验证逻辑。
- [ ] **REQ-RECON-03**：验证后 OSS 仍不存在的指纹被删除。

---

## 3. 详细验收标准（可自动验证）

### 3.1 Hash 计算

**场景 A：已知字节 → 已知 hash**
- 给定 `byte[] { 0x01, 0x02, 0x03 }`
- 当调用 `ComputeSha256Hash`
- 则返回值等于 `BitConverter.ToString(SHA256.HashData(new byte[]{0x01,0x02,0x03})).Replace("-","").ToLowerInvariant()`

**场景 B：空字节数组**
- 给定 `new byte[0]`
- 当调用 `ComputeSha256Hash`
- 则返回 `"e3b0c44298fc1c149afbf4c8996fb92427ae41e4649b934ca495991b7852b855"`

**场景 C：两次调用幂等**
- 给定随机 1024 字节 `buf`
- 当连续两次调用
- 则两次返回值 `==` 相等，且长度为 64

### 3.2 仓储 GetByHashesAndStudentIdAsync

**场景 D：跨学生隔离**
- 预置学生 A 的指纹 hash="aaa"
- 当查询学生 B + hashes=["aaa"]
- 则返回 Count == 0

**场景 E：多 hash 批量命中**
- 预置学生 A 的指纹 hashes=["h1","h2","h3"]
- 当查询学生 A + hashes=["h2","h999"]
- 则返回记录中仅存在 hash="h2" 的一条

### 3.3 上传路径去重

**场景 F：同批重复**
- 给定学生 S，图片 `[imgA, imgA]`（完全相同字节）
- 当调用 `UploadImagesFromStagingAsync`
- 则 `result.Success == false`；`result.Duplicates.Any(d => d.ImageIndex == 1)` 为 `true`；数据库中不写入任何新记录。

**场景 G：跨批重复**
- 步骤 1：学生 S 首次上传 `[imgA]`，成功，得到 `record1.Id`
- 步骤 2：学生 S 再次上传 `[imgA]`
- 断言：`result.Success == false`；`result.Duplicates[0].UploadRecordId == record1.Id`

**场景 H：不同学生互不干扰**
- 学生 A 上传 `[imgX]` 成功
- 学生 B 上传 `[imgX]`（完全相同字节）应成功
- 断言：学生 B 的指纹记录存在，且 `image_fingerprint` 中同时存在两条 hash 相同、student_id 不同的记录

### 3.4 级联删除

**场景 I：删除整个记录**
- 上传成功后获取 `record.Id`，调用 `DeleteUploadRecordAsync(record.Id, studentId)`
- 断言：`image_fingerprint` 中 `upload_record_id = record.Id` 的记录数为 0（外键 SET NULL 将 `upload_record_id` 置为 NULL，指纹记录本身保留，`upload_record_id IS NULL`）；后续由懒验证或对账任务根据 OSS 存在性决定是否清理该指纹。

**场景 J：按索引删除单张图片**
- 上传 `[imgA, imgB, imgC]` 后调用 `RemoveImageFromRecordAsync(recordId, studentId, 1)`
- 断言：`imgB` 的 hash 不再出现在该学生的指纹中；`imgA`、`imgC` 的 hash 仍可被 `CheckImagesExistAsync` 命中

### 3.5 旋转图片

**场景 K：旋转 90° 后指纹更新**
- 上传 `[imgA]` 后调用 `RotateUploadImageAsync(recordId, studentId, 0, 90)`
- 断言：旧 OSS 路径对应的指纹不再存在；新路径下存在一条新指纹记录，其 hash ≠ 原 hash

### 3.6 存在性预检

**场景 L：混合存在/不存在**
- 学生 S 已上传 `imgA(hash="hA")`
- 当调用 `CheckImagesExistAsync("S", new List<string>{ "hA", "hUnknown", "hA" })`
- 则返回 `[ {index=0, exists=true}, {index=1, exists=false}, {index=2, exists=true} ]`

---

## 4. 非功能需求

### 4.1 性能

| 指标 | 目标 | 备注 |
|------|------|------|
| SHA256 计算 | ≤ 50 ms / 张（10 MB 以内 JPEG） | 使用内置 `System.Security.Cryptography.SHA256` |
| GetByHashesAndStudentIdAsync | ≤ 50 ms / 批（10 张以内） | 依赖 `IX_image_fingerprint_hash_student_id` |
| AddRangeAsync 写入 | ≤ 50 ms / 批（10 张以内） | EF Core 批量写入 |
| 单次上传路径整体延迟 | 不显著拖慢主路径 | 指纹计算与存储仅占上传时间的小部分 |
| 内存峰值 | 一次上传中的指纹对象不超过 O(n) 额外内存 | 避免对图片字节做多次拷贝 |

### 4.2 安全

- **哈希算法固定使用 SHA256**，不使用 MD5 或任何自定义哈希；不接受外部算法参数。
- **不将图片字节写入日志**；日志中只出现 hash（64 位十六进制）、`studentId`、`ossPath`、`uploadRecordId` 等非敏感字段。
- **studentId 作为过滤条件必传**，防止越权查询其他学生的指纹信息。
- **`null`/空集合输入由调用方防御**；仓储层传入 `null` 时按 EF Core 默认行为抛 `ArgumentNullException`。

### 4.3 可靠性 / 一致性

- 删除/更新路径必须在**同一个 `IUnitOfWork.SaveChangesAsync` 事务边界**内完成"记录更新 + 指纹删除/新增"，避免中间状态不一致。
- OSS 文件删除与数据库删除采用"先落库、再删对象"策略；OSS 删除失败由 `SafeDeleteOssFile(s)Async` 记录 Warning，不回滚已成功的数据库变更。
- `ComputeSha256Hash` 是纯函数、无依赖、无状态，不会因进程重启或机器差异改变输出。

### 4.4 可测试性

- `IImageFingerprintRepository` 以接口形式注入，可被 Moq 完全替代。
- `IUnitOfWork`、`IOssService`、`IImageUploadRecordRepository` 全部接口注入，领域服务无直接依赖 `StudentDbContext`。
- `DateTimeOffset.UtcNow` 的使用限于"记录创建时间"，测试中可通过对比"时间在调用前后范围内"进行宽松断言，不引入额外 `TimeProvider` 抽象（当前代码约定，如后续需要可单独评审）。

### 4.5 可观测性

- 关键异常（如 `RotateUploadImageAsync` 中 OSS 下载/上传/删除失败）必须记录 `Error` 或 `Warning` 级日志，附带 `RecordId`、`ImageIndex` 上下文。
- OSS 删除失败使用 `Warning` 级别，避免误告警。

---

## 5. 测试策略

### 5.1 覆盖率目标

- 对 `ImageFingerprintRepository` 的 6 个公开方法 **100% 覆盖**。
- 对 `ImageUploadDomainService` 中与指纹相关的公开入口（`UploadImagesFromStagingAsync`、`AppendImagesToRecordAsync`、`CheckImagesExistAsync`、`RemoveImagesFromRecordAsync`、`RemoveImageFromRecordAsync`、`RotateUploadImageAsync`、`DeleteUploadRecordAsync`）的指纹相关分支达到 **80% 分支覆盖**。
- 对 `ComputeSha256Hash`（private static）通过公开调用路径间接覆盖所有逻辑分支。

### 5.2 必须测试的错误路径

1. `null` 字节数组 → `SHA256.HashData` 抛 `ArgumentNullException`。
2. 上传列表内自重复（`seenHashes` 命中）。
3. 跨批次 hash 冲突（`existingFingerprints.Count > 0`）。
4. OSS 异常抛出时，已上传文件被 `SafeDeleteOssFilesAsync` 回滚。
5. `RemoveImageFromRecordAsync` 传入越界 `imageIndex` → 返回失败、不修改数据库。
6. `RotateUploadImageAsync` 传入非法旋转角度（非 0/90/180/270）→ 返回 false。
7. `CheckImagesExistAsync` 传入不匹配 studentId → 全部返回 `Exists=false`。

### 5.3 测试环境要求

- **单元测试**：使用 `xUnit` + `Moq`，通过 `Mock<IImageFingerprintRepository>` 提供内存数据；无需真实数据库。
- **集成测试**：使用 `Microsoft.EntityFrameworkCore.InMemory` 或测试容器（Testcontainers for PostgreSQL）提供真实 `StudentDbContext`；验证索引与外键约束。
- **环境隔离**：测试中 `studentId` 使用带随机前缀的唯一字符串，避免并行测试互相污染。

### 5.4 禁止事项

- 禁止在单元测试中直接引用 `StudentDbContext`（应通过 Moq 替代 `IImageFingerprintRepository`）。
- 禁止使用真实 OSS 账号做单元测试；OSS 调用由 `Mock<IOssService>` 提供。
- 禁止测试依赖"特定执行时间"或"机器时区"，时间字段用 `Within(TimeSpan.FromSeconds(5))` 宽松断言。
- 禁止测试中直接访问 `private` 成员（除通过合法的公开路径间接覆盖）。
