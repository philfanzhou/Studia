# vocab_plan_day — 计划日表

## Continuous daily assignments

Current authority: [ADR-0024](https://gitee.com/philfanzhou/Ruoyu.Study/blob/ee58b013057858e9e17b4073be5131fdecebc046/docs/adr/0024-vocabulary-continuous-daily-routine.md).

No columns or saved rows are removed. Both fixed word groups can contain due or not-yet-due learned words from all student history. The independent review group reserves words first; remaining words fill the learning group. No scope requirement applies to learned words. New words still require an explicit scope. Existing daily_tasks, completed_at and real progress remain authoritative and unchanged on upgrade.

## 基本信息

- 表名：`vocab_plan_day`
- 所属数据库：`ruoyu_study_student`
- 实体类：`VocabPlanDayEntity`
- 模块：[DailyLearning](../../modules/VocabularyLearning/DailyLearning.md)
- 状态规则权威：[ADR-0019 统一语义模型](https://gitee.com/philfanzhou/Ruoyu.Study/blob/ee58b013057858e9e17b4073be5131fdecebc046/docs/adr/0019-vocabulary-learning-context.md)（PlanDay / Check-in Day；术语见 [contexts/vocabulary-learning/CONTEXT.md](https://gitee.com/philfanzhou/Ruoyu.Study/blob/ee58b013057858e9e17b4073be5131fdecebc046/docs/contexts/vocabulary-learning/CONTEXT.md)）

## 字段定义

| 字段 | 类型 | 约束 | 说明 |
|------|------|------|------|
| plan_id | UUID | NOT NULL, PK, 外键 | 计划 ID → `vocab_plan(id)` ON DELETE CASCADE |
| local_date | DATE | NOT NULL, PK | 学生本地日期（作答/请求携带，PlanDay 归属口径） |
| daily_tasks | TEXT | NULL | JSON for the task rosters, new-word locations and family quota use, unavailable new-word locations, progress, issued question IDs and extra batches. Older rows may have null JSON. |
| new_words_target | INT | NOT NULL | 当日新词目标（= 生成时的 daily_new_words，含跨零点生成的次日行） |
| new_words_learned | INT | NOT NULL | 当日已学新词数（按单词计，含再学一组） |
| due_in_scope | TEXT | NOT NULL | 独立复习组所选到期卡键（按词数封顶，JSON：`[{"w":wordKey,"m":meaningKey}]`） |
| reviewed_in_scope | TEXT | NOT NULL | 当日已复习的范围内卡键集合（JSON，只增） |
| completed_at | TIMESTAMPTZ | NULL | 完成当日要求的时刻（条件见下）；**一旦写入不撤销** |
| new_words_exhausted | BOOLEAN | NOT NULL DEFAULT false | 当日已观察到范围内没有可学新词；计划范围变化时清除（含已打卡的日，`completed_at` 不变） |
| version | INT | NOT NULL | 乐观并发版本号 |
| created_at | TIMESTAMPTZ | NOT NULL | 创建时间（UTC） |
| updated_at | TIMESTAMPTZ | NOT NULL | 最近修改时间（UTC） |

## 索引

| 索引名 | 字段 | 类型 | 说明 |
|--------|------|------|------|
| PK_vocab_plan_day | (plan_id, local_date) | 主键 | (plan, local_date) 唯一兜底；plan_id 前缀查询同被覆盖 |

## 约束

- 外键：`plan_id` → `vocab_plan(id)` ON DELETE CASCADE（学生删除经计划链式级联删除）

## 业务规则

- 两组数量、优先级、按词计数与打卡规则唯一引用 ADR-0019「持续计划」。`due_in_scope` / `reviewed_in_scope` 为独立复习组，补位卡与完成集合放在 `daily_tasks`；补位不增加 `new_words_learned`。
- `today` 和成功 `questions/next` 首次保存名单；发题与名单更新在同次保存中，version 冲突重读后重放，失败或取消不留下半份签发。已发题作答仍沿用 Attempt、FSRS、计划日的既有保存边界。
- 旧已打卡行不改写；旧未打卡行首次访问时保存新名单并保留已有真实进度，已复习卡可分别满足独立组或补位组；词库故障时延迟转换并继续保存旧进度。`completed_at` 不撤销。
- 修改范围只清除 `new_words_exhausted` 并递增 version；当天两组名单保持，次日使用新范围。已打卡后仍可自愿再学新词。

## 迁移

- 创建：`20261011020000_AddVocabularyLearningDaily`（见 [migrations.md](../migrations.md)）
- `new_words_exhausted`：`20261024000000_AddVocabularyContinuousPlans`

- `daily_tasks`：`20261026000000_AddVocabularyDailyTasks`，可空追加列，不回填历史。

继续学习批次也保存在 `daily_tasks` 中，不增加列。旧JSON缺少 ExtraBatches/LegacyDay 时默认空批次/false；旧已打卡日附加批次时显式 LegacyDay=true，保留原完成口径。新增字段不重置历史新词计数、卡或打卡，批次目标、词表、完成集合与题目关联支持刷新和跨日恢复。
