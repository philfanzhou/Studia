# student_open_subjects — 学生开放学科表

## 基本信息

- 表名：`student_open_subjects`
- 所属数据库：`ruoyu_study_student`
- 实体类：`StudentOpenSubjectEntity`

## 字段定义

| 字段 | 类型 | 约束 | 说明 |
|------|------|------|------|
| id | UUID | 主键 | 唯一标识符，自动生成 |
| student_id | UUID | NOT NULL, 外键 | 学生 ID |
| subject | INT | NOT NULL | 学科枚举值（1-9） |
| open_start_date | DATE | NOT NULL | 开放开始日期 |
| open_end_date | DATE | | 开放结束日期，NULL 表示永久有效 |
| created_at | TIMESTAMPTZ | NOT NULL | 创建时间 |
| updated_at | TIMESTAMPTZ | NOT NULL | 最后更新时间 |

## 索引

| 索引名 | 字段 | 类型 | 说明 |
|--------|------|------|------|
| uq_student_open_subjects_student_subject | (student_id, subject) | UNIQUE | 每个学生每学科只有一条记录 |
| idx_student_open_subjects_student_dates | (student_id, open_start_date, open_end_date) | B-tree | 按学生和日期范围查询 |

## 约束

- 主键：`id`
- 唯一约束：`(student_id, subject)`
- 外键：`student_id` → `student_profile(id)` ON DELETE CASCADE

## 业务规则

- 每个学生每学科只有一条记录（数据库唯一约束保证）
- **有效期合法性**：`open_end_date` 应 >= `open_start_date`，且查询时按当前日期过滤有效学科（业务层保证，非数据库约束）
- `open_end_date` 为 NULL 表示永久有效
