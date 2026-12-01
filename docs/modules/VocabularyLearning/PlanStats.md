# VocabularyPlanStats — 计划批量进度与打卡统计

Current date authority: [ADR-0025](https://gitee.com/philfanzhou/Ruoyu.Study/blob/ee58b013057858e9e17b4073be5131fdecebc046/docs/adr/0025-server-learning-calendar.md). Student determines daily writes and statistics from its server Beijing calendar; client date/timezone fields are compatibility hints only. Saved historical local dates remain unchanged. This supersedes earlier client-local date descriptions below.

状态规则引用 [ADR-0019](https://gitee.com/philfanzhou/Ruoyu.Study/blob/ee58b013057858e9e17b4073be5131fdecebc046/docs/adr/0019-vocabulary-learning-context.md)，术语引用
[Vocabulary Learning](https://gitee.com/philfanzhou/Ruoyu.Study/blob/ee58b013057858e9e17b4073be5131fdecebc046/docs/contexts/vocabulary-learning/CONTEXT.md)。这是只读观察，不刷新计划总词数、不生成计划日、不评分或结束计划。

## 内部 HTTP 契约

`POST /api/vocabulary/plans/stats`，JSON body：`{"planIds":["非空 GUID"],"tzOffsetMinutes":0}`。

沿用 ADR-0019 的受信任内部边界：Student 不校验 JWT；Portal 必须先验证所有请求计划的学生归属，
不能直接转发未经授权的客户端 IDs。User Portal 的[统计展示与作业进度](https://gitee.com/philfanzhou/Ruoyu.Study/blob/ee58b013057858e9e17b4073be5131fdecebc046/src/user_portal/docs/modules/Vocabulary/Statistics.md)消费此接口；Homework 仍只保存 planId。
原始输入限 1..100 个，重复项也占限额；按 GUID 去重，保持首次出现顺序。时区默认 0，整数范围 -720..840。

成功为 `{success:true,data:[...]}`，每个请求 ID 返回一项：

| 字段 | 口径 |
|---|---|
| planId / missing | 不存在时仅返回这两个字段，missing=true；学生删除使计划级联删除 |
| studentId / status | 存在计划的学生归属与 Active/Completed/Ended 字符串（Completed 仅历史；进行中且进度达到 100% 仍为 Active） |
| totalWords | 既有计划快照（全部书段去重单词数），不随本次词库读取刷新 |
| learnedWords | 当前全部书段范围中，存在对应学生与精确 wordKey/meaningKey 卡的去重 wordKey 数；多义、跨书同键与短语都按一个词计 |
| learningProgress | learnedWords/totalWords，零分母为 0；不夹到 100%，词库变化可能使当前已学数超过旧总数快照 |
| previouslyLearnedWords | 已学范围中，卡的 first_learned_plan_id 非空且不同于该计划的去重 wordKey 数；NULL 不能证明在其他计划学过，不计入 |
| checkInDays | 统计窗口内 completed_at 非空的计划日数；Active 另纳入该学生归并归档中截至今日的已打卡日期，按日期去重，包括早于当前计划创建日的历史打卡；与 new_words_learned 数量无关 |
| elapsedDays | 本地开始日到 Active 的今日或终态结束日，首尾包含，扣除历史恢复空档后至少 1 日 |
| checkInRate | checkInDays/elapsedDays，比例值而非百分数 |

创建接口未携带时区且旧 start_date 为 UTC 日期，统计从 created_at 加请求偏移计算开始日；
Completed/Ended 从不可再修改的最终 updated_at 加同一偏移计算结束日。Active 的今日使用一次捕获的请求时刻。
只计窗口内 local_date，不回写存储、不迁移历史日期；提高每日数量不会改变日历分母，终态分母不随时间增长。
显式归并后，Active 的打卡分子并入原来已完成的历史日期，当前计划创建日和 elapsedDays 分母保持原口径，checkInRate 仍为二者相除、不夹到 100%。Completed/Ended 统计不并入其他计划的归档。归档与计划日聚合仍在同一条 SELECT、同一只读快照中完成。
被一次性迁移恢复的计划（[ADR-0019「持续计划」](https://gitee.com/philfanzhou/Ruoyu.Study/blob/ee58b013057858e9e17b4073be5131fdecebc046/docs/adr/0019-vocabulary-learning-context.md#持续计划)）从分母扣除空档：
最后一次 `complete` 变更所在本地日的次日，到其后最近的 `reactivate` 所在本地日的前一日（按同一偏移换算，截断在统计窗口内）；
complete 当天与 reactivate 当天仍计入。没有 reactivate 的计划不扣除。
范围中已删除的词义不再命中，历史卡仍保留。同一有序书段列表在一次请求内只读取一次（逐段读取词条，同一卡键只计一次），跨请求没有缓存。

| HTTP / code | 情形 |
|---|---|
| 400 / VOCAB_PLAN_IDS_INVALID | 非法 JSON、缺少/空/超过 100 个 IDs、非法或空 GUID |
| 400 / VOCAB_TIMEZONE_INVALID | 非整数、空值或越界偏移 |
| 503 / VOCAB_CATALOG_UNAVAILABLE | 任一存在计划的范围词库读取失败；整个请求失败，不用零进度伪造成功 |

错误信封为 `{success:false,code,message}`，词库故障使用固定消息，不透传原始正文。
全缺失请求成功且不访问词库。取消传至词库与数据库，不转换为成功或 500。

## 一致性与实现边界

先在短只读事务中读取候选计划并释放连接，再获取外部词库范围。随后开启新的 `REPEATABLE READ READ ONLY` 事务，重读并比较计划版本、归属、状态、范围和窗口字段，只有一致时才在该快照聚合卡和打卡日期。变化时最多重试一次；持续变化返回固定 503 / `VOCAB_STATISTICS_UNAVAILABLE`。词库等待不持有数据库事务。
计划查询投影所需列，并以两个 LATERAL 子查询同时读出每个计划最近的 reactivate 与其前最近的 complete 时间；参数化 JSON 关系表按 student_id、word_key、meaning_key 三列匹配，
卡片先按去重的 `(student_id, scope_id)` 匹配并物化，再关联各计划计算去重单词数和首次学习归属，避免同一学生多个计划重复扫描同一范围。
SQL 集合聚合按词去重，不拼接复合键，不逐计划/逐词查询。
正常存在计划时四条数据 SELECT、两次 SET TRANSACTION READ ONLY；版本重试增加有界的元数据读取。全缺失时一条 SELECT。
沿用现有索引，不读评分日志，不增加迁移或依赖。退出与取消释放事务并回滚，不 SaveChanges。
此保证只覆盖 Student 数据库，不提供与可变外部 Lexarbor 的分布式快照。
不统计旧 FSRS 遗忘历史，不推算真实词汇量。撤销新接口即可回滚，学习数据保持原状。

## 验证入口

- `Tests/Vocabulary/VocabularyPlanStatsServiceTests.cs`：范围复用/精确键去重、多书段读取、输入顺序、比例与时区窗口、恢复空档扣除（端到端场景 28）、终态、取消和失败释放。
- `Tests/Vocabulary/VocabularyPlanStatsHttpEndpointTests.cs`：真实动态 loopback Kestrel、信封/字段/输入/上限、固定 503 与请求取消。
- `Tests/VocabularyPlanStatsPostgresTests.cs`：PG15 随机数据库、学生隔离/NULL 首次计划/范围删除、多义短语与分隔符碰撞、日历窗口、并发快照、进行中 SQL 取消、所有路径数据指纹不变。
  性能使用 5000 卡与 2 万日志、200 范围词条/两页受控快速 HTTP 词库；单计划与 100 计划分别在独立新测试进程运行。
  记录首次冷请求和五次暖请求的完整响应缓冲时间、客户端 JSON/断言时间、SELECT/命令/分页数量。
  每次完整 HTTP <500ms 是隔离 loopback 基线，不代表生产网络 SLO。

```bash
cd src/services/ruoyu.student/src
dotnet build Ruoyu.Study.Student.sln --configuration Release
dotnet test Tests/Ruoyu.Study.Student.Domain.Tests.csproj --configuration Release --no-build --filter 'FullyQualifiedName~VocabularyPlanStats&FullyQualifiedName!~Cold'
dotnet test Tests/Ruoyu.Study.Student.Domain.Tests.csproj --configuration Release --no-build --filter FullyQualifiedName~ColdSinglePlanCompleteHttpUnder500ms --logger 'console;verbosity=detailed'
dotnet test Tests/Ruoyu.Study.Student.Domain.Tests.csproj --configuration Release --no-build --filter FullyQualifiedName~Cold100PlansCompleteHttpUnder500ms --logger 'console;verbosity=detailed'
```

PG 用例需要 `STUDENT_SCAN_TEST_CONNECTION` 专用 PG15 管理员连接串，不能跳过真实数据库验收。
概览、易错词及 Portal 展示分别有独立契约，不属于本接口。
