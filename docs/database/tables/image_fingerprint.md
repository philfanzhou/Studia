# image_fingerprint — 图片指纹表

## 基本信息

- 表名：`image_fingerprint`
- 所属数据库：`ruoyu_study_student`
- 实体类：`ImageFingerprintEntity`

## 字段定义

| 字段 | 类型 | 约束 | 说明 |
|------|------|------|------|
| id | UUID | 主键 | 唯一标识符，自动生成 |
| hash | VARCHAR(64) | NOT NULL | 图片 SHA256 哈希 |
| student_id | VARCHAR(36) | NOT NULL | 学生引用（逻辑引用，无外键） |
| upload_record_id | UUID | NULL, 外键 | 上传记录 ID；上传记录删除时由外键 SET NULL 置空，指纹保留 |
| image_index | INT | | 图片在上传记录中的原始索引 |
| oss_path | TEXT | NOT NULL | OSS 路径 |
| created_at | TIMESTAMPTZ | NOT NULL | 创建时间 |

## 索引

| 索引名 | 字段 | 类型 | 说明 |
|--------|------|------|------|
| idx_image_fingerprint_hash_student_id | (hash, student_id) | B-tree | 按哈希和学生查重 |
| idx_image_fingerprint_upload_record_id | upload_record_id | B-tree | 按上传记录查询指纹 / 孤儿指纹扫描（IS NULL） |

## 约束

- 主键：`id`
- 外键：`upload_record_id` → `image_upload_record(id)` ON DELETE SET NULL（上传记录删除时指纹保留，`upload_record_id` 置 NULL）

## 业务规则

- `hash` 只存放按对象字节计算的 SHA-256 hex（64 字符）。创建退回记录时任一图片对象下载或哈希计算失败，整个创建零写入失败，不写入合成值。历史遗留的 Guid 形态行（长度 36 且可 `Guid.TryParse`）由 `FingerprintCleanupWorker` 同周期任务内的合成哈希对账清扫处置（IKJFIW）：对象可读且同 `(真实哈希, student_id)` 无既有行 → 原地更新为真实哈希；已有既有行 → 删除 Guid 行；对象不可读/已消失 → 按僵尸删除；全量收敛后再次运行无操作（幂等）
- 同一学生的同一哈希只应存在一条指纹记录（**业务层保证**，非数据库约束；索引 `(hash, student_id)` 不含唯一约束）
- 上传记录删除时**不删除**指纹，由外键 SET NULL 将 `upload_record_id` 置空，指纹保留；后续由去重热路径的懒验证或 `FingerprintCleanupWorker` 对账任务根据 OSS 存在性决定是否清理
- `upload_record_id IS NULL` 的指纹称为"孤儿指纹"，表示其上传记录已被删除但指纹仍保留
- OSS 路径用于僵尸文件检测（对比 ListOssObjects 和 GetRegisteredOssPaths）

## Historical fingerprints

Manual rotation is retired. Reading a legacy image must not replace a file or alter fingerprints. Keys remain case-sensitive and opaque. See [image orientation](../../modules/ImageUpload/ImageRotation.md).
