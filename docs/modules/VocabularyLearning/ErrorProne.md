# VocabularyErrorProne — 易错词义与真实历史覆盖

判定与历史语义唯一引用 [ADR-0019 易错词与可验证历史](https://gitee.com/philfanzhou/Ruoyu.Study/blob/ee58b013057858e9e17b4073be5131fdecebc046/docs/adr/0019-vocabulary-learning-context.md#易错词与可验证历史)，术语见 [Vocabulary Learning](https://gitee.com/philfanzhou/Ruoyu.Study/blob/ee58b013057858e9e17b4073be5131fdecebc046/docs/contexts/vocabulary-learning/CONTEXT.md)。本接口只读，不生成计划日、判分或调用 Lexarbor。

## 内部 HTTP 契约

`GET /api/vocabulary/students/{studentId}/error-prone?page=1&size=20`。沿用受信任内部边界，Student 不新增 JWT；Portal 必须先验证学生归属并注入 ID。无计划可成功查询历史；学生存在但无卡成功空列表。

成功为 `{success:true,data:...}`：

| 字段 | 内容 |
|---|---|
| studentId/requestNow/windowStart/windowEnd | 学生及本次 UTC 请求/窗口时刻 |
| page/size/total/items | 页参数、符合条件的卡总数及当前页；末页外为空，仍保留总数与全局覆盖 |
| thresholds | 生效 WindowDays/MinimumAttempts/ErrorRateThreshold/MinimumForgetCount |
| stateCoverageStart/answerCoverageStart | 状态与作答各自覆盖起点，空值表示没有可验证起点 |
| knownStateLogCount/unknownStateLogCount/historyInsufficient | 全学生窗口元数据，供整页“历史数据不足”提示，不限当前页 |

items 含 wordKey/meaningKey、word/meaning、snapshotIncomplete、attemptCount/errorCount/errorRate、`englishToChinese`, `chineseToEnglish`, `fillLetters` and `partOfSpeechChoice` (each with `attempts`, `errors` and `correctRate`)、lastAnsweredAt、recordedForgetCount/forgetCount、同名本卡覆盖字段与 reasons。比例为0..1；无作答的比例和最近作答时刻为空。reasons 固定为 `high-error-rate` / `recorded-forgetting`，可同时出现；调用方使用服务端阈值与原始计数，不另算判定。`recordedForgetCount` 是已记录次数，`forgetCount=null` 表示历史不足，不能转换为0。全局不足与本卡不足各自保留。

All seven types contribute to the overall attempt and error counts. The three linked types add `formChoice`, `relationChoice` and `formFill` alongside the original four direction objects. Wrong and Unknown count as errors. Each type has its own `attempts`, `errors` and `correctRate`, with `correctRate=null` when there are no attempts for that type.

词/释义取最新已签发快照（issuedAt、题目 ID 倒序），不回找较旧有效题。英译中与中译英保持选择题快照映射；填字母在 prompt 与 answer_word 均非空白时，word=answer_word、meaning=prompt、snapshotIncomplete=false，任一缺失或空白则以键回退并标记不完整。 Part-of-speech choice uses the same display mapping as Chinese-to-English, taking the target word from the saved correct option and the definition from the prompt.

Form choice uses the correct option's spelling and the target meaning key. Relation choice uses the target spelling in the prompt and the target meaning key. Form fill uses the saved complete spelling and target definition, as fill-in-letters does.

词/释义是授权统计展示；接口不返回题目/词库 ID、正确选项 ID、选项数组、所选 ID、填入字母、字母模式、对错标记、账户或密钥。旧快照损坏用键回退且 snapshotIncomplete=true，不使整页失败。

page≥1，size1..100，offset须可表示为Int32。省略用默认值；接受整数空白及正负号，空值/非整数/重复参数（相同值也拒绝）/越界均400。非法输入不打开数据库事务。

| HTTP / code | 情形 |
|---|---|
| 400 / VOCAB_STUDENT_ID_INVALID | 非法或空 GUID |
| 400 / VOCAB_PAGING_INVALID | 非法页参数 |
| 404 / VOCAB_STUDENT_NOT_FOUND | 学生不存在 |
| 500 / VOCAB_STATISTICS_UNAVAILABLE | 查询失败，固定消息，不返回 SQL 或异常原文 |

失败信封 `{success:false,code,message}` 使用固定英文信息。请求取消贯穿事务、SQL读取与领域聚合，不转为成功或普通失败。

## 配置与运行

`VocabularyLearning:ErrorProne` 默认 `WindowDays=30`、`MinimumAttempts=3`、`ErrorRateThreshold=0.4`、`MinimumForgetCount=2`。WindowDays1..3650，次数阈值正整数，比例有限0..1；启动校验只引用错误配置键。

显式 REPEATABLE READ READ ONLY 覆盖学生存在性、全局覆盖、全部卡及分别聚合的作答/评分状态，以及判定排序分页后按精确卡键批量读取的最近快照。非空页固定四次参数化 SELECT 加一次 SET READ ONLY（空页跳过快照 SELECT），不逐卡查询，不读取旧仓储的100卡限额；所有出口回滚释放，无 SaveChanges/迁移/依赖变化。撤下新增接口即可回滚，学习历史保留。保证只涵盖数据库快照，不估算真实词汇量，也不补造未保存事件。

## 验证入口

- `Tests/Vocabulary/VocabularyErrorProneServiceTests.cs`：阈值/阶段/排序分页、历史不足肯定证据、快照回退、配置及释放。
- `Tests/Vocabulary/VocabularyErrorProneHttpEndpointTests.cs`：动态 loopback Kestrel、输入/信封/敏感字段隔离与取消。
- `Tests/VocabularyErrorPronePostgresTests.cs`：专用 PG15 随机库、真实双数据源聚合、边界/未知/滚动覆盖、全局元数据、并发屏障、SQL/HTTP取消与零写指纹。
  性能在独立测试进程使用5000卡、2万评分日志、1.5万真实题目与作答，4000入选/1000掌握。首个冷请求及5个暖请求完整缓冲HTTP<500ms，交替页大小20/100且固定5命令；另记消费者JSON断言时间。没有提前调用被测端点，不推断生产网络SLO。

```bash
cd src/services/ruoyu.student/src
dotnet build Ruoyu.Study.Student.sln --configuration Release
dotnet test Tests/Ruoyu.Study.Student.Domain.Tests.csproj --configuration Release --no-build --filter 'FullyQualifiedName~VocabularyErrorProne&FullyQualifiedName!~Cold'
dotnet test Tests/Ruoyu.Study.Student.Domain.Tests.csproj --configuration Release --no-build --filter FullyQualifiedName~ColdAndFiveWarmCompleteHttpWith5000Cards20000LogsAnd15000AttemptsStayUnder500ms --logger 'console;verbosity=detailed'
```

PG 用例需要 `STUDENT_SCAN_TEST_CONNECTION` 专用PG15管理员连接输入，不能跳过。概览、计划统计和 Portal 展示有各自契约。
