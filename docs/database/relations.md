# 实体关系

## 关系图

```text
student_profile
├── 1:N → student_user_mapping (student_id, CASCADE DELETE)
├── 1:N → student_open_subjects (student_id, CASCADE DELETE)
├── 1:N → vocab_memory_card (student_id, CASCADE DELETE)
│         └── 1:N → vocab_review_log (student_id+word_key+meaning_key, CASCADE DELETE)
├── 1:N → vocab_plan (student_id, CASCADE DELETE; 每学生至多一个 Active，部分唯一索引)
│         ├─ 1:N → vocab_plan_change (plan_id, CASCADE DELETE)
│         ├─ 1:N → vocab_plan_day (plan_id, CASCADE DELETE; 复合主键 plan_id+local_date)
│         └─ 1:N → vocab_issued_question (plan_id, CASCADE DELETE)
├── 1:N → vocab_issued_question (student_id, CASCADE DELETE)
│         └── 1:1 → vocab_attempt (issued_question_id, CASCADE DELETE)
└── 1:N → image_upload_record (student_id, 逻辑引用无外键)
              └── 1:N → image_fingerprint (upload_record_id, SET NULL)

image_upload_record ──(逻辑引用)──→ mistake_item (source_upload_id, 无外键)
```

## 关系明细

| 主表 | 从表 | 外键字段 | 删除策略 | 说明 |
|------|------|----------|----------|------|
| student_profile | student_user_mapping | student_id | CASCADE | 删除学生时级联删除映射 |
| student_profile | student_open_subjects | student_id | CASCADE | 删除学生时级联删除开放学科 |
| student_profile | vocab_memory_card | student_id | CASCADE | 删除学生时级联删除全部记忆卡 |
| vocab_memory_card | vocab_review_log | student_id, word_key, meaning_key | CASCADE | 评分日志随卡级联删除 |
| student_profile | vocab_plan | student_id | CASCADE | 删除学生时级联删除全部计划（每学生至多一个 Active，部分唯一索引 IX_vocab_plan_student_id_active） |
| vocab_plan | vocab_plan_change | plan_id | CASCADE | 变更记录随计划级联删除（表本身只追加） |
| vocab_plan | vocab_plan_day | plan_id | CASCADE | 计划日随计划级联删除（复合主键 plan_id+local_date，学生删除经计划链式级联） |
| vocab_plan | vocab_issued_question | plan_id | CASCADE | 已发题目随计划级联删除（另有 student_id 直挂外键） |
| student_profile | vocab_issued_question | student_id | CASCADE | 删除学生时级联删除全部已发题目 |
| vocab_issued_question | vocab_attempt | issued_question_id | CASCADE | 作答记录与题目一对一（主键兜底每题至多判分一次），随题目级联删除 |
| student_profile | image_upload_record | student_id | 无外键 | 逻辑引用，需业务层处理 |
| image_upload_record | image_fingerprint | upload_record_id | SET NULL | 保留指纹供懒验证/对账 |
| image_upload_record | mistake_item | source_upload_id | 无外键 | 跨服务引用，由 mistake 侧维护 |

## 跨服务引用

- `student_user_mapping.user_id` 引用 `SignaCore` 的账户 ID，无外键约束
- `image_upload_record` 通过 `mistake_item.source_upload_id` 被 mistake 服务引用，无外键约束
