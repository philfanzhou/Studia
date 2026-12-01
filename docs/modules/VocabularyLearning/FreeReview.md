# FreeReview — 无进行中计划的到期复习

状态规则统一引用 [ADR-0019](https://gitee.com/philfanzhou/Ruoyu.Study/blob/ee58b013057858e9e17b4073be5131fdecebc046/docs/adr/0019-vocabulary-learning-context.md#独立复习生命周期与边界)，术语见 [Vocabulary Learning](https://gitee.com/philfanzhou/Ruoyu.Study/blob/ee58b013057858e9e17b4073be5131fdecebc046/docs/contexts/vocabulary-learning/CONTEXT.md)。本能力补全产品规则14，并修复既有复习使用当前计划书ID覆盖历史目标的问题。

## 内部接口

前缀 `/api/vocabulary`；同 [DailyLearning](./DailyLearning.md) 的受信任内部边界，由后续 Portal 授权学生后消费，Student 不新增 JWT 校验或开关。

| 方法/路径 | 请求/响应 |
|---|---|
| `GET students/{studentId}/reviews` | query `localDate=YYYY-MM-DD&tzOffsetMinutes=-720..840`；`{success:true,data:{studentId,localDate,allDue}}` |
| `POST students/{studentId}/reviews/next` | 相同 query、空对象 `{}`；沿用 next 的 `question` 或 `done` 信封与安全题目投影 |
| `POST questions/{questionId}/answer` | Shares the choice and spelling answer request, saved result and answer reveal contract in [DailyLearning](./DailyLearning.md) |

两新入口要求非空学生GUID、两个必填参数各恰好一次（同值重复也拒绝）、严格日期格式和合法整数偏移；未知 query、非空/非对象 next body 为400 `VOCAB_REVIEW_QUERY_INVALID`。学生不存在404 `VOCAB_STUDENT_NOT_FOUND`，有Active409 `VOCAB_PLAN_ACTIVE_EXISTS`。旧 today/next 仍要求Active，不返回自由题。

GET只计全部到期卡，不读词库、不写数据库。next优先复用该学生未答未过期的NULL-plan Review题。无到期为 `done/no-due-reviews`，到期但缺定位或全部词义404/422为 `done/no-reviewable-due-cards`。固定503 `VOCAB_CATALOG_UNAVAILABLE` 不含上游内容；调用取消传播。旧题过期410、归属404、非法选项400继续沿用answer契约。

Free review requests each new question like a daily review: review mode for a card in the FSRS Review state, so Lexarbor chooses the type and hides the letters, and choice-only new mode (falling back once to review mode when no choice question exists) for a card still in Learning or Relearning, with the same validation and failure rules as [DailyLearning](./DailyLearning.md) ([ADR-0028](https://gitee.com/philfanzhou/Ruoyu.Study/blob/ee58b013057858e9e17b4073be5131fdecebc046/docs/adr/0028-lexarbor-selects-learning-question-types.md)). Only 404 `QUESTION_TARGET_NOT_FOUND` and 422 `QUESTION_SOURCE_UNAVAILABLE`/`QUESTION_UNAVAILABLE` skip a due card; any other Lexarbor answer is 503 with no write. New FillLetters questions retain NULL plan and write no PlanDay. Saved pending questions reuse the same six-field projection and persisted pattern without exposing the answer. Typed letters/unknown and first-result replay use the same contract.

题目发音同样适用 [DailyLearning 的发音契约](./DailyLearning.md#题目发音)，NULL plan 不改变归属和答后解锁规则。

## 实现与数据依赖

`VocabularyLearningService` 共用复习签发链，以最新题目完整三键定位跨书内容；`MemoryCardRepository.GetDuePageAsync` 按dueAt、wordKey、meaningKey的同一数据库顺序每批100张游标读取，两列键不拼接。latest按issuedAt、id倒序精确匹配student与词/词义；空定位跳过。无unitId与sameEntryKind=true保持原复习规则；题型按上述资格规则自动选择。

自由题关联与CHECK见 [vocab_issued_question](../../database/tables/vocab_issued_question.md)；判分事务见 [vocab_attempt](../../database/tables/vocab_attempt.md)。自由题作答在整个PlanDay调用链前返回，不查询、生成或更新任何计划日，不改变旧/新计划进度或打卡。真实Attempt/日志被现有 [ErrorProne](./ErrorProne.md) 统计自然读取，NULL plan不是未知日志，缺日志仍不能推算。

## 验证与启用

真实动态Kestrel Student + 受控Lexarbor HTTP + 自有PG15场景在 `Tests/VocabularyFreeReviewPostgresTests.cs`；迁移/CHECK/FK/级联/无NULL Down与NULL拒绝在 `Tests/VocabularyFreeReviewMigrationPostgresTests.cs`。连接变量沿用 `STUDENT_SCAN_TEST_CONNECTION`。隔离fixture验证不代替已部署完整端到端演示。

这两个新增PG/HTTP测试类使用现有xUnit的非并行collection，避免其服务与迁移负载影响同进程原500ms性能检查。完整Student仍运行默认 `dotnet test` 配置；不修改旧测试调度、性能数据或阈值，测试方法内的显式并发保持。

[部署/回退](../../development/Deployment.md#自由复习升级与回退)须先完成全部Student实例升级，再启用Portal消费。内部新增接口本身不代表用户页面已启用。
