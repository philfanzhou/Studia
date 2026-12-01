# student_profile — 学生档案表

## 基本信息

- 表名：`student_profile`
- 所属数据库：`ruoyu_study_student`
- 实体类：`StudentProfileEntity`

## 字段定义

| 字段 | 类型 | 约束 | 说明 |
|------|------|------|------|
| id | UUID | 主键 | 唯一标识符，自动生成 |
| name | VARCHAR(100) | NOT NULL | 学生姓名 |
| grade | INT | | 年级（枚举值 1-12） |
| created_at | TIMESTAMPTZ | NOT NULL | 记录创建时间 |
| updated_at | TIMESTAMPTZ | NOT NULL | 最后更新时间（并发控制） |

## 索引

| 索引名 | 字段 | 类型 | 说明 |
|--------|------|------|------|
| idx_student_profile_name | name | B-tree | 按姓名查询 |

## 约束

- 主键：`id`
- 并发控制：`updated_at` 使用 ConcurrencyCheck

## 被引用关系

- `student_user_mapping.student_id` → 本表 `id`（CASCADE DELETE）
- `student_open_subjects.student_id` → 本表 `id`（CASCADE DELETE）
- `image_upload_record.student_id` → 本表 `id`（无外键约束，逻辑引用）
