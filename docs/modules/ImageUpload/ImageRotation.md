# 上传图片旋转

`RotateUploadImageAsync(id, studentId, imageIndex, rotation)` 对已授权学生的上传记录中一张图片旋转，返回现有 `bool`。HTTP 路由、DTO、JSON、图片类型及排序保持兼容；调用方成功后重新读取记录和预签名 URL。

## 输入与处理

先按 `id + studentId` 查询并检查索引，再将角度 `% 360` 规范化为非负值，仅接受 0/90/180/270。合法 0 度直接成功，无 OSS/数据库写入；非零旋转对 Processing 记录在任何 OSS 操作前拒绝。其他状态沿用既有编辑规则。

固定独立 `oldPath` → 下载并通过[共享图片解码入口](https://gitee.com/philfanzhou/Ruoyu.Study/blob/ee58b013057858e9e17b4073be5131fdecebc046/src/ruoyu.common/docs/shared-services.md#guardedimagedecoder)核对 BigTIFF 主目录边界后用 Common GuardedImageDecoder 解码 → 旋转 → JPEG 编码 → 用[新对象键规则](./UploadRecordRevision.md#新对象键与发布边界)上传。更新当前图片的 Path 和 UpdatedAt，保留 Type、顺序、图片数、状态、ImageRotations；只删除 `upload_record_id = id AND oss_path = oldPath` 的指纹，再写当前索引的新 SHA-256 指纹。记录更新与指纹替换由一次 SaveChanges 原子提交，Version 保持现有乐观并发控制。

不得用可变 ImagePathEntry 的别名代替独立 oldPath，也不得按路径全局删除其他记录/学生的指纹。旧 `upload_{index}.jpg` 路径继续可读，无重命名或 schema 迁移。

## 失败与旧图保全

畸形 BigTIFF 在解码和新对象上传前拒绝，沿既有错误分支返回 false；不写新指纹、路径或内容版本，原图与原记录保持。合法 JPEG、PNG、普通 TIFF 及大小端单帧/多帧 BigTIFF 仍走原旋转与 JPEG 编码。

原图始终保留。成功提交仅证明当前记录发布了新路径，不能证明其他记录或在途引用已结束，因此旋转不调用旧图 Delete，也不触发任何对象清理。结构化 Warning 包含 RecordId、ImageIndex、原因 `OldObjectMayHaveInflightReferences` 与路径派生的短 ObjectId；不记录图片字节、完整内容 hash 或签名 URL。

下载、图像处理、上传、仓储或 Save 异常沿用记录 Error 并返回 false。未尝试 Save 的独占候选可以尽力清理；Save 一旦尝试，提交响应丢失也可能代表已经提交，因此所有候选保留并记录 `CommitOutcomeNotConfirmed`。失败时丢弃 EF tracked 状态，避免同 scope 后续 Save 误发布失败操作；调用方必须从 fresh scope/权威记录确认结果，不能把 false 推定为 rollback。

Version 冲突时数据库事务不会部分提交指纹或路径；旧对象及获胜者的新对象均保留。与进入 Processing 竞争时晚提交被 Version 拒绝。进程中断没有补偿删除，旧图与候选保持可恢复。

本能力不提供冻结租约、不可变来源 snapshot/content revision、全局引用 GC、历史错误数据修复、自动旧图回收或跨服务 exactly-once。GUID 对象键不是内容身份；Version 是数据库并发 token。

## 验证与回滚

`src/Tests/ImageObjectWritesPostgresTests.cs` 使用有效非对称 JPEG 与按实际文件名/目录保存字节的 OSS 替身，验证角度/0 度/非法索引/归属/Processing、共享旧路径的精确指纹边界、各阶段故障、未知 commit、双 context 旋转与 Processing 竞争；从 fresh PostgreSQL scope 核对指纹与可读字节，不以 InMemory 证明事务。

```bash
cd src/services/ruoyu.student/src
dotnet build Ruoyu.Study.Student.sln --configuration Release
# 显式配置 STUDENT_SCAN_TEST_CONNECTION 为专属 PostgreSQL 15 admin 连接；测试新建随机库并删除。
timeout --kill-after=5s 300s dotnet test Tests/Ruoyu.Study.Student.Domain.Tests.csproj --configuration Release --filter FullyQualifiedName~ImageObjectWritesPostgresTests
```

回滚旧二进制会重新引入对象覆盖风险；在关闭图片编辑或受控维护窗口内回滚，保留旧/新对象和原数据库路径，不批量改回旧文件名。读侧旧路径兼容不等于旧写侧具备本保证。
