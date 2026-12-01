# CheckIns — 打卡日历只读读取

Current date authority: [ADR-0025](https://gitee.com/philfanzhou/Ruoyu.Study/blob/ee58b013057858e9e17b4073be5131fdecebc046/docs/adr/0025-server-learning-calendar.md). Student determines daily writes and statistics from its server Beijing calendar; client date/timezone fields are compatibility hints only. Saved historical local dates remain unchanged. This supersedes earlier client-local date descriptions below.

状态规则引用 [ADR-0019](https://gitee.com/philfanzhou/Ruoyu.Study/blob/ee58b013057858e9e17b4073be5131fdecebc046/docs/adr/0019-vocabulary-learning-context.md)（PlanDay 当日打卡、「持续计划」节的历史恢复空档），
术语引用 [Vocabulary Learning](https://gitee.com/philfanzhou/Ruoyu.Study/blob/ee58b013057858e9e17b4073be5131fdecebc046/docs/contexts/vocabulary-learning/CONTEXT.md)（Cumulative Check-in Days、Check-in Streak）。
这是只读观察：不生成计划日、不评分、不改计划，也没有表结构变化或配置。

## 内部 HTTP 契约

`GET /api/vocabulary/students/{studentId}/check-ins?from=yyyy-MM-dd&to=yyyy-MM-dd&tzOffsetMinutes=0`

沿用 ADR-0019 的受信任内部边界：Student 不校验 JWT，Portal 必须先校验账户与学生的关联。User Portal 的
[打卡日历](https://gitee.com/philfanzhou/Ruoyu.Study/blob/ee58b013057858e9e17b4073be5131fdecebc046/src/user_portal/docs/modules/Vocabulary/CheckIns.md)与 Teacher Portal 的[日常全班看板](https://gitee.com/philfanzhou/Ruoyu.Study/blob/ee58b013057858e9e17b4073be5131fdecebc046/src/teacher_portal/docs/modules/DailyRoster.md)消费此接口。`from`/`to` 各一次、首尾包含，
跨度 1..62 天；时区输入仅为兼容校验（整数 -720..840），实际固定使用北京时间 +480。

成功为 `{success:true,data:{studentId,today,firstPlanDate,totalCheckInDays,currentStreak,days}}`：

| 字段 | 口径 |
|---|---|
| today | 服务端当前时刻对应的北京时间日期 |
| firstPlanDate | 该学生最早计划的本地开始日（created_at 换算为北京时间）；没有计划为 null，供前端限制翻月 |
| totalCheckInDays | 该学生所有计划（Active、Ended、历史 Completed）中 completed_at 非空的计划日的去重 local_date 数；换计划不清零，同一天两个计划只计一次 |
| currentStreak | 今天已打卡时从今天、否则从昨天往回数连续的已打卡日；遇到未打卡日停止，无计划日跳过不中断，今天未完成不中断 |
| days | 请求范围内每天一项 `{date, state}`，按日期升序 |

`state` 取值：

| state | 条件（按顺序判定） |
|---|---|
| future | 晚于 today |
| checkedIn | 任一计划在该 local_date 有 completed_at 非空的计划日 |
| noPlan | 不被任何计划覆盖：计划覆盖从本地开始日到 Active 的 today 或终态计划的最终 updated_at 本地日，扣除被恢复计划的空档（最后一次 complete 本地日次日到 reactivate 本地日前一日）；包括第一个计划之前、两个计划之间与结束之后 |
| pending | 被覆盖的 today 尚未打卡 |
| missed | 被覆盖的过去日期未打卡，包括新词已学完、没有范围内复习、学生也没追加范围的无任务日 |

| HTTP / code | 情形 |
|---|---|
| 400 / VOCAB_STUDENT_ID_INVALID | 学生 ID 不是非空 GUID |
| 400 / VOCAB_CHECKIN_RANGE_INVALID | 缺少、重复或非 yyyy-MM-dd 的 from/to，to 早于 from，或超过 62 天 |
| 400 / VOCAB_TIMEZONE_INVALID | 偏移重复、非整数或越界 |
| 404 / VOCAB_STUDENT_NOT_FOUND | 学生不存在 |

## 实现边界

经用户批准归并旧设置后，已移除计划的覆盖区间、恢复空档和原始完成日期从 [历史事实表](../../database/tables/vocab_plan_legacy_history.md) 读取，与当前计划在同一只读快照内合并。日期去重，历史完成不按新规则重算；当前设置的创建时间保持原值。维护过程见 [Consolidation](./Consolidation.md)。

`VocabularyCheckInRepository` 在显式 `REPEATABLE READ READ ONLY` 事务中读取学生是否存在、该学生全部计划的状态与
created_at/updated_at、complete/reactivate 变更时间，以及计划日中 completed_at 非空的去重 local_date；不读题目、作答或
记忆卡，不写任何数据，释放时回滚。`VocabularyCheckInService` 在内存中计算覆盖区间、状态、累计与连续天数；连续天数最多回看到
最早计划开始日或最早打卡日。新计划日的 local_date 由服务端北京时间确定，本接口按已保存值使用，不改写历史日期。

## 验证入口

- `Tests/Vocabulary/VocabularyCheckInServiceTests.cs`：五种状态、跨计划去重累计、今天未完成与已打卡的连续天数、无计划空档与换计划不中断、未打卡中断、恢复空档、时区换算、输入校验。
- `Tests/Vocabulary/VocabularyCheckInHttpEndpointTests.cs`：真实 loopback Kestrel 上的参数校验（不读库）、成功字段与顺序、404。
- `Tests/VocabularyCheckInPostgresTests.cs`：PG15 随机库上只读取本学生的计划、已打卡日期与恢复变更，数据指纹不变。

```bash
cd src/services/ruoyu.student/src
dotnet build Ruoyu.Study.Student.sln --configuration Release
dotnet test Tests/Ruoyu.Study.Student.Domain.Tests.csproj --configuration Release --no-build --filter FullyQualifiedName~VocabularyCheckIn
```

PG 用例需要 `STUDENT_SCAN_TEST_CONNECTION` 专用 PG15 管理员连接串。
