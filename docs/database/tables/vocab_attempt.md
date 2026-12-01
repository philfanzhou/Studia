# vocab_attempt — 作答记录表

## 基本信息

- 表名：`vocab_attempt`
- 所属数据库：`ruoyu_study_student`
- 实体类：`VocabAttemptEntity`
- 模块：[DailyLearning](../../modules/VocabularyLearning/DailyLearning.md)
- 状态规则权威：[ADR-0019 统一语义模型](https://gitee.com/philfanzhou/Ruoyu.Study/blob/ee58b013057858e9e17b4073be5131fdecebc046/docs/adr/0019-vocabulary-learning-context.md)（Attempt）

## 字段定义

| 字段 | 类型 | 约束 | 说明 |
|------|------|------|------|
| issued_question_id | UUID | NOT NULL, PK, 外键 | 题目 ID → `vocab_issued_question(id)` ON DELETE CASCADE |
| result | SMALLINT | NOT NULL | 结果：1=Correct、2=Wrong、3=Unknown（不认识，等同答错） |
| selected_option_id | UUID | NULL | 学生所选选项；不认识时为 NULL |
| filled_letters | TEXT | NULL | 填字母作答的JSON字符串数组，保留提交原文与大小写；选择题为NULL |
| elapsed_ms | INT | NOT NULL | 评分采用的实际用时（客户端上报与服务端 issuedAt→answeredAt 取较大值） |
| rating | SMALLINT | NOT NULL | FSRS 评分（ReviewRating）：1=Again、2=Hard、3=Good（Easy 不使用） |
| answered_at | TIMESTAMPTZ | NOT NULL | 判分时间（UTC） |
| local_date | DATE | NOT NULL | 作答时学生本地日期（有计划题归属PlanDay；自由题仅为真实作答事实） |

## 索引

| 索引名 | 字段 | 类型 | 说明 |
|--------|------|------|------|
| PK_vocab_attempt | (issued_question_id) | 主键 | 与 issued_question 一对一的唯一约束兜底 |

## 约束

- 外键：`issued_question_id` → `vocab_issued_question(id)` ON DELETE CASCADE（随题目/学生级联删除）

## 业务规则

- 保证（ADR-0019）：每道题至多评分一次——主键即唯一约束，并发第二次作答提交整体失败后
  重读首次结果返回，卡只更新一次；同题顺序重复提交直接返回首次结果
- 表只追加（仓储不提供更新或删除）；评分映射：错/不认识 → Again，对且用时超过
  选择题 `VocabularyLearning:SlowAnswerMs` 或填字母专用 `VocabularyLearning:FillLettersSlowAnswerMs`（默认15000毫秒）→ Hard，否则 Good
- The attempt, question's answered time, FSRS card, review log and any applicable plan progress commit in one transaction.

## 迁移

- 创建：`20261011020000_AddVocabularyLearningDaily`（见 [migrations.md](../migrations.md)）

- 填字母存储列：`20261016000000_AddVocabularyFillLetters`，见[迁移与回退](../migrations.md#填字母存储迁移与回退)。现有服务校验每个空格位恰好一个 Unicode 字母，按文化无关大小写比较判分；方向3真实作答计入三题型统计。
