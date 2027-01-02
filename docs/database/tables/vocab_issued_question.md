# vocab_issued_question — 已发题目表

> 本文记录迁出前 Student 的发题表。当前题目由 Lexarbor 管理，Studia 只转发学习请求。旧表的保留与退役见[交接指南](../../development/LearningHandoff.md#retire-the-inactive-student-tables)。

## 基本信息

- 表名：`vocab_issued_question`
- 所属数据库：`ruoyu_study_student`
- 实体类：`VocabIssuedQuestionEntity`
- 模块：[DailyLearning](../../modules/VocabularyLearning/DailyLearning.md)
- 状态规则权威：[ADR-0019 统一语义模型](https://gitee.com/philfanzhou/Ruoyu.Study/blob/ee58b013057858e9e17b4073be5131fdecebc046/docs/adr/0019-vocabulary-learning-context.md)（IssuedQuestion）

## 字段定义

| 字段 | 类型 | 约束 | 说明 |
|------|------|------|------|
| id | UUID | NOT NULL, PK | 题目 ID（应用生成） |
| student_id | UUID | NOT NULL, 外键 | 学生 ID → `student_profile(id)` ON DELETE CASCADE |
| plan_id | UUID | NULL, 外键 | 自由Review为NULL，其他题为签发计划 ID → `vocab_plan(id)` ON DELETE CASCADE |
| kind | SMALLINT | NOT NULL | 种类：1=New（新词）、2=Review（复习）、3=Extra（再学一组） |
| word_key | TEXT | NOT NULL | 卡键的单词部分（Lexarbor normalizedWord 原值） |
| meaning_key | TEXT | NOT NULL | 卡键的词义部分（Lexarbor meaningKey 原值） |
| word_id | TEXT | NOT NULL | 出题目标的 Lexarbor 词条 ID |
| meaning_id | TEXT | NOT NULL | 出题目标的 Lexarbor 词义 ID |
| book_id | TEXT | NOT NULL | 出题时的词书 ID |
| unit_id | TEXT | NULL | 出题时命中的单元（单元范围计划）；整书或复习题为 NULL |
| direction | SMALLINT | NOT NULL | 1=EnglishToChinese, 2=ChineseToEnglish, 3=FillLetters, 4=FormChoice, 5=RelationChoice, 6=FormFill, 7=PartOfSpeechChoice |
| anchor_word | TEXT | NULL | Required source spelling in directions 5–7. |
| part_of_speech | TEXT | NULL | Required standardized target part of speech in direction 7. |
| relation_type | TEXT | NULL | Required relationship code in directions 4 and 6. Direction 5 stores codes as option text. |
| family_source_word / family_source_relation_type / family_source_direction | TEXT | NULL | The optional Notebook source hint on New and Extra direction 1; all three fields are present together. |
| prompt | TEXT | NOT NULL | 题干文本（英译中为单词，中译英为释义） |
| options_snapshot | TEXT | NULL（选择题必填） | 选项快照 JSON：`[{optionId,text}]`，**不含对错标记与词库 wordId** |
| correct_option_id | UUID | NULL（选择题必填） | 正确选项的不透明 ID；**只存于本表，不进入任何出题响应** |
| letter_pattern | TEXT | NULL（填字母必填） | JSON 字符串/null 数组；显示字符原文，null 为空格位 |
| answer_word | TEXT | NULL（填字母必填） | 完整答案原文；仅服务端存储，不进入出题响应或日志 |
| issued_at | TIMESTAMPTZ | NOT NULL | 签发时间（UTC；批内按词义顺序微秒递增） |
| expires_at | TIMESTAMPTZ | NOT NULL | 过期时间（默认签发后 30 分钟，可配置） |
| answered_at | TIMESTAMPTZ | NULL | 判分时刻；NULL = 待答 |

## 索引

| 索引名 | 字段 | 类型 | 说明 |
|--------|------|------|------|
| PK_vocab_issued_question | (id) | 主键 | 题目唯一 |
| IX_vocab_issued_question_student_kind_issued_at | (student_id, kind, issued_at) | B-tree | 待答队列按签发顺序复用 |
| IX_vocab_issued_question_student_word_kind | (student_id, word_key, kind) | B-tree | 选词时查在途单词 / 复习定位复用 |

## 约束

- 外键：`student_id` → `student_profile(id)` ON DELETE CASCADE（学生删除直删）
- 外键：非NULL `plan_id` → `vocab_plan(id)` ON DELETE CASCADE；删除其他计划不删除NULL题
- CHECK `CK_vocab_issued_question_free_review`：`plan_id IS NOT NULL OR kind=2`，NULL只允许Review

- `CK_vocab_issued_question_answer_shape` requires an options snapshot and correct option ID for directions 1, 2, 4, 5 and 7. Directions 3 and 6 require a letter pattern and answer word. Directions 4–7 require Review and the clue fields listed above for their type.
- `CK_vocab_issued_question_family_hint` allows the optional source hint on New and Extra direction 1 and requires a recognized relationship and direction when it is present.

## 业务规则

- 保证（ADR-0019）：正确答案不出现在任何返回给 Portal 的出题响应中；Lexarbor 响应中的
  `isCorrect` 仅用于服务端落库 `correct_option_id`，映射后即丢弃
- 选项 ID 为服务端生成的不透明 UUID，与词库字段无对应关系
- 过期题目不可判分（410）；待答（未判分且未过期）题目被同模式 next 复用，跨日自然过期
- 待答队列按student+kind+是否关联计划（NULL/非NULL）隔离，NULL题作答不触及任何PlanDay
- 复习题的词库定位（word_id/meaning_id/book_id）复用该卡最近一次已发题目（卡键不存词库 ID）

发音查询只读 `id/student_id` 校验归属、`direction/answered_at` 判定权限、`word_id/meaning_id/book_id` 定位词库；不读取过期时间决定权限，不写入任何列或签名链接。

## 迁移

- 创建：`20261011020000_AddVocabularyLearningDaily`（见 [migrations.md](../migrations.md)）

- 可空计划关联与CHECK：`20261011040000_AddVocabularyFreeReviews`；受控Down拒绝任何NULL题，见 [迁移与回退](../migrations.md#自由复习迁移与回退)。

- 填字母存储：`20261016000000_AddVocabularyFillLetters`；NULL选项读为空列表，正确选项ID可空。Direction 3 is issued when Lexarbor chooses it for a review ([ADR-0028](https://gitee.com/philfanzhou/Ruoyu.Study/blob/ee58b013057858e9e17b4073be5131fdecebc046/docs/adr/0028-lexarbor-selects-learning-question-types.md)); the received pattern and answer word are stored unchanged. 支持已保存模式复用、判分和发音门禁；真实作答统计与 Portal 消费已支持三题型。易错展示使用已保存的完整单词/释义，损坏快照按键回退并标记 snapshotIncomplete。升级与受控Down见[迁移](../migrations.md#填字母存储迁移与回退)。

- Part-of-speech choice storage uses `20261114000000_AddVocabularyPartOfSpeechChoice`. Student startup repairs older stamped schemas with the same SQL. Down is guarded while any direction 7 snapshot exists.

- 旧迁移 `20261115010000_AddVocabularyLinkedReview` 增加可空的线索与提示字段，并扩展约束。兼容条件与回退限制见[旧版关联复习部署说明](https://gitee.com/philfanzhou/Ruoyu.Study/blob/7ae1659d0fd4fbec94dfe33c36ce1b7b74d4fd92/src/services/ruoyu.student/docs/development/Deployment.md#linked-word-family-review)。
