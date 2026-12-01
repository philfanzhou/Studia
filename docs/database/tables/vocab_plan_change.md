# vocab_plan_change — 词汇学习计划变更记录表（只追加）

## 基本信息

- 表名：`vocab_plan_change`
- 所属数据库：`ruoyu_study_student`
- 实体类：`VocabPlanChangeEntity`
- 模块：[VocabularyPlan](../../modules/VocabularyLearning/VocabularyPlan.md)
- 状态规则权威：[ADR-0019 统一语义模型](https://gitee.com/philfanzhou/Ruoyu.Study/blob/ee58b013057858e9e17b4073be5131fdecebc046/docs/adr/0019-vocabulary-learning-context.md)

## 字段定义

| 字段 | 类型 | 约束 | 说明 |
|------|------|------|------|
| id | UUID | NOT NULL, PK | 变更记录 ID（应用生成） |
| plan_id | UUID | NOT NULL, 外键 | 计划 ID → `vocab_plan(id)` ON DELETE CASCADE |
| actor_type | SMALLINT | NOT NULL | 操作主体：1=student（计划归属学生）、2=teacher |
| actor_teacher_id | UUID | NULL | actor=teacher 时的教师 ID |
| action | TEXT | NOT NULL | 动作：create / update / adopt / release / end / complete（仅历史）/ reactivate（一次性迁移恢复历史 Completed） |
| before_values | TEXT | NULL | 变更前关键字段快照（JSON：bookId、unitIds、segments、dailyNewWords、controller、controllerTeacherId、status、totalWords；2026-10-24 前的行没有 segments）；create 时 NULL |
| after_values | TEXT | NULL | 变更后关键字段快照（JSON，同上） |
| created_at | TIMESTAMPTZ | NOT NULL | 变更时间（UTC） |

## 索引

| 索引名 | 字段 | 类型 | 说明 |
|--------|------|------|------|
| PK_vocab_plan_change | (id) | 主键 | 记录唯一 |
| IX_vocab_plan_change_plan_id_created_at | (plan_id, created_at) | B-tree | 按计划回放变更历史；按计划取最近一次教师修改时间（teacherAdjustedAt） |

## 约束

- 外键：`plan_id` → `vocab_plan(id)` ON DELETE CASCADE（随计划级联删除）

## 业务规则

- **只追加**：仓储只提供 `Add` 与只读查询，不提供更新或删除（ADR-0019「PlanChange 只追加」不变量）
- 每次成功修改（含创建、接管、释放、结束）写一行；version 冲突或权限拒绝不写；计划不再自动完成，新词学完与刷新 total_words 都不写行
- 公共结束入口退役后，新的 `end` 行只由 `20261030000000_EndReviewOnlyVocabularyPlans` 及其启动收敛写入（无范围的 Active 设置，actor_type=1、created_at=结束时刻，前后快照只改 status；[ADR-0026](https://gitee.com/philfanzhou/Ruoyu.Study/blob/ee58b013057858e9e17b4073be5131fdecebc046/docs/adr/0026-vocabulary-plan-requires-book.md)）
- `reactivate` 只由迁移 `20261024000000_AddVocabularyContinuousPlans` 写入（actor_type=1、created_at=迁移时刻）；计划统计以该计划最后一次 `complete` 与其后最近的 `reactivate` 计算打卡率空档
- 多位教师先后操作时后写生效，历史按 `created_at` 排序回放
- **只读查询 teacherAdjustedAt**（IKLY0N）：`max(created_at) WHERE plan_id = ? AND actor_type = 2 AND action = 'update'`，
  无匹配行为 NULL；供 GET plan 的 active 与 GET today 返回，口径见
  [VocabularyPlan](../../modules/VocabularyLearning/VocabularyPlan.md)「教师调整时间 teacherAdjustedAt」节。不改表结构、不需要迁移

## 迁移

- 创建：`20261011010000_AddVocabularyLearningPlans`（见 [migrations.md](../migrations.md)）
