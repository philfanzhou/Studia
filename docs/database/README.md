# 数据库文档

本目录是 `ruoyu.student` 数据库的统一事实源。

所有表结构、索引、约束和实体关系以本目录文档为准。模块文档不再重复维护完整表结构，只保留数据库依赖说明和引用链接。

## 表清单

| 表名 | 说明 | 详细文档 |
|------|------|----------|
| student_exam | Learner-owned exam, optional score, analysis binding and latest observed result | [Exam archive schema](../../src/Database/ExamArchiveSchema.cs) |
| student_exam_page | Ordered references to shared originals, owned by the exam | [Exam archive lifecycle](../modules/ExamArchive.md) |
| student_profile | 学生档案 | [tables/student_profile.md](./tables/student_profile.md) |
| student_user_mapping | 学生与 Identity 账户映射 | [tables/student_user_mapping.md](./tables/student_user_mapping.md) |
| student_open_subjects | 学生开放学科 | [tables/student_open_subjects.md](./tables/student_open_subjects.md) |
| image_upload_record | 图片上传记录 | [tables/image_upload_record.md](./tables/image_upload_record.md) |
| image_fingerprint | 图片指纹 | [tables/image_fingerprint.md](./tables/image_fingerprint.md) |
| vocab_memory_card | 词汇学习记忆卡 | [tables/vocab_memory_card.md](./tables/vocab_memory_card.md) |
| vocab_review_log | 记忆卡评分日志（只追加） | [tables/vocab_review_log.md](./tables/vocab_review_log.md) |
| vocab_plan | 词汇学习计划 | [tables/vocab_plan.md](./tables/vocab_plan.md) |
| vocab_plan_change | 计划变更记录（只追加） | [tables/vocab_plan_change.md](./tables/vocab_plan_change.md) |
| vocab_plan_legacy_history | Consolidated calendar and first-learning origin facts | [tables/vocab_plan_legacy_history.md](./tables/vocab_plan_legacy_history.md) |
| vocab_plan_day | 计划日（打卡口径快照与进度） | [tables/vocab_plan_day.md](./tables/vocab_plan_day.md) |
| vocab_issued_question | 已发题目（含正确选项 ID，只存服务端） | [tables/vocab_issued_question.md](./tables/vocab_issued_question.md) |
| vocab_attempt | 作答记录（与题目一对一，只追加） | [tables/vocab_attempt.md](./tables/vocab_attempt.md) |
| vocab_notebook_family_source | Multiple family relationships per notebook meaning | [Notebook source table](./tables/vocab_notebook_item.md#multiple-family-sources) |
| vocab_notebook_item | 学生生词本条目（ADR-0027） | [tables/vocab_notebook_item.md](./tables/vocab_notebook_item.md) |
| textbook_listening_pass / listening_calendar_epoch | Native content-time passes, source-marked legacy elapsed-time compatibility sessions and durable activation; SQL-managed | [ListeningCalendar](../modules/ListeningCalendar.md#storage-and-migration) |
| textbook_listening_session | 听课记录（实际收听时长，视图 textbook_listening_effective_session 判断有效性） | [tables/textbook_listening_session.md](./tables/textbook_listening_session.md) |
| login_quote | 学生登录页激励语轮换池（展示内容，非学习数据） | [Login Quotes](../modules/LoginQuotes.md#storage) |

## 实体关系

- 一个学生档案可以有多个用户关联（多对多，通过 student_user_mapping）
- 一个学生档案可以有多个开放学科（一对多，级联删除）
- 一个学生档案可以有多条图片上传记录（一对多，无外键）
- 一条上传记录对应多个图片指纹（一对多，删除来源时 SET NULL 保留指纹）
- upload_source_snapshot 永久保留原来源历史；未消费时冻结current，消费后由source_handoff_receipt永久归档保护，无current FK或物理释放
- 一条上传记录可对应 0..N 条 mistake_item（通过 mistake_item.source_upload_id，无外键）
- 一个学生档案可以有多张词汇记忆卡 vocab_memory_card（一对多，级联删除）；每张卡对应 0..N 条评分日志 vocab_review_log（一对多，级联删除）
- 一个学生档案可以有多个词汇学习计划 vocab_plan（一对多，级联删除；同一时间至多一个 Active，由部分唯一索引约束）；每个计划对应 0..N 条变更记录 vocab_plan_change（一对多，级联删除）
- 一个学生档案可以有 0..N 条听课记录 textbook_listening_session（一对多，级联删除）；Doctheca 的书、节点与录音只以 ID 和名称快照引用，无外键
- 一个学生档案可以有 0..N 道已发词汇题目 vocab_issued_question（一对多，级联删除）；每道题对应 0..1 条作答记录 vocab_attempt（一对一，主键兜底，随题目级联删除）
- 每个词汇学习计划对应 0..N 个计划日 vocab_plan_day（一对多，复合主键 (plan_id, local_date)，随计划级联删除）；已发题目外键引用学生，并可空引用计划（非NULL随计划级联删除）；NULL仅允许自由Review题

详细关系图见 [relations.md](./relations.md)

## 迁移历史

见 [migrations.md](./migrations.md)

## 已移除的表

| 表名 | 移除时间 | 原因 |
|------|----------|------|
| check_in | 2026-06-08 | 打卡功能已从当前范围移除 |
| check_in_item | 2026-06-08 | 打卡功能已从当前范围移除 |

## 数据库事实源规则

- 本目录是唯一事实源，模块文档不重复维护完整表结构
- 模块文档只保留"本功能依赖哪些表/字段/索引"的说明
- 若本目录与模块文档冲突，以本目录为准

StorageReferences v1 已按 [ADR-0030](https://gitee.com/philfanzhou/Ruoyu.Study/blob/ee58b013057858e9e17b4073be5131fdecebc046/docs/adr/0030-portal-hosted-administration.md) 第 4 步删除：迁移 `20261107010000_DropStorageReferenceSnapshots` 删除 `storage_reference_snapshot` 表与 `guard_storage_reference_snapshot` 函数（快照会过期、不是业务数据，非空也直接删除；Down 重建空表），启动时也会删除早期版本遗留的该表。
