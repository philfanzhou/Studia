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

[学习网关](../../../src/Service/LearningGateway.cs)向 Lexarbor 转发到期复习查询、取下一题及作答请求。复习历史、记忆调度和判分归 [Lexarbor](./README.md) 管理。旧版 Student 使用的空计划关联与检查约束见[历史题目表](../../database/tables/vocab_issued_question.md)。

## 验证与启用

按[学习服务接入说明](../../development/Deployment.md#lexarbor-business-api-keys)核对学习权限和目标存储。先检查[网关转发与存储绑定](../../../src/Tests/LearningGatewayPostgresTests.cs)，再用无进行中计划的学生验证无到期卡和有到期卡两条路径，作答后重新查询复习记录。

旧版 Student 的全实例升级顺序和降级限制见[迁出前的自由复习部署说明](https://gitee.com/philfanzhou/Ruoyu.Study/blob/7ae1659d0fd4fbec94dfe33c36ce1b7b74d4fd92/src/services/ruoyu.student/docs/development/Deployment.md#自由复习升级与回退)。
