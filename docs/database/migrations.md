# 迁移历史

## 迁移清单

| 迁移名称 | 日期 | 说明 |
|----------|------|------|
| AddTutoringReviewLink | 2026-12-28 | Adds the nullable [review link](../modules/Tutoring.md#reviews) to tutoring attempts and refreshes the visible view. Downgrade refuses saved reviews. |
| AddTutoringSoftDeletion | 2026-12-26 | Adds nullable deletion metadata to tutoring_conversation, the tutoring_visible_execution view and [transition audit](../modules/Tutoring.md#administrator-soft-deletion-and-recovery). Existing history remains visible. Downgrade refuses hidden conversations or audit entries. |
| AddTutoringConversations | 2026-12-26 | Moves each [conversation title](../modules/Tutoring.md#conversation-titles) to its own student-scoped row. Downgrade copies the current title back to all attempts and discards pending title requests. |
| AddTutoring | 2026-12-25 | Adds [tutoring attempts and ordered references](../modules/Tutoring.md#photo-storage) to shared originals. No history import. Downgrade refuses populated attempts. |
| LinkExerciseHomework | 2026-12-13 | Adds [exercise homework links](../modules/AnalysisArchive.md#exercise-homework) for new assignments. No backfill. |
| AddAnalysisArchive | 2026-12-13 | Adds the [analysis archive](../modules/AnalysisArchive.md) schema for reports, revisions and materials. No historical backfill. |
| RetireMistakeSourceIntegration | 2026-11-30 | Drops the retired Mistake source integration schema (snapshots, handoff receipts, returned operations, removal tombstones, their guards and the scan fence). Refuses while any of those tables holds a row; Down recreates the empty schema. See [Mistake source integration removal](#mistake-source-integration-removal). |
| ImageOrientation | 2027-01-02 | Adds nullable orientation state and a due-work index on image. Historical images stay out of the queue. |
| ImageIdentity | 2027-01-01 | Splits image identity and physical files, retaining original UUIDs, holds and input hashes. See [offline relocation](../development/OriginalRelocation.md). |
| AddSharedOriginal | 2026-11-30 | Creates `shared_original` (unique student and server hash) and `original_hold` (one reference per image, holder kind and owner ID). No changes to historical upload records or fingerprints; no backfill. Startup and migrations use the same SQL; Down refuses once any original has been registered. See [shared original intake](../modules/ImageUpload/ImageUploadSubmit.md#shared-original-intake). |
| InitialCreate | 2026-05-01 | 创建 student_profile, student_user_mapping, student_open_subjects 表 |
| AddIsDefaultToStudentUserMapping | 2026-05-01 | 为 student_user_mapping 添加 is_default 字段 |
| AddImageUploadTables | 2026-05-03 | 创建 image_upload_record, image_fingerprint 表 |
| AddCleanupIndexes | 2026-05-09 | 添加清理相关索引 |
| AddRecordTypeToUploadRecord | 2026-05-09 | 为 `image_upload_record` 添加 `classification` 与 `version` 两列（不存在 record_type 字段；classification 列后由启动收敛移除） |
| AddSubjectGradeToUploadRecord | 2026-05-20 | 为 `image_upload_record` 添加 `subject`、`grade` 列（守卫 SQL：`ADD COLUMN IF NOT EXISTS`；两列后由启动收敛移除；2026-10-01 恢复发现，见下节） |
| AddImageRotationsToUploadRecord | 2026-05-22 | 为 `image_upload_record` 添加 `image_rotations` 列（守卫 SQL；2026-10-01 恢复发现，见下节） |
| RemoveCheckInTables | 2026-06-08 | 移除 check_in 和 check_in_item 表（守卫 DROP IF EXISTS，无表时为无操作；2026-10-01 恢复发现，见下节） |
| FingerprintSetNullOnDelete | 2026-06-28 | 将 image_fingerprint.upload_record_id 外键策略改为 ON DELETE SET NULL |
| AddReturnReasonToUploadRecord | 2026-06-28 | 为 image_upload_record 添加 return_reason 字段（可空），用于教师审核退回时记录退回原因 |
| AddProcessingScanFence | 2026-09-29 | 新增 `processing_entered_at`、数据库入态触发器及 `(status,created_at,id)` 扫描索引；现有 Processing 行以迁移时数据库时钟回填，既有上传数据不删除 |
| AddReturnedRecordOperation | 2026-09-30 | 新增 `returned_record_operation` 表（退回记录幂等操作，IKJEY4）：operation_id 主键、payload_digest 与 upload_record_id；`DatabaseInitializer.GetTableCreationSql` 同步双轨建表。纯新增表，无存量改写；回滚 = Mistake 停传 operationId，旧路径不受影响 |
| AddUploadSourceSnapshot | 2026-10-02 | 新增不可变 manifest/exact-key 引用、RESTRICT FK 和来源内容/删除 guards，默认不取得历史快照 |
| AddUploadContentRevision | 2026-10-02 | 新增非空 UUID 与内容投影函数/触发器；现有记录仅回填新字段，保留内容、Version 与 scan fence，启动双轨幂等修复缺失结构 |
| AddUploadRecordRemovalTombstone | 2026-09-30 | 新增 `upload_record_removal_tombstone` 表（上传记录删除墓碑，IKJEY6）：record_id 主键、removed_at、removed_image_count；`DatabaseInitializer.GetTableCreationSql` 同步双轨建表。纯新增表，无存量改写与回填；回滚 = 部署回退旧版本 |
| AddVocabularyLearningCards | 2026-10-11 | 新增 `vocab_memory_card`、`vocab_review_log` 两张表（词汇学习记忆卡与评分日志，IKKT4S）：卡主键 (student_id, word_key, meaning_key)、(student_id, due_at) 索引、学生级联删除；日志只追加、bigint identity 主键、随卡级联删除。幂等 SQL（`CREATE TABLE IF NOT EXISTS`）；`DatabaseInitializer.GetTableCreationSql` 同步双轨建表。纯新增表，无存量改写 |
| AddVocabularyLearningPlans | 2026-10-11 | 新增 `vocab_plan`、`vocab_plan_change` 两张表（词汇学习计划与变更记录，IKKT4U）：计划含部分唯一索引 `IX_vocab_plan_student_id_active (student_id) WHERE status = 1`（每学生至多一个 Active 的数据库兜底）、学生级联删除、version 乐观并发；变更记录只追加、随计划级联删除。幂等 SQL（`CREATE TABLE IF NOT EXISTS`）；`DatabaseInitializer.GetTableCreationSql` 同步双轨建表。纯新增表，无存量改写 |
| AddVocabularyLearningDaily | 2026-10-11 | 新增 `vocab_plan_day`、`vocab_issued_question`、`vocab_attempt` 三张表（每日学习编排、出题与判分，IKKT4V）：计划日复合主键 (plan_id, local_date) 并随计划级联删除；已发题目含选项快照与正确选项 ID（只存服务端），直挂学生级联删除；作答记录主键 = issued_question_id（一对一兜底每题至多判分一次），随题目级联删除。幂等 SQL（`CREATE TABLE IF NOT EXISTS`）；`DatabaseInitializer.GetTableCreationSql` 同步双轨建表。纯新增表，无存量改写 |
| AddVocabularyFreeReviews | 2026-10-11 | `vocab_issued_question.plan_id` 可空，CHECK只允许NULL Review；幂等追加迁移与启动收敛，不改已有行；NULL题存在时Down拒绝 |
| AddVocabularyFillLetters | 2026-10-16 | 新增字母模式/完整答案与作答字母存储，选择题列可空，互斥CHECK；方向3存在时独占锁下Down拒绝 |
| AddVocabularyDailyTasks | 2026-10-26 | `vocab_plan_day` 追加可空 `daily_tasks`，保存两组每日名单与真实进度；不回填已打卡历史，有名单时Down拒绝 |
| AddVocabularyContinuousPlans | 2026-10-24 | `vocab_plan` 新增非空 `segments`（既有 book_id/unit_ids 原样转为单书段），`vocab_plan_day` 新增 `new_words_exhausted`；一次性把符合条件学生的最近 Completed 计划恢复为 Active 并写 reactivate 变更；存在多书段计划时Down拒绝 |
| AddVocabularyReviewState | 2026-10-11 | 新增 `vocab_review_log.state_before/state_after` 可空 smallint 状态快照，无默认值/历史回填；迁移与启动收敛共用幂等补列 SQL，旧版本写方可继续写 NULL |
| AddVocabularyNotebook | 2026-11-01 | 新增 `vocab_notebook_item` 表（学生生词本，ADR-0027）：(student_id, word_key, meaning_key) 唯一、定位/加入方 CHECK、学生级联删除；`DatabaseInitializer.GetTableCreationSql` 同步双轨建表。纯新增，不改已有数据；Down 只删除本表（丢失生词本条目，不影响记忆卡与学习记录） |
| AddVocabularyNotebookRejection | 2026-11-03 | Rejected notebook items (ADR-0027): adds nullable `vocab_notebook_item.review_comment`, lets the location check accept status 3 (submission ID, no location), and adds a check that only status 3 carries a review comment. The same idempotent SQL runs in startup convergence and repairs a stamped table missing the column. Existing pending and ready rows are unchanged; there is no backfill, so items removed by earlier rejections are not recovered. Down takes an exclusive table lock and refuses while any rejected row or review comment exists; otherwise it drops the column and restores the previous location check. Rollback: an older Student version must not run while rejected rows exist, because it would read them as ready items without a location. Either keep this version, or delete the rejected rows (the old behavior) and then run Down. |
| AddVocabularyNotebookRevision | 2026-11-03 | Revised notebook items (ADR-0027): adds nullable `original_word`, `original_part_of_speech` and `original_meaning` to `vocab_notebook_item`, adds `CK_vocab_notebook_item_original` (all null, or a ready item with the original word and meaning), and replaces `CK_vocab_notebook_item_review_comment` so a note is also allowed on a revised ready item. The same idempotent SQL runs in startup convergence after the rejection SQL; it adds missing columns and checks and replaces a review-comment check that does not yet allow the note. Existing rows are unchanged; there is no backfill. Down takes an exclusive table lock and refuses while any original text, or a review comment on an item that is not rejected, exists; otherwise it restores the previous review-comment check and drops the columns. Rollback: an older Student binary ignores the columns, so code rollback is safe while they remain. Deleting the marks (set the three columns and the note of ready items to null) loses only display history and lets Down run. EF applies each Down in its own transaction, so a downgrade past several migrations can stop part way at a refusing step. |
| AddVocabularyNotebookSources | 2026-11-17 | Multiple sources per notebook meaning; automatic legacy backfill, relationship uniqueness and a guarded downgrade. See [Multiple notebook family sources](#multiple-notebook-family-sources). |

`processing_entered_at` 由 PostgreSQL 触发器在 INSERT 为 Processing 或从其它状态转入 Processing 时写入，离开该状态时清空。扫描界限使用数据库时钟，不依赖应用节点时钟。迁移会锁定 `image_upload_record` 并为已有 Processing 行回填；部署前先停写、备份并评估锁等待。旧版本应用可忽略新增可空列，回退应用时保留列与触发器；若必须回退数据库结构，先停写与备份，再确认新扫描消费者已停用，不能在新消费者仍运行时执行 Down。

## 迁移发现恢复（2026-10-01，IKJFJ4）

三个历史迁移（AddSubjectGradeToUploadRecord、AddImageRotationsToUploadRecord、RemoveCheckInTables）原本缺少 `[DbContext]`/`[Migration]` 发现特性，EF 迁移链在全新库上静默跳过它们（`MigrateAsync` 只应用 10/13 条，`image_upload_record` 缺 `image_rotations` 列，首次实体写入报 42703）；共享 `DatabaseInitializer` 的启动收敛（`EnsureUploadRecordSchemaAsync` 补列）掩盖了该缺口，纯链工具库（`dotnet ef database update`）不受其保护。本变更：

- 为主文件内联补回 `[DbContext(typeof(StudentDbContext))]` + `[Migration("<id>")]`（对齐 202609xx 手写迁移先例，不生成 Designer/BuildTargetModel），恢复后全链 13 条可发现；
- 三项 Up/Down 改为等价的 `IF [NOT] EXISTS` 守卫原生 SQL（列名/类型/默认值不变）。三项此前不可发现即从未在任何环境执行过，无历史行为可变；守卫使全新链式库（补加）、10 条历史链式库（补加）与盖章/遗留库（列已存在 → 无操作）三种形态都安全——无守卫时盖章库应用会在 `subject`/`grade` 上撞 42701；
- 快照 `StudentDbContextModelSnapshot.cs` 移除 `ImageUploadRecordEntity` 的 `Classification`/`Grade`/`Subject` 陈旧属性映射，与当前模型一致，避免下次 `migrations add` 生成虚假 DropColumn。

不对已初始化生产库补写/修正 EF 历史（initializer 的 stamp/遗留路径语义零改动）；废弃列（classification/subject/grade）的收敛权威仍是启动期 `EnsureUploadRecordSchemaAsync`。门禁测试：`Tests/MigrationDiscoveryPostgresTests.cs`（纯链 13 条 + 实体写入 + 幂等 + 盖章/缺列两种形态），全程不调用 `DatabaseInitializer`。

## 词汇学习记忆卡迁移与回退

`AddVocabularyLearningCards`（20261011000000，第 18 条可发现迁移）以单条幂等 SQL 创建
[vocab_memory_card](./tables/vocab_memory_card.md) 与 [vocab_review_log](./tables/vocab_review_log.md)。
全新库纯迁移链、盖章缺表库（`DatabaseInitializer` 双轨修复）与重复启动三种形态收敛到相同结构
（门禁：`Tests/VocabularyMigrationPostgresTests.cs`，全程用 `information_schema` 比对）。

回退代码后新表保留不影响旧版本（旧二进制不读写这两张表）。需要删除结构时：先停写并备份
（评分日志是学习历史），确认所有学习写方停机后执行 Down——Down 只删除这两张新增表，
其余表不受影响；删除后学习记录不可恢复，重新升级从空卡重新开始。

## 评分状态快照升级与回退

`20261011030000_AddVocabularyReviewState` 追加可空 `smallint` 列 `state_before` / `state_after`，无默认值、无历史回填。升级只补列，既有卡、日志行及其原值不变。全新建表 SQL 包含两列；追加迁移与 Student initializer 共用 `ADD COLUMN IF NOT EXISTS`，启动锁与事务覆盖盖章缺列修复，重复和并发启动得到相同类型与可空性。

新版本每次成功评分保存真实输入与结果；滚动发布或回退的旧二进制可继续不提供两列，其日志仍为 NULL。历史 NULL 表示未知，本次升级不据此声称统计历史完整。推荐代码回退保留列。必须执行数据库 Down 时，先停止所有评分写方、备份并切回不读取两列的版本；Down 只移除这两列，保留卡、日志和其他表，但状态信息会丢失。重新升级只补空列，不恢复或猜测丢失值。门禁见 `Tests/VocabularyReviewStateMigrationPostgresTests.cs`。

## 词汇学习计划迁移与回退

`AddVocabularyLearningPlans`（20261011010000，第 19 条可发现迁移，晚于 IKKT4S 的 20261011000000）以单条幂等 SQL 创建
[vocab_plan](./tables/vocab_plan.md) 与 [vocab_plan_change](./tables/vocab_plan_change.md)。
与记忆卡迁移相同：全新库纯迁移链、盖章缺表库（`DatabaseInitializer` 双轨修复）与重复启动三种形态收敛到相同结构
（门禁：`Tests/VocabularyPlanMigrationPostgresTests.cs`，全程用 `information_schema` 比对）。

回退代码后新表保留不影响旧版本（旧二进制不读写这两张表）。需要删除结构时：先停写并备份（变更记录是计划的修改历史），
确认所有计划写方停机后执行 Down——Down 只删除这两张新增表，其余表（含 IKKT4S 的两张词表）不受影响；
删除后学生的计划与变更历史不可恢复。

## 每日学习迁移与回退

`AddVocabularyLearningDaily`（20261011020000，第 20 条可发现迁移，晚于 IKKT4U 的 20261011010000）以单条幂等 SQL 创建
[vocab_plan_day](./tables/vocab_plan_day.md)、[vocab_issued_question](./tables/vocab_issued_question.md) 与
[vocab_attempt](./tables/vocab_attempt.md)。与计划迁移相同：全新库纯迁移链、盖章缺表库（`DatabaseInitializer` 双轨修复）
与重复启动三种形态收敛到相同结构（门禁：`Tests/VocabularyDailyMigrationPostgresTests.cs`，全程用 `information_schema` 比对）。

仅原Daily迁移阶段的旧代码回退可保留这三张表；应用FreeReview并产生NULL题后，旧Student读取不兼容，必须遵循下文自由复习回退边界。需要删除结构时：先停写并备份（作答记录是学习历史），
确认所有学习写方停机后执行 Down——Down 只删除这三张新增表，其余表（含 IKKT4S/IKKT4U 的四张词表）不受影响；
删除后学生的当日进度、已发题目与作答历史不可恢复。

## 已移除的表

### check_in（已移除）

打卡记录表，于 2026-06-08 移除。打卡功能已从当前服务范围中移除。

### check_in_item（已移除）

打卡项目表，于 2026-06-08 移除。与 check_in 表一起级联删除。

## 内容修订升级与回退

`AddUploadContentRevision` 是第 14 条可发现迁移。纯 EF 链与启动期盖章/遗留库共同使用同一事务 SQL：独占锁表、按既有 reader 的逻辑预检所有行、补字段、仅为缺失/零 UUID 回填、设置默认值和非空约束、安装触发器。现有内容 JSON、业务字段、关联、Version 和 `processing_entered_at` 不改写；重复初始化不会重发已有身份，即使迁移历史已盖章，也会修复缺失默认值/触发器。损坏 rotation 中无法表示为 Int32 的数字列出记录 ID/原因并使事务整体失败，不丢弃数据。

维护窗口先停写与备份，预检异常须修正来源数据后重新升级。回退旧 app 时保留字段/触发器，旧二进制无需写新列。数据库 Down 仅在停用所有 revision 消费者、停写和备份后执行；Down 删除新字段/函数而保留记录，重新升级会产生新 baseline，不能声称恢复先前被观察的 UUID。迁移失败/取消事务没有半成品；生产恢复后消费者重新读取当前权威身份。专项门禁见 `ContentRevisionPostgresTests`、`ImageObjectWritesPostgresTests` 和 `MigrationDiscoveryPostgresTests`，连接输入必须指向可创建/删除随机库的自有 PostgreSQL15。

## 来源快照迁移与不可逆边界

`AddUploadSourceSnapshot` 是第15条可发现迁移。正规链、!40库升级与盖章缺表修复共用同一 SQL 原子发布本表/guards，既有 record/revision/fingerprint/tombstone 保持。启动会话 advisory lock 覆盖迁移发现、历史盖章与后续收敛，串行化多实例初始化；纯 EF 工具迁移仍在停写、单迁移进程维护窗口执行。取消、无权限或 SQL 失败不发布半套新 guard。

任何快照存在时 Down 在独占锁下失败且保全数据，不能回退 guardless app/删除 pin。空表且所有消费者/写方停机、已有备份时允许受控 Down。备份恢复必须含新表、原来源与 guards，并保留原对象存储；恢复后 GET 同一 manifest，SQL 和对象删除仍受保护。（本能力已由 `RetireMistakeSourceIntegration` 退役，见文末。）

## 来源交接迁移与永久归档

第16条AddSourceHandoffReceipt（20261003020000）创建原消费receipt、唯一身份和RESTRICT snapshot FK；移除snapshot→current FK，以active/archived最终guards替换永久current冻结。原snapshot/keys及历史owner永不变，所有receipt targets永久pin。正规EF链、model snapshot、盖章修复和共用initializer覆盖同SQL；并发重复启动不恢复旧FK/freeze。旧snapshot仍存在而current已删除的归档库合法。

receipt与精确消费最终元组同tx、deferred guards拒绝部分COMMIT；原current/fingerprint/tombstone保留既有规则。非空receipt禁止Down和旧binary/helper回退，空receipt也须停所有写方/消费者、完整备份并先处理旧snapshot不可逆边界。完整dump/restore含snapshot/receipt/current/fingerprint/tombstone与函数/trigger/FK，原对象桶保留；恢复后历史同payload回放与active/archived保护核对（本能力已退役，见文末）。

## 自由复习迁移与回退

> 本节及下文填字母、持续计划、每日两组任务的升级和回退条件适用于迁出前的 Student 词汇表。历史步骤固定到平台提交 `7ae1659d`。旧库交接与退役见[迁移指南](../development/LearningHandoff.md)，当前网关配置见[学习服务接入](../development/Deployment.md#lexarbor-business-api-keys)。

`20261011040000_AddVocabularyFreeReviews` 晚于ReviewState，复用原题目表、student FK与非NULL plan FK。Up只去掉plan_id非空并添加 `plan_id IS NOT NULL OR kind=2` CHECK，不改既有题目/作答/卡/日志。initializer先修缺表，再在现有session advisory lock和事务下收敛，盖章仍NOT NULL、缺表、重复/并发启动均修复；model snapshot同步可空导航与CHECK。

Down在独占表锁下先检查NULL题，有则固定异常失败并保留数据/约束/迁移历史；无NULL才恢复NOT NULL并移除CHECK。旧二进制读NULL不兼容，不能一般性代码回退；[旧版部署指南](https://gitee.com/philfanzhou/Ruoyu.Study/blob/7ae1659d0fd4fbec94dfe33c36ce1b7b74d4fd92/src/services/ruoyu.student/docs/development/Deployment.md#自由复习升级与回退)定义先全部升级再启用入口的顺序。专项测试核验存量指纹、CHECK/FK与级联；MigrationDiscovery独立完整ID链持续保留。

## 填字母存储迁移与回退

`20261016000000_AddVocabularyFillLetters` 在FreeReview之后追加：题目新增可空text列 `letter_pattern`（JSON字符串/null数组）与 `answer_word`（完整原文），作答新增可空text列 `filled_letters`（原样字符串数组）；`options_snapshot` / `correct_option_id` 改为可空。`CK_vocab_issued_question_answer_shape` 保证方向1/2只有选择题字段，方向3只有字母字段，其他方向不允许。已有行与其文本字节不改写，没有默认值或历史回填。

正规EF链与initializer共用同一幂等SQL；启动先修缺表，再在既有session advisory lock与事务内修复盖章缺列/NOT NULL/CHECK，重复与并发启动收敛。模型/快照同步。升级后的 Student 自动在符合条件的复习中签发方向3，无功能开关；现有启动 initializer 自动迁移与收敛 schema。隐藏字母与答案保持内部，答后才返回完整单词；方向1/2的HTTP与判分不变。三题型的判分、发音门禁、真实作答统计和 Portal 消费均已实现。易错展示从已保存的完整单词/释义读取，损坏快照仍按键回退并标记 snapshotIncomplete。

旧Student二进制不能读取方向3，恢复复习流量前必须完成兼容 Portal 消费方与全部 Student 实例升级。维护顺序见[旧版部署指南](https://gitee.com/philfanzhou/Ruoyu.Study/blob/7ae1659d0fd4fbec94dfe33c36ce1b7b74d4fd92/src/services/ruoyu.student/docs/development/Deployment.md#填字母存储升级与回退)。Down在题目表ACCESS EXCLUSIVE锁下先检查方向3；存在则固定错误 `Fill-letter questions prevent schema downgrade.`，数据、结构与迁移历史整体保留，不能删题/作答换取回退。无方向3且已停写/备份才移除本迁移的CHECK/三列，并恢复选择题两列NOT NULL；其他表、行和已有约束保留。该锁使并发INSERT不能越过检查。

验证入口：`Tests/VocabularyFillLettersMigrationPostgresTests.cs`覆盖纯链、存量原值、盖章修复、重复/并发initializer、互斥形态、受控Down与双向并发插入；`Tests/VocabularyFillLettersPostgresTests.cs`覆盖全部题目/作答仓储读法与原文往返，`Tests/VocabularyFillLettersAnswerPostgresTests.cs`验证真实HTTP判分与两次保存边界，`Tests/VocabularyErrorPronePostgresTests.cs`验证真实HTTP三题型统计与快照回退。使用自有PG15及随机测试库，连接见[验证](../development/Verification.md)。

## 持续计划迁移与回退

`20261024000000_AddVocabularyContinuousPlans` 在 FillLetters 之后追加（[ADR-0019「持续计划」](https://gitee.com/philfanzhou/Ruoyu.Study/blob/ee58b013057858e9e17b4073be5131fdecebc046/docs/adr/0019-vocabulary-learning-context.md#持续计划)）。
结构 SQL 幂等，正规 EF 链与 `DatabaseInitializer` 共用：`vocab_plan` 新增 `segments` text，把每行 `book_id` + `unit_ids`
原样转为 `[{"bookId":…,"unitIds":…}]` 后设为 NOT NULL；`vocab_plan_day` 新增 `new_words_exhausted boolean NOT NULL DEFAULT false`。
已学单词、记忆卡、计划日、题目、作答与 Homework 行不改写。`book_id`/`unit_ids` 保留，由应用同步为第一个书段。

同一迁移只执行一次的数据步骤：对没有 Active 计划、且最近一个已结束计划（Completed/Ended 中 `updated_at` 最大者，
同时刻按 id 降序）为 Completed 的学生，把该计划改回 Active（`version+1`、`updated_at=now()`），写一条 actor=student、
action=`reactivate` 的变更（前后值快照只差 status）。最近已结束计划为 Ended 或学生已有 Active 时不改动任何计划。
迁移 SQL 不能访问词库，`total_words` 保留完成时的快照，由每日学习发现范围已无新词时刷新。启动修复（盖章库补列）
只收敛结构，不执行恢复。

Down 在 `vocab_plan` 独占锁下检查多书段计划，存在则固定错误 `Multi-book vocabulary plans prevent schema downgrade.`，
数据、结构与迁移历史保留；否则只删除两列。恢复的计划保持 Active，旧二进制可照常读取（它会重新在新词学完时完成计划）。
旧 Student 二进制不能与多书段范围混跑，升级顺序见[旧版部署指南](https://gitee.com/philfanzhou/Ruoyu.Study/blob/7ae1659d0fd4fbec94dfe33c36ce1b7b74d4fd92/src/services/ruoyu.student/docs/development/Deployment.md#持续计划升级)。

验证入口：`Tests/VocabularyContinuousPlanMigrationPostgresTests.cs`（端到端场景 27 的恢复条件、单书段转换、
重复与并发启动不再恢复、盖章库修复、多书段阻止 Down）与 `Tests/MigrationDiscoveryPostgresTests.cs`（完整迁移链）。

## 听课记录迁移与回退

`20261025000000_AddTextbookListeningSessions` 在持续计划之后追加（[ADR-0022](https://gitee.com/philfanzhou/Ruoyu.Study/blob/ee58b013057858e9e17b4073be5131fdecebc046/docs/adr/0022-textbook-listening-records.md)）。
它新建 [textbook_listening_session](./tables/textbook_listening_session.md) 与视图 `textbook_listening_effective_session`，不改动任何既有表或行。
建表 SQL 幂等，EF 链与 `DatabaseInitializer` 共用（盖章库缺表时按表名补建）；视图在每次启动时 `CREATE OR REPLACE`。

Down 删除视图和表，全部听课记录随之丢失；执行前先停写并备份。旧 Student 二进制不读写该表，可在表存在时运行。

验证入口：`Tests/TextbookListeningPostgresTests.cs`（真实 PostgreSQL 与 Student 路由、模拟 Doctheca，含模型快照一致性、级联删除与有效视图）和 `Tests/MigrationDiscoveryPostgresTests.cs`（完整迁移链）。

## 每日两组任务迁移与回退

`20261026000000_AddVocabularyDailyTasks` 追加可空 text 列 `vocab_plan_day.daily_tasks`。EF迁移与启动收敛共用幂等补列，不回填历史、不修改 completed_at。新服务对未打卡旧日按需建立名单，保留已学数量，已复习词同时承接到独立复习组和补位组，不重放 Attempt/FSRS；超出上限的已做记录保留。词库故障时延迟转换，避免保存不完整名单；旧题仍按原有记录判分。新名单和作答不兼容旧写方覆盖，升级须停止旧 Student 写方。加列与受控Down的表锁等待上限为5秒，超时不盖成功章，解除阻挡后可重试。

已有非NULL名单时 Down 在独占表锁下固定拒绝并保留数据。安全回退保留兼容读写方和schema，或停机恢复经过核验的完整备份，不删除名单或学习事实来允许降级。验证入口：`Tests/VocabularyDailyTasksPostgresTests.cs`、`Tests/VocabularyDailyMigrationPostgresTests.cs`。

旧库的生产只读检查、完整备份、恢复验证、切换与回退步骤见[每日两组任务升级记录](https://gitee.com/philfanzhou/Ruoyu.Study/blob/7ae1659d0fd4fbec94dfe33c36ce1b7b74d4fd92/src/services/ruoyu.student/docs/development/Deployment.md#每日两组任务升级)。

## Listening calendar migration

`20261027000000_AddListeningCalendar` adds SQL-managed per-pass and activation tables plus the validity view; no legacy session or vocabulary date is rewritten. Startup converges the same schema. Activation is preserved across restarts. Down removes only the new calendar structures and loses the new pass history: stop writers and back up first. See [ListeningCalendar](../modules/ListeningCalendar.md) and [ADR-0025](https://gitee.com/philfanzhou/Ruoyu.Study/blob/ee58b013057858e9e17b4073be5131fdecebc046/docs/adr/0025-server-learning-calendar.md).

## Legacy listening calendar compatibility

`20261028000000_AddLegacyListeningCalendar` adds a unique, nullable legacy-session reference and transactional mirror trigger, relaxing only compatibility rows' duration bounds. It backfills sessions starting at or after calendar activation, preserving all original rows and native passes. Startup converges the same schema/backfill idempotently. Down locks both tables and refuses while compatibility records exist; it never deletes learning history to permit downgrade. With no compatibility rows, it restores the native-only schema/view. See [structure and verification](../modules/ListeningCalendar.md#storage-and-migration) and [deployment](../development/Deployment.md#legacy-listening-calendar-compatibility).

## Consolidated vocabulary history

`20261028010000_AddVocabularyLegacyHistory` adds the SQL-managed [calendar/origin facts table](./tables/vocab_plan_legacy_history.md). Migration/startup create an empty structure only; cleanup requires the separately approved [maintenance operation](../modules/VocabularyLearning/Consolidation.md). Nonempty history blocks Down. Preserve new code/schema after consolidation; older binaries would hide historical intervals and change statistics.

## Login quotes

`20261107000000_AddLoginQuotes` adds the `login_quote` table (unique `text`) for the student sign-in page's rotation pool. Startup converges the same schema (`LoginQuoteSchema`), so a database stamped with the migration but missing the table is repaired. Down drops only `login_quote` and loses the pool; older binaries ignore the table, so rolling back the service without Down is safe. See [Login Quotes](../modules/LoginQuotes.md); `LoginQuoteMigrationPostgresTests` covers migration, startup convergence and Down.

## StorageReferences removal

`20261107010000_DropStorageReferenceSnapshots` drops the `storage_reference_snapshot` table and its `guard_storage_reference_snapshot` function ([ADR-0030](https://gitee.com/philfanzhou/Ruoyu.Study/blob/ee58b013057858e9e17b4073be5131fdecebc046/docs/adr/0030-portal-hosted-administration.md) step 4). Snapshots expire and are not business data, so a non-empty table is dropped too. Startup also drops the table, so a database stamped with the migration but still holding it converges. Down recreates the empty table; older binaries recreate it themselves at startup, so rolling back the service without Down is safe. `StorageReferenceRemovalPostgresTests` covers migration, startup and Down.

## Mistake source integration removal

`20261130100000_RetireMistakeSourceIntegration` drops the schema of the retired Mistake source integration: the `upload_source_snapshot`, `source_handoff_receipt`, `returned_record_operation` and `upload_record_removal_tombstone` tables, their guard functions and the `trg_acquired_upload_source`/`trg_active_source_truncate` triggers on `image_upload_record`, and the scan fence (`processing_entered_at`, `trg_processing_entered_at`, `IX_image_upload_record_status_created_at_id`). Emenda #23 removed the only consumer. Unlike StorageReferences these tables held integration history, so Up locks them and fails with the table name while any of them holds a row; nothing is dropped in that case. Startup runs the same SQL (`RetiredMistakeSourceSchema.DropSql`), so a stamped database converges. Down recreates the empty schema and backfills `processing_entered_at` for Processing rows.

Older binaries map `processing_entered_at`, so roll the service back only after running Down (migrate to `20261130000000_AddSharedOriginal`). `RetireMistakeSourceIntegrationPostgresTests` covers the migration, the refusal, Down and startup convergence.


## Multiple notebook family sources

`20261117000000_AddVocabularyNotebookSources` creates the source table and its
foreign key, shape check and unique relationship index. It backfills exactly one
source for each legacy item that has a source, preserving its verification state
and exact target, then drops `IX_vocab_notebook_item_family_word`. It changes no
existing item, card, issued question, attempt, review log or plan-day row.

Startup convergence runs the same idempotent SQL after the legacy source columns
are repaired. A stamped migration with a missing source table is therefore repaired
automatically. Repeated startup keeps source row IDs and never duplicates a backfill.
No absent relation or confirmed meaning pair is inferred from spelling.

Down holds exclusive locks and refuses while any source rows exist or while a
spelling has multiple family-only meanings. Retain the compatible application and
schema after upgrade; do not delete provenance or learning facts to force rollback.
`VocabularyNotebookSourcesPostgresTests` exercises both upgrade paths on PostgreSQL.
