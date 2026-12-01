# image_upload_record — 图片上传记录表

## 基本信息

- 表名：`image_upload_record`
- 所属数据库：`ruoyu_study_student`
- 实体类：`ImageUploadRecordEntity`

## 字段定义

| 字段 | 类型 | 约束 | 说明 |
|------|------|------|------|
| id | UUID | 主键 | 唯一标识符，自动生成 |
| student_id | VARCHAR(36) | NOT NULL | 学生引用（逻辑引用，无外键） |
| status | INT | NOT NULL | 状态：1=Pending, 2=Processing, 5=Returned |
| image_paths | TEXT | NOT NULL, DEFAULT '[]' | 图片条目，JSON 数组，每项包含 `path`（OSS 路径）和 `type`（"mistake" 或 "homework"） |
| image_rotations | TEXT | DEFAULT '[]' | 图片旋转角度，JSON 数组 |
| comments | TEXT | | 用户备注（学生上传时填写，或系统记录） |
| return_reason | TEXT | NULL | 教师退回原因。仅当记录状态为 Returned 且由教师审核退回流程创建/标记时填写；其他场景为 NULL。学生端在 Returned 状态下展示此字段而非 `comments`，避免与错题根因混淆 |
| content_revision | UUID | NOT NULL, DEFAULT gen_random_uuid() | 数据库原子派生的当前来源内容身份；详见[修订契约](../../modules/ImageUpload/UploadRecordRevision.md) |
| version | INT | NOT NULL, DEFAULT 0 | 乐观锁版本号（IsConcurrencyToken） |
| created_at | TIMESTAMPTZ | NOT NULL | 记录创建时间 |
| updated_at | TIMESTAMPTZ | | 最后更新时间 |

## 索引

| 索引名 | 字段 | 类型 | 说明 |
|--------|------|------|------|
| idx_image_upload_record_student_id | student_id | B-tree | 按学生查询上传记录 |
| idx_image_upload_record_student_id_status | (student_id, status) | B-tree | 按学生和状态筛选 |
| idx_image_upload_record_status_created_at | (status, created_at) | B-tree | 按状态和时间查询（清理/监控） |

## 约束

- 主键：`id`
- 并发控制：`version` 使用 IsConcurrencyToken

## 重要设计说明

- 本表是**图片容器**，每张图片携带分类标记（mistake/homework），不携带 subject / grade 字段
- 一次上传建议不超过 9 张图片（服务端不做硬性数量限制）
- `image_paths` JSON 格式：`[{"path":"uploads/.../img.jpg","type":"mistake"}, {"path":"uploads/.../img2.jpg","type":"homework"}]`
- `image_paths` 是否为空是判断"上传记录是否处理完毕"的业务层信号（非数据库约束，当所有图片被下游服务处理并移除后自动删除记录）
- 一条上传记录可对应 0..N 条 mistake_item（通过 mistake_item.source_upload_id）
- **状态定义**：Pending(1)=已上传等待分类, Processing(2)=分类过渡及轮询来源，不能推断最终分类完成, Returned(5)=被退回学生可修改/删除
- **Processing 状态**：历史上由 Mistake 服务轮询；Emenda #23 起不再有外部轮询，Student 的扫描与处理后移除接口已删除
- **自动删除**：过期记录由指纹清理任务按状态与保留期删除；对象只在没有任何当前记录引用同一精确键时删除

## 被引用关系

- `image_fingerprint.upload_record_id` → 本表 `id`（ON DELETE SET NULL，指纹保留供懒验证/对账任务清理）

`trg_upload_content_revision` 在每次 INSERT/UPDATE 维护内容身份；元数据更新与等价旧/新 JSON 表达保持原 UUID，写方自报 UUID 被忽略。字段不是授权、冻结或删除回执。 来源快照冻结守卫 `trg_acquired_upload_source`/`trg_active_source_truncate` 与扫描入态触发器 `trg_processing_entered_at` 已由 `RetireMistakeSourceIntegration` 删除。
