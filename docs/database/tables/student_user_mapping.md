# student_user_mapping — 学生用户映射表

## 基本信息

- 表名：`student_user_mapping`
- 所属数据库：`ruoyu_study_student`
- 实体类：`StudentUserMappingEntity`

## 字段定义

| 字段 | 类型 | 约束 | 说明 |
|------|------|------|------|
| student_id | UUID | 主键(复合), 外键 | 学生 ID |
| user_id | VARCHAR(36) | 主键(复合), NOT NULL | Identity 账户 ID |
| is_default | BOOLEAN | NOT NULL, DEFAULT false | 是否为该用户的默认学生 |

## 索引

| 索引名 | 字段 | 类型 | 说明 |
|--------|------|------|------|
| pk_student_user_mapping | (student_id, user_id) | 主键 | 复合主键 |
| idx_student_user_mapping_user_id | user_id | B-tree | 按用户 ID 查询关联学生 |

## 约束

- 复合主键：`(student_id, user_id)`
- 外键：`student_id` → `student_profile(id)` ON DELETE CASCADE

## 业务规则

- 一个学生可以关联多个用户
- 一个用户可以关联多个学生（多对多）
- 学生必须至少关联一个用户（业务层保证）
- 每个用户可设置一个默认学生（is_default = true）
- **默认学生唯一性**：同一用户下只应有一条 `is_default = true` 的记录，由业务层保证（`SetDefaultAsync` 先清除旧默认再设置新默认），数据库无唯一约束
