# vocab_memory_card — 词汇学习记忆卡表

## 基本信息

- 表名：`vocab_memory_card`
- 所属数据库：`ruoyu_study_student`
- 实体类：`MemoryCardEntity`
- 模块：[VocabularyLearning](../../modules/VocabularyLearning/README.md)
- 状态规则权威：[ADR-0019 统一语义模型](https://gitee.com/philfanzhou/Ruoyu.Study/blob/ee58b013057858e9e17b4073be5131fdecebc046/docs/adr/0019-vocabulary-learning-context.md)（迁自 [IKKT3Y](https://gitee.com/philfanzhou/Ruoyu.Study/issues/IKKT3Y)；术语见 [contexts/vocabulary-learning/CONTEXT.md](https://gitee.com/philfanzhou/Ruoyu.Study/blob/ee58b013057858e9e17b4073be5131fdecebc046/docs/contexts/vocabulary-learning/CONTEXT.md)）

## 字段定义

| 字段 | 类型 | 约束 | 说明 |
|------|------|------|------|
| student_id | UUID | NOT NULL, PK, 外键 | 学生 ID → `student_profile(id)` ON DELETE CASCADE |
| word_key | TEXT | NOT NULL, PK | 单词键（调用方传入 Lexarbor `normalizedWord` 原值，本服务不规范化） |
| meaning_key | TEXT | NOT NULL, PK | 词义键（Lexarbor `meaningKey` 原值，不含词性） |
| state | SMALLINT | NOT NULL | FSRS 调度状态：0=New（仅领域模型，库中不出现）、1=Learning、2=Review、3=Relearning |
| stability | DOUBLE PRECISION | NULL | FSRS 稳定性（天）；首次评分后恒有值 |
| difficulty | DOUBLE PRECISION | NULL | FSRS 难度 [1, 10]；首次评分后恒有值 |
| due_at | TIMESTAMPTZ | NOT NULL | 下次到期时间（UTC） |
| reps | INT | NOT NULL | 累计评分次数 |
| lapses | INT | NOT NULL | 遗忘次数（Review 状态评 Again） |
| last_reviewed_at | TIMESTAMPTZ | NOT NULL | 最近一次评分时间（UTC） |
| first_learned_at | TIMESTAMPTZ | NOT NULL | 首次学习（首次评分）时间（UTC） |
| first_learned_plan_id | UUID | NULL | 首次学习时所属计划；之后评分不覆盖 |
| learning_step | INT | NULL | 学习/重学步骤索引；Review 状态为 NULL |
| version | INT | NOT NULL | 乐观并发版本号（并发评分不丢更新） |

## 索引

| 索引名 | 字段 | 类型 | 说明 |
|--------|------|------|------|
| PK_vocab_memory_card | (student_id, word_key, meaning_key) | 主键 | 卡键唯一 |
| IX_vocab_memory_card_student_id_due_at | (student_id, due_at) | B-tree | 到期复习查询 |

## 约束

- 主键：`(student_id, word_key, meaning_key)`
- 外键：`student_id` → `student_profile(id)` ON DELETE CASCADE（删除学生级联删除全部卡）

## 业务规则

- 卡行在首次评分时创建（`VocabularyMemoryService.RecordAsync`），因此库中 `state` 不会是 New
- 同一卡的两次评分串行生效：`version` 乐观并发，冲突自动重试一次，再冲突抛 `MemoryCardConflictException`
- 调度公式为 FSRS-6（21 个默认权重），对照测试固定于 py-fsrs 6.3.2 参考数据（见模块文档）
- 记忆阶段（New/Learning/Familiar/Mastered）按可配置 stability 阈值展示分类，不落库

## 迁移

- 创建：`20261011000000_AddVocabularyLearningCards`（见 [migrations.md](../migrations.md)）
