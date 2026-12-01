# vocab_plan — 词汇学习计划表

## Continuous settings representation

Current authority: [ADR-0024](https://gitee.com/philfanzhou/Ruoyu.Study/blob/ee58b013057858e9e17b4073be5131fdecebc046/docs/adr/0024-vocabulary-continuous-daily-routine.md).

The existing table is reused without destructive schema migration. Active rows always have one to twenty segments ([ADR-0026](https://gitee.com/philfanzhou/Ruoyu.Study/blob/ee58b013057858e9e17b4073be5131fdecebc046/docs/adr/0026-vocabulary-plan-requires-book.md)); data migration `20261030000000_EndReviewOnlyVocabularyPlans` (re-run idempotently at startup) set every Active row with segments [] and an empty book_id to Ended with an `end` change. Historical rows may keep segments []; book_id is then the empty string, unit_ids is NULL and total_words is 0. daily_new_words is the compatibility name for the per-group word limit. Active rows are continuous settings; public end operations are retired. Historical rows and foreign-key ids remain unchanged. The old minimum-one-segment and endable-plan descriptions below are historical. A legacy empty array with a nonempty book_id still reads as the original one-book scope.

## 基本信息

- 表名：`vocab_plan`
- 所属数据库：`ruoyu_study_student`
- 实体类：`VocabPlanEntity`
- 模块：[VocabularyPlan](../../modules/VocabularyLearning/VocabularyPlan.md)
- 状态规则权威：[ADR-0019 统一语义模型](https://gitee.com/philfanzhou/Ruoyu.Study/blob/ee58b013057858e9e17b4073be5131fdecebc046/docs/adr/0019-vocabulary-learning-context.md)（迁自 [IKKT3Y](https://gitee.com/philfanzhou/Ruoyu.Study/issues/IKKT3Y)；术语见 [contexts/vocabulary-learning/CONTEXT.md](https://gitee.com/philfanzhou/Ruoyu.Study/blob/ee58b013057858e9e17b4073be5131fdecebc046/docs/contexts/vocabulary-learning/CONTEXT.md)）

## 字段定义

| 字段 | 类型 | 约束 | 说明 |
|------|------|------|------|
| id | UUID | NOT NULL, PK | 计划 ID（应用生成） |
| student_id | UUID | NOT NULL, 外键 | 学生 ID → `student_profile(id)` ON DELETE CASCADE |
| book_id | TEXT | NOT NULL | 第一个书段的 Lexarbor 词书 ID（兼容副本，与 `segments[0].bookId` 一致） |
| unit_ids | TEXT | NULL | 第一个书段的有序单元 ID JSON 数组（兼容副本）；NULL = 整书范围 |
| segments | TEXT | NOT NULL | 计划范围的唯一来源：有序书段 JSON 数组 `[{"bookId":"…","unitIds":["…"]\|null}]`，至少一段、同一 bookId 至多一段；`unitIds` null = 整本书 |
| daily_new_words | INT | NOT NULL | 每日新词数量，1–200 |
| controller | SMALLINT | NOT NULL | 控制权：1=Student、2=Teacher |
| controller_teacher_id | UUID | NULL | controller=Teacher 时的控制教师；Student 控制时 NULL |
| status | SMALLINT | NOT NULL | 状态：1=Active、2=Completed（仅历史数据，不再新产生）、3=Ended |
| start_date | DATE | NOT NULL | 计划开始日期（学生本地日历；创建入口未携带时区时取 UTC 当日） |
| total_words | INT | NOT NULL | 全部书段去重单词数（创建/改范围时快照，不随词库实时变化；每日学习发现范围已无新词时按当前范围刷新） |
| version | INT | NOT NULL | 乐观并发版本号（每次成功修改 +1） |
| created_at | TIMESTAMPTZ | NOT NULL | 创建时间（UTC） |
| updated_at | TIMESTAMPTZ | NOT NULL | 最近修改时间（UTC） |

## 索引

| 索引名 | 字段 | 类型 | 说明 |
|--------|------|------|------|
| PK_vocab_plan | (id) | 主键 | 计划唯一 |
| IX_vocab_plan_student_id_active | (student_id) WHERE status = 1 | 部分唯一 | **每个学生至多一个 Active 的数据库兜底** |
| IX_vocab_plan_student_id_status_updated_at | (student_id, status, updated_at) | B-tree | 学生计划读取（当前 Active / 最近已结束） |

## 约束

- 外键：`student_id` → `student_profile(id)` ON DELETE CASCADE（删除学生级联删除计划与变更）
- 部分唯一索引只约束 `status = 1` 的行：Ended/Completed 与新 Active 可共存

## 业务规则

- 学生自建与教师指派是同一种计划；并发创建撞部分唯一索引时整体失败（409 `VOCAB_PLAN_ACTIVE_EXISTS`，不产生半条计划）
- 修改权限以 ADR-0019「修改计划」与「持续计划」为准：教师可改任意进行中计划的全部字段，计划原为 controller=Student 时同次改为 Teacher 与该教师；学生对 controller=Student 的计划可改全部字段，对 controller=Teacher 的计划只能扩大 `segments` 或不调低 `daily_new_words`（见 [VocabularyPlan](../../modules/VocabularyLearning/VocabularyPlan.md#修改权限)）
- 计划不自动结束；只有结束计划写入 Ended。Completed/Ended 不可再修改，唯一例外是一次性迁移的历史 Completed 恢复；所有成功修改留痕于 `vocab_plan_change`
- 应用每次写计划都同步 `book_id`/`unit_ids` 为第一个书段

## 迁移

- 创建：`20261011010000_AddVocabularyLearningPlans`（见 [migrations.md](../migrations.md)）
- 书段与历史恢复：`20261024000000_AddVocabularyContinuousPlans`（新增 `segments`，既有 `book_id`/`unit_ids` 原样转为单书段；恢复符合条件的历史 Completed 计划）
