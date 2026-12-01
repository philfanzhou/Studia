# VocabularyOverview — 词汇量与记忆阶段概览

Current date authority: [ADR-0025](https://gitee.com/philfanzhou/Ruoyu.Study/blob/ee58b013057858e9e17b4073be5131fdecebc046/docs/adr/0025-server-learning-calendar.md). Student determines daily writes and statistics from its server Beijing calendar; client date/timezone fields are compatibility hints only. Saved historical local dates remain unchanged. This supersedes earlier client-local date descriptions below.

状态规则引用 [ADR-0019](https://gitee.com/philfanzhou/Ruoyu.Study/blob/ee58b013057858e9e17b4073be5131fdecebc046/docs/adr/0019-vocabulary-learning-context.md)，术语引用
[Vocabulary Learning](https://gitee.com/philfanzhou/Ruoyu.Study/blob/ee58b013057858e9e17b4073be5131fdecebc046/docs/contexts/vocabulary-learning/CONTEXT.md)。本接口提供只读观察，
不开始学习、不更新计划总词数，也不生成计划日。

## 内部 HTTP 契约

`GET /api/vocabulary/students/{studentId}/overview?tzOffsetMinutes=0`

信任边界沿用 ADR-0019：Student 不校验 JWT，Portal 必须先校验学生归属后注入 studentId。
User Portal 的[统计展示与作业进度](https://gitee.com/philfanzhou/Ruoyu.Study/blob/ee58b013057858e9e17b4073be5131fdecebc046/src/user_portal/docs/modules/Vocabulary/Statistics.md)消费此接口；Homework 仍只保存 planId。studentId 必须是非空 GUID；时区默认 0，整数范围 -720..840，
接受整数前后空白与正负号；空值、非整数及重复参数（包括相同值）均拒绝。

成功为 `{success:true,data:...}`，data 包含：

| 字段 | 口径 |
|---|---|
| studentId | 请求学生 |
| requestNow / localDate / tzOffsetMinutes | 捕获一次服务端 UTC 请求时刻，按固定北京时间 +480 换算日期，返回的偏移固定为480 |
| vocabularySize | 全部历史卡中，按 wordKey 去重后最高阶段为 Mastered 的词数，短语同样计一 |
| stages.learning / familiar / mastered | 全部历史卡，每词取所有词义的最高阶段；使用已有 Fsrs 阶段阈值（默认 7/21 天），null stability 按 0 |
| stages.new | 当前 Active 范围内没有任何对应卡的去重词数；无 Active 为 0 |
| dueReviews | 此学生全部 `due_at <= requestNow` 的卡数，含旧计划/范围外卡，不按词去重、不限制 100 张；当日尚未到期的不计 |
| plan | 当前 Active 的完整摘要，无计划为 null |

plan 字段复用计划契约：id、studentId、bookId、unitIds（有序；两者为第一个书段的兼容字段）、dailyNewWords、controller、
controllerTeacherId、status、startDate、totalWords、version、createdAt、updatedAt、segments（有序书段 `{bookId, unitIds}`）；枚举为字符串。
stages.new 的范围是全部书段。
不新增进度算法，totalWords 是现存计划快照。

New 与其余三个阶段的统计范围不同，四项相加不代表计划总词数。
词/词义键视为不透明值，按两列精确匹配；某词历史其他词义有卡，但当前范围词义均无卡时，
它可同时计入历史阶段与 New。范围读取复用现有 Lexarbor 分页与单元过滤；
词义删除后不再进入 New 的范围，历史卡仍计入词汇量与阶段。

| HTTP / code | 情形 |
|---|---|
| 400 / VOCAB_STUDENT_ID_INVALID | 非法或空 GUID |
| 400 / VOCAB_TIMEZONE_INVALID | 非法、越界或重复时区参数 |
| 404 / VOCAB_STUDENT_NOT_FOUND | 学生不存在 |
| 503 / VOCAB_CATALOG_UNAVAILABLE | Active 范围词库不可用，不用 New=0 假成功 |

失败为 `{success:false,code,message}`，503 使用固定消息，不输出词库原始正文。
无 Active 时不访问词库。请求取消传至范围 HTTP 与数据库，不转换为 500 或成功响应。

## 一致性与实现边界

所有数据库读取位于显式 `REPEATABLE READ READ ONLY` 事务：确认学生、读取 Active 计划、
一次投影该学生全部卡所需键/稳定性/到期时间，随后释放数据库事务和逻辑连接，再读取外部范围并在内存按词聚合。
使用现有学生索引，不逐词查询，不读取评分日志，不增加 schema 或依赖。
学生与当前计划合为一次参数化 LEFT JOIN，卡只投影键/稳定性/到期四列；经现有 EF relational
command 管线执行，保留 SQL 拦截、参数化和取消，避免冷请求的查询编译成本。
概览响应及 Lexarbor entries 读取使用生成的 JSON 元数据，后者保留 Web JSON 的大小写和数字字符串兼容。
所有退出路径释放并回滚只读事务，不调用 SaveChanges、评分、计划完成或计划日写方。

该保证只覆盖 Student 数据库；Lexarbor 内容可变，不保证两个产品的原子快照。
这是系统内掌握词数，不是真实词汇量估算。回滚只需移除新接口代码，不删学习数据。

## 验证入口

- `Tests/Vocabulary/VocabularyOverviewServiceTests.cs`：阶段与非默认阈值、精确键、历史词义、
  多义/短语、New 的独立统计范围、时区与到期边界、取消/失败释放。
- `Tests/Vocabulary/VocabularyOverviewHttpEndpointTests.cs`：真实动态 loopback Kestrel，
  序列化、输入与固定信封、请求取消传递。
- `Tests/VocabularyOverviewPostgresTests.cs`：专用 PG15，通过环境变量
  `STUDENT_SCAN_TEST_CONNECTION` 输入管理员连接串，每例随机数据库；验证跨学生隔离、
  两个上下文并发更新时单快照、失败/进行中 SQL 取消释放事务、数据指纹零写。
  性能例使用 5000 卡、2 万日志、真实分页 HTTP 词库 fixture（200 条/2 页），
  两页词库正文在 fixture 启动前生成，以提供受控快速词库；没有预发 Student 请求。
  在独立新测试进程记录首个冷请求及五次暖请求，完整 HTTP 请求 <500ms（默认完整缓冲正文后停止计时；另记录客户端 JSON 解析/断言耗时），SQL 固定 3 次（含 SET READ ONLY）。
  这是隔离本地库和快速词库 fixture 的测量，不推断生产网络延迟。

```bash
cd src/services/ruoyu.student/src
dotnet build Ruoyu.Study.Student.sln --configuration Release
dotnet test Tests/Ruoyu.Study.Student.Domain.Tests.csproj --configuration Release --no-build --filter FullyQualifiedName~VocabularyOverview --logger 'console;verbosity=detailed'
```

易错词、批量计划统计与 Portal 展示各有独立任务，不属于本接口。
