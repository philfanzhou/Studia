# VocabularyPlan — 词汇学习计划与 Lexarbor 词库客户端

## Current daily settings contract

Current authority: [ADR-0024](https://gitee.com/philfanzhou/Ruoyu.Study/blob/ee58b013057858e9e17b4073be5131fdecebc046/docs/adr/0024-vocabulary-continuous-daily-routine.md), with the scope rule from [ADR-0026](https://gitee.com/philfanzhou/Ruoyu.Study/blob/ee58b013057858e9e17b4073be5131fdecebc046/docs/adr/0026-vocabulary-plan-requires-book.md).

Plans represent continuous daily settings. Retired settings are no longer queried for management views; the wire response retains latestFinished:null for cached clients. The old end method is removed. Create and update require one to twenty books; `segments: []` returns 400 `VOCAB_PLAN_SCOPE_INVALID` and no Active settings are created implicitly. Historical rows and change snapshots may still contain an empty scope (empty bookId, null unitIds, zero totalWords) and remain readable; migration `20261030000000_EndReviewOnlyVocabularyPlans` ended the Active ones. Student/Teacher ownership and optimistic versions are preserved. The public end endpoint returns 409 VOCAB_ROUTINE_CONTINUOUS without a write; Completed/Ended are historical only. Existing ids and daily history are retained. Historical state parsing, archived check-ins and migration history are retained.

> 状态规则的唯一权威位置是 [ADR-0019 统一语义模型](https://gitee.com/philfanzhou/Ruoyu.Study/blob/ee58b013057858e9e17b4073be5131fdecebc046/docs/adr/0019-vocabulary-learning-context.md)；
> 术语见 [docs/contexts/vocabulary-learning/CONTEXT.md](https://gitee.com/philfanzhou/Ruoyu.Study/blob/ee58b013057858e9e17b4073be5131fdecebc046/docs/contexts/vocabulary-learning/CONTEXT.md)。
> 本文档只记录接口契约、错误码与实现事实，不复制状态规则。
> 同模块的 [VocabularyLearning](./README.md)（记忆卡与 FSRS 核心）由 IKKT4S 提供。

## 功能与一句话概括

为 Vocabulary Learning 上下文提供词汇学习计划（Plan/PlanChange）的存储、权限与生命周期管理，
以及 Student → Lexarbor 的词库浏览转发与计划范围读取客户端（IKKT4U）。

## HTTP 接口（`/api/vocabulary`）

受信任内部调用（[ADR-0002](https://gitee.com/philfanzhou/Ruoyu.Study/blob/ee58b013057858e9e17b4073be5131fdecebc046/docs/adr/0002-homework-identity-authority.md)/ADR-0019）：
本组端点**不新增认证**，`studentId`/`teacherId` 由 Portal 在请求边界校验身份、英语学科与管辖关系后注入；
服务端不校验身份（信任来自 Portal）。actor 为 `{"type":"student"}` 或 `{"type":"teacher","teacherId":"…"}`。

| 方法与路径 | 用途 |
|---|---|
| `GET /api/vocabulary/catalog/books` | 词库浏览转发：Lexarbor 全部启用词书（浏览器不能直连 Lexarbor） |
| `GET /api/vocabulary/catalog/books/{bookId}/units` | 词库浏览转发：书的单元列表（含 wordCount/meaningCount） |
| `GET /api/vocabulary/students/{studentId}/plan` | 当前 Active 设置（无则 null）；latestFinished 固定为 null 占位；`active` 额外带 `teacherAdjustedAt`（见下） |
| `POST /api/vocabulary/students/{studentId}/plans` | 创建计划：`{actor, segments, dailyNewWords}` 或兼容的 `{actor, bookId, unitIds?, dailyNewWords}`（视为一个书段）；actor=teacher 时 controller=Teacher |
| `PUT /api/vocabulary/plans/{planId}` | 修改计划：`{actor, version, segments?, dailyNewWords?}`，`segments` 是完整的新书段列表（1–20 段，不允许空范围）；兼容字段 `bookId?`/`unitIds?` 只改第一个书段（`unitIds: []` 回到整书），其余书段不变；同时提供时以 `segments` 为准。教师修改 controller=Student 的计划时同次转为该教师控制 |
| `POST /api/vocabulary/plans/{planId}/adopt` | 教师接管（兼容保留，Portal 不再调用）：`{teacherId, version}`；已是 Teacher 时更新 controllerTeacherId |
| `POST /api/vocabulary/plans/{planId}/release` | 教师释放控制权（撤销指派）：`{teacherId, version}`；已是 Student 时无操作 |
| `POST /api/vocabulary/plans/{planId}/end` | 兼容拒绝入口：`{actor}`；有效 actor 返回409 VOCAB_ROUTINE_CONTINUOUS，无领域结束实现 |
| `POST /api/vocabulary/plans/batch-get` | ≤100 个 planId 批量读取（Portal 列表用） |

成功响应沿用 `{success:true, data:…}` 信封；失败响应为 `{success:false, code, message}`（`code` 为下方固定错误码）。

### 书段范围 segments

计划范围是有序书段列表（[ADR-0019「持续计划」](https://gitee.com/philfanzhou/Ruoyu.Study/blob/ee58b013057858e9e17b4073be5131fdecebc046/docs/adr/0019-vocabulary-learning-context.md#持续计划)）：
`segments: [{bookId, unitIds}]`，`unitIds` 为有序单元或 `null`（整本书）。请求中须有 1–20 段，
`bookId` 去空白后非空且不重复，单元 ID 去空白后非空，同段内重复单元按首次出现去重，空数组等同整本书；
不满足返回 400 `VOCAB_PLAN_SCOPE_INVALID`（书或单元为空仍用 `VOCAB_BOOK_ID_REQUIRED`/`VOCAB_UNIT_IDS_INVALID`）。

计划的所有读响应（plan、create/update/adopt/release、batch-get、overview）都带 `segments`；
原 `bookId`/`unitIds` 字段继续返回**第一个书段**，以兼容未升级的消费方，多书段计划的完整范围只能从
`segments` 读取。`totalWords` 是全部书段去重后的单词数，同一单词在多本书中只计一次。

### 修改权限

| actor | 计划 controller | 允许 |
|---|---|---|
| teacher | 任意 | 全部字段；原为 Student 时同次改为 controller=Teacher、controllerTeacherId=该教师（不建 Homework 行）；已是 Teacher 时 controllerTeacherId 不变 |
| student | Student | 全部字段；持续任务不可结束 |
| student | Teacher | 只能扩大范围或不调低 dailyNewWords：原书段按原位置保留，每段只能在单元末尾追加单元或由部分单元改为整本书，新书段只能追加在末尾；任何删除、换书、重排、整本书改部分单元或调低 → 整次 403，计划不变；旧结束入口统一返回409 |

只提供 `dailyNewWords` 时，学生在教师计划上须严格提高（等于或调低 403，与原行为一致）；同一请求带
`segments` 时允许保持原值。范围变化时，该计划所有计划日（含已打卡的日，`completed_at` 不变）的“新词已学完”标记被清除（见
[DailyLearning](./DailyLearning.md)）。

### 教师调整时间 teacherAdjustedAt

IKLY0N 起，`GET …/plan` 的 `data.active` 在计划字段之外增加 `teacherAdjustedAt`：该计划最近一次
**教师修改参数**（`vocab_plan_change` 中 actor=teacher 且 action=update）的 `created_at`，ISO-8601 UTC；
没有这类变更时为 `null`。

- 只算教师 update：create（含教师指派新建）、adopt、release、end、历史 complete、reactivate 与学生的修改都不计入；
  教师修改学生自建计划或教师控制的计划都计入，多位教师时取最新一次。
- 只读派生值（[ADR-0019](https://gitee.com/philfanzhou/Ruoyu.Study/blob/ee58b013057858e9e17b4073be5131fdecebc046/docs/adr/0019-vocabulary-learning-context.md) PlanChange），不新增表、列或迁移；
  不返回差异内容、教师 ID 或姓名，不提供"学生已读"状态。
- 只出现在本端点的 `active` 与每日学习的 `GET …/today`（见 [DailyLearning](./DailyLearning.md)）；`latestFinished` 始终为 null；
  create/update/adopt/release/batch-get、overview、plan-stats 的响应形状不变（回归测试断言）。
- 查询沿用请求的取消令牌；查询失败时整个请求失败（本端点无领域错误映射，返回 500），不返回部分数据。
- 兼容与回滚：新增可选字段，旧调用方忽略即可；回滚只需删除该字段，不影响数据。User Portal 对 plan 与 today
  两个 GET 原样透传。

## 错误码

| code | HTTP | 语义 |
|---|---|---|
| `VOCAB_BOOK_NOT_FOUND` | 404 | 词书不存在（Lexarbor 404） |
| `VOCAB_BOOK_DISABLED` | 422 | 词书已停用（Lexarbor 422） |
| `VOCAB_UNIT_NOT_FOUND` | 404 | unitId 不存在或属其他书（Lexarbor 不区分，客户端统一） |
| `VOCAB_CATALOG_UNAVAILABLE` | 503 | Lexarbor 5xx/429/超时/网络故障（可重试）或未配置；不透传 Lexarbor 响应原文 |
| `VOCAB_PLAN_NOT_FOUND` | 404 | 计划不存在 |
| `VOCAB_PLAN_ACTIVE_EXISTS` | 409 | 该学生已有进行中计划（含并发创建撞部分唯一索引） |
| `VOCAB_PLAN_VERSION_CONFLICT` | 409 | version 不匹配，修改被拒绝且不写变更 |
| `VOCAB_PLAN_NOT_ACTIVE` | 409 | 计划已 Completed（仅历史）/Ended，不可再修改 |
| `VOCAB_PLAN_FORBIDDEN` | 403 | 权限不足（学生对教师计划缩小/换书/重排范围、调低每日数量或结束计划） |
| `VOCAB_PLAN_SCOPE_EMPTY` | 400 | 计划范围为空（全部书段没有任何词条） |
| `VOCAB_PLAN_SCOPE_INVALID` | 400 | 书段列表为空、超过 20 段或同一本书出现多次 |
| 参数类（`VOCAB_ACTOR_INVALID` 等） | 400 | 请求参数校验失败 |

## 关键决定

- **每个学生至多一个 Active 由数据库兜底**：`vocab_plan` 上的部分唯一索引
  `IX_vocab_plan_student_id_active (student_id) WHERE status = 1`；两个并发创建同时通过前置检查时，
  第二个提交撞索引整体失败（计划与变更都不落库），映射为 409 `VOCAB_PLAN_ACTIVE_EXISTS`。
- **所有修改按 version 串行并留痕**：每次成功修改 `version+1` 并追加一行 `vocab_plan_change`
  （create/update/adopt/release/reactivate，含前后值 JSON 快照，快照含 `segments`）；version 不匹配 409 且不写变更。
  `complete` 只存在于历史数据，计划不再自动结束。
- **total_words 只在创建/改范围时快照**：单书段整书范围直接取词条分页响应的 `wordCount`（范围内去重单词数）；
  单元范围逐单元分页读取，按 meaningId 去重（应对跨页内容变化）、按 normalizedWord 跨单元去重计数；多书段时
  逐段读取单词集合，按 normalizedWord 跨书去重。不随词库内容实时变化；每日学习发现范围内已无可学新词时，
  按当前范围词数刷新（`RefreshTotalWordsAsync`：计划保持 Active、`version+1`，不写变更，版本已变则放弃）。
- **Catalog calls.** Student sends a `catalog` API key to the internal Lexarbor address. The timeout is five seconds. Authentication failures map to `VOCAB_CATALOG_UNAVAILABLE`. See [deployment settings](../../development/Deployment.md#lexarbor-business-api-keys).
- **计划不自动结束**：最后一个新词学完时计划保持 Active，只有 `end` 使其 Ended；原自动完成方法已删除。
- **历史 Completed 一次性恢复**：迁移 `20261024000000_AddVocabularyContinuousPlans` 对没有 Active 计划、且
  最近一个已结束计划（Completed/Ended 中 `updated_at` 最大者，同时刻按 id）为 Completed 的学生，把该计划改回
  Active（`version+1`、`updated_at=now()`），并写一条 actor=student 的 `reactivate` 变更（前后值快照只改 status）。
  迁移 SQL 不能访问词库，因此 `total_words` 保留完成时的快照（旧行为在完成时已按当时范围刷新），由每日学习下次
  发现范围已无新词时按当前范围刷新。该步骤只在 EF 迁移中执行一次，`DatabaseInitializer` 的启动修复不会再恢复。
- **startDate 取创建时刻的 UTC 日期**：创建入口未携带时区（Portal 未传）；
  PlanDay 的本地日历归属由每日学习任务（IKKT4V）按请求时区处理。

## 不包含（由后续任务实现，见 IKKT3Y 拆分）

每日学习编排、选词与出题、判分、PlanDay（见 [DailyLearning](./DailyLearning.md)，IKKT4V）、统计、
Portal 页面、Homework 背单词作业类型（IKKT4T）、FSRS 参数优化器。
书内少于 4 个单词时 Lexarbor 无法出题：建计划时不阻止，出题侧按单元退整书重试/跳过处理（见 DailyLearning）。

## 数据库依赖

- 表 [vocab_plan](../../database/tables/vocab_plan.md)、[vocab_plan_change](../../database/tables/vocab_plan_change.md)
  （迁移 `20261011010000_AddVocabularyLearningPlans`，`DatabaseInitializer` 双轨幂等建表；`segments` 列与历史计划恢复见
  `20261024000000_AddVocabularyContinuousPlans`）。
- 依赖 `student_profile(id)` 级联删除；计划表不引用记忆卡表（与 IKKT4S 无代码依赖）。

## 验证入口

- 领域行为（InMemory）：`Tests/Vocabulary/VocabularyPlanServiceTests.cs`（权限矩阵、扩大/缩小判定、教师调整转移控制权、留痕、version、adopt/release、total_words 刷新、取消、teacherAdjustedAt 口径）。
- 计划端点 HTTP（自建 Kestrel + InMemory）：`Tests/Vocabulary/VocabularyPlanHttpEndpointTests.cs`（`active.teacherAdjustedAt`、`segments` 往返与兼容字段、403/400、其他响应形状不变、查询失败与请求取消）。
- 迁移与恢复：`Tests/VocabularyContinuousPlanMigrationPostgresTests.cs`（单书段转换、端到端场景 27 的恢复条件、重复启动不再恢复、多书段阻止 Down）。
- Lexarbor 客户端（伪造 HTTP）：`Tests/Vocabulary/LexarborClientTests.cs`（错误映射、不泄露原文、跨页去重、范围口径）。
- PostgreSQL：`Tests/VocabularyPlanPostgresTests.cs`（建计划/409/并发/级联删除/取消/幂等启动/最近教师修改时间查询）、
  `Tests/VocabularyPlanMigrationPostgresTests.cs`（迁移三形态 + Down 只删新表）。
- 需要环境变量 `STUDENT_SCAN_TEST_CONNECTION`（与其他 Student PostgreSQL 套件相同的专用 PG15 管理员连接串）。
- 真实镜像冒烟：本地容器 `ghcr.io/philfanzhou/lexarbor:edge`（须含 Lexarbor #239），浏览书与单元、建计划、
  `total_words` 与 Lexarbor `wordCount` 一致。
