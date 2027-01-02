# DailyLearning — 每日新词与复习编排、出题与判分

Current date authority: [ADR-0025](https://gitee.com/philfanzhou/Ruoyu.Study/blob/ee58b013057858e9e17b4073be5131fdecebc046/docs/adr/0025-server-learning-calendar.md). Student determines daily writes and statistics from its server Beijing calendar; client date/timezone fields are compatibility hints only. Saved historical local dates remain unchanged. This supersedes earlier client-local date descriptions below.

> 当前 [Studia 网关](./README.md)把学习请求转发给 Lexarbor。下文涉及 Student 本地签发、判分、存储及旧测试类的内容仅用于追溯迁出前的实现。

## Current daily routine contract

Current authority: [ADR-0024](https://gitee.com/philfanzhou/Ruoyu.Study/blob/ee58b013057858e9e17b4073be5131fdecebc046/docs/adr/0024-vocabulary-continuous-daily-routine.md).

Today and next require Active settings ([ADR-0026](https://gitee.com/philfanzhou/Ruoyu.Study/blob/ee58b013057858e9e17b4073be5131fdecebc046/docs/adr/0026-vocabulary-plan-requires-book.md)); without them they return 404 VOCAB_PLAN_NOT_FOUND and create nothing, and the student may use [FreeReview](./FreeReview.md) for due cards. Ended history is never reactivated or erased. Existing Active settings and already saved daily lists are reused.

Each group has a limit N. New words come only from the explicit scope. Independent review reserves up to N distinct learned words from all history, due-time order first; the remaining learned words fill the learning-group gap, including not-yet-due cards. No cross-group/new-word duplication, no automatic catalog-wide new learning, no duplicate padding when history is insufficient. Every real review updates FSRS normally; fill progress does not become new-word progress. Saved daily assignments and completedAt never reset. This replaces the scope-only/due-only selection and no-Active rejection descriptions below. Extra batches remain optional new-word batches.

> 状态规则的唯一权威位置是 [ADR-0019 统一语义模型](https://gitee.com/philfanzhou/Ruoyu.Study/blob/ee58b013057858e9e17b4073be5131fdecebc046/docs/adr/0019-vocabulary-learning-context.md)；
> 术语见 [docs/contexts/vocabulary-learning/CONTEXT.md](https://gitee.com/philfanzhou/Ruoyu.Study/blob/ee58b013057858e9e17b4073be5131fdecebc046/docs/contexts/vocabulary-learning/CONTEXT.md)。
> 本文档只记录接口契约、错误码、配置与实现事实，不复制状态规则。
> 同模块的 [VocabularyLearning](./README.md)（记忆卡与 FSRS 核心，IKKT4S）与
> [VocabularyPlan](./VocabularyPlan.md)（计划与词库客户端，IKKT4U）是本模块的依赖。

## 功能与一句话概括

为 Vocabulary Learning 上下文提供每日学习编排：选词（新词按 IKKT3Y 顺序）、到期复习调度、
经 Lexarbor 单题接口出题（正确答案不出域）与判分（FSRS 评分），以及打卡口径的 PlanDay 维护（IKKT4V）。

## HTTP 接口（`/api/vocabulary`）

受信任内部调用（ADR-0002/ADR-0019）：本组端点**不新增认证**，`studentId` 由 Portal 在请求边界
校验身份后注入；`localDate`（YYYY-MM-DD）与 `tzOffsetMinutes`（-720..840）仅保留格式校验，学习日期由服务端北京时间确定。浏览器不得直连 Lexarbor。

| 方法与路径 | 用途 |
|---|---|
| `GET /api/vocabulary/students/{studentId}/today?localDate=&tzOffsetMinutes=` | 当日快照：真实新词目标/已学/`newWords.exhausted`、`learning` 两组中的学习进度与补位进度（当日范围内已无可学新词）、范围内复习要求/已完成、全部到期复习数、`dailyWords`（当日词数 `counted` 与目标 `target`）、是否已打卡、是否可再学一组，以及快照所属计划的 `teacherAdjustedAt`（见下） |
| `POST /api/vocabulary/students/{studentId}/questions/next` | `{mode: new\|review\|extra\|extra-review, extraBatchId?: GUID}` + `localDate`/`tzOffsetMinutes`（query）：下一题或 `done`（含 reason） |
| `POST /api/vocabulary/questions/{questionId}/answer` | `{studentId, letters \| optionId \| unknown: true, elapsedMs, localDate, tzOffsetMinutes}`：判分并返回正确选项 ID 或完整单词与结果 |

成功响应沿用 `{success:true, data:…}` 信封；失败响应为 `{success:false, code, message}`。

The day is checked in once its daily word count reaches the words assigned to it. The count includes finished words of both groups, extra-batch words and unit practice words answered correctly, once per word ([ADR-0040](https://gitee.com/philfanzhou/Ruoyu.Study/blob/master/docs/adr/0040-daily-word-count-check-in.md)). Lexarbor computes the count and the check-in. Student forwards `dailyWords` and the unit practice answers unchanged, so it needs no new build. See [Lexarbor's daily word count](https://github.com/philfanzhou/Lexarbor/blob/main/docs/api/LearnerProgress.md#daily-word-count-and-check-in).

**today 的 `teacherAdjustedAt`**（IKLY0N）：`data.teacherAdjustedAt` 是 `planId` 对应计划最近一次教师修改
（`vocab_plan_change` 中 actor=teacher 且 action=update）的时间，ISO-8601 UTC；从未被教师修改时为 `null`。
口径与 [VocabularyPlan](./VocabularyPlan.md)「教师调整时间 teacherAdjustedAt」节相同；查询沿用请求的取消令牌，查询失败按
`VOCAB_LEARNING_INTERNAL`（500）整体失败，不返回部分数据。

**Question and answer contract**: directions `EnglishToChinese` and `ChineseToEnglish` retain
`{id,kind,direction,prompt,options:[{optionId,text}],expiresAt}` and answer data
`{questionId,result,correctOptionId,rating,dueAt}`. A saved `FillLetters` question has exactly
`{id,kind,direction:"FillLetters",prompt,pattern,expiresAt}`. Each pattern entry is null (a blank)
or one Unicode scalar string, including supplementary letters; visible punctuation, spaces and
other nonletters are preserved. Pending daily and free-review reuse returns the saved pattern.
No options, complete answer, hidden letters, correct-option marker or Lexarbor IDs are returned.

A `PartOfSpeechChoice` review uses the choice shape with `anchorWord` (the English clue)
and `partOfSpeech` (the target part-of-speech code). The prompt is the target definition.
Choice grading, timing and retries use the existing option-ID path. Target pronunciation
unlocks after the saved answer. See [ADR-0028](https://gitee.com/philfanzhou/Ruoyu.Study/blob/ee58b013057858e9e17b4073be5131fdecebc046/docs/adr/0028-lexarbor-selects-learning-question-types.md#part-of-speech-choice).

Answer with exactly one action: `letters:["P","O","E"]`, `optionId`, or `unknown:true`.
`unknown:false` is not an action. `FillLetters` and `FormFill` accept letters or unknown. Choice questions accept
`optionId` or unknown. Letters must be an array with exactly one Unicode letter scalar per blank;
null, empty, wrong-type, multiple-scalar and nonletter entries, wrong counts, conflicting actions
and letters for a choice question return fixed 400 `VOCAB_LETTERS_INVALID` without changing
Attempt, AnsweredAt, Card or PlanDay. There is no 64-blank limit. Comparison uses
`Rune.ToUpperInvariant` per hidden scalar, without normalization, spelling variants or case
expansion. Attempt retains the original case; unknown and multiple choice save no filled letters.

Only after saved judging, `FillLetters` and `FormFill` answer data is
`{questionId,result,correctOptionId:null,correctWord,rating,dueAt}`. Correct/Good or Hard,
Wrong/Again and Unknown/Again all reveal the saved complete word to the owning student.
Repeated or concurrent answers use the first committed result, rating and word. The attempt,
issued question's answered time, FSRS update, review log and applicable progress commit together.
After a rollback, the learner can retry the same question. Replay returns the current card due
date, or the saved answer time for historical attempts whose cards are absent. See [ADR-0019](https://gitee.com/philfanzhou/Ruoyu.Study/blob/ee58b013057858e9e17b4073be5131fdecebc046/docs/adr/0019-vocabulary-learning-context.md#独立复习生命周期与边界).

**历史实现 · 迁出前的按需出题** ([ADR-0028](https://gitee.com/philfanzhou/Ruoyu.Study/blob/ee58b013057858e9e17b4073be5131fdecebc046/docs/adr/0028-lexarbor-selects-learning-question-types.md)):
Student asks Lexarbor for one question at a time and Lexarbor chooses the type. Catalog targets use
`POST /api/vocabulary/learning-question` with `{wordId,bookId,meaningId,mode,unitId,sameEntryKind:true}`.
Pending notebook submissions get no questions; a target saved from a submission before learning waited for
approval is resolved to the approved catalog meaning first (see [Notebook](./Notebook.md#新词来源与出题)).
New and extra-set words send `mode:"new"`, and Lexarbor only returns EnglishToChinese for them. A
review (daily review group, learning-group fill reviews requested in UI mode `new`, and free review)
sends `mode:"review"` only when the card is in the FSRS Review state; Lexarbor then draws uniformly
among the types it can generate for that target. A card still in Learning or Relearning sends
`mode:"new"` and gets EnglishToChinese; only when that target has no choice question (404
`QUESTION_TARGET_NOT_FOUND`, 422 `QUESTION_SOURCE_UNAVAILABLE`/`QUESTION_UNAVAILABLE`) does Student ask
once more in `mode:"review"`, so a learned word without choice distractors can still get FillLetters.
The saved kind stays Review either way. Student sends the saved relationship when eligible for linked review. Lexarbor owns the type draw, eligibility and letter hiding (`docs/api/LearningQuestions.md`). There
is no enable/disable option; a legacy `VocabularyLearning:FillLettersEnabled` value is ignored.

Student saves the type and content as received, with its own question and option IDs, kind,
plan association and times: choices keep their four options and the correct option ID;
Spelling questions keep the exact pattern and answer word. Before saving, each new
response must pass a structural check: a known type, EnglishToChinese for new mode, a non-blank
prompt, and exactly one shape (four distinct non-blank options with explicit `isCorrect` booleans
and exactly one true; or a pattern with at least one null, one element per answer scalar, visible
elements equal to the answer and nulls only on letters). A response that fails, an unknown type or
the legacy question shape is a catalog failure. The check never applies to saved questions. Pending
questions are reused without another request; pre-upgrade questions stay
reusable and judgeable with the same audio guard and statistics, including while Lexarbor is down.

**当前按需出题。** [学习网关](../../../src/Service/LearningGateway.cs)转发下一题、作答与音频请求。出题规则见 Lexarbor 的[学习题目契约](https://github.com/philfanzhou/Lexarbor/blob/main/docs/api/LearningQuestions.md)，网关接入见[学习服务配置](../../development/Deployment.md#lexarbor-business-api-keys)。旧版 Student 保存题目快照时的兼容顺序见[按需出题升级记录](https://gitee.com/philfanzhou/Ruoyu.Study/blob/7ae1659d0fd4fbec94dfe33c36ce1b7b74d4fd92/src/services/ruoyu.student/docs/development/Deployment.md#on-demand-learning-questions)。

`done` 的 reason：`daily-learning-completed`（今日学习组已完成）、`daily-reviews-completed`（今日独立复习组已完成）、`extra-batch-completed`（本批继续学习已完成）、`no-due-reviews`（无到期复习）、
`scope-exhausted`（范围内全部单词都已有卡；计划保持 Active，当日记“新词已学完”并按当前范围刷新 total_words，学生追加范围后继续学新词）；`no-reviewable-due-cards`（到期卡均缺定位或词库目标不可用，保留历史）。

## Linked word-family questions

Linked review uses the [saved Notebook source](https://gitee.com/philfanzhou/Ruoyu.Study/blob/ee58b013057858e9e17b4073be5131fdecebc046/docs/adr/0028-lexarbor-selects-learning-question-types.md#linked-word-family-review). The public question shape depends on the type.

| Direction | Prompt and clue | Answer |
| --- | --- | --- |
| `FormChoice` | Source spelling and `relationType` | One of four spelling options |
| `RelationChoice` | Target spelling and `anchorWord` for the source | One of four relationship codes in `options[].text` |
| `FormFill` | Target definition, `anchorWord` for the source and `relationType` | Letters for the null entries in `pattern` |

`RelationChoice` exposes target pronunciation immediately because it displays the target spelling. `FormChoice` and `FormFill` unlock it after a saved answer. Each uses the existing choice or spelling timing and scoring for the target card. New and extra English-to-Chinese questions can carry a saved `familySource: {word,relationType,direction}` hint. The answer word, correctness and catalog IDs remain server-side until their existing authorized reveal point.

## 题目发音

`GET /api/vocabulary/questions/{questionId:guid}/audio?studentId={guid}&locale={en-GB|en-US}`
是受信任的内部只读入口。BFF 必须先校验登录账户与 studentId 的关联；Student 校验已存题目归属，
不接受任意 wordId。英译中随时可听，中译英和填字母必须等已保存 `AnsweredAt`，包括答错和“不认识”；
过期未答仍锁定，自由复习同样适用。只读取已提交的 `AnsweredAt`，不等待或补写后续 FSRS；
作答提交前读到未答返回409，提交后重试解锁，即使后续评分失败或取消。状态和并发规则的权威见
[ADR-0019 题目发音](https://gitee.com/philfanzhou/Ruoyu.Study/blob/ee58b013057858e9e17b4073be5131fdecebc046/docs/adr/0019-vocabulary-learning-context.md#题目发音只读)。

studentId 必须恰好一次、是非空 GUID；locale 必须恰好一次，且区分大小写为 en-GB 或 en-US。
参数非法分别返回400 `VOCAB_STUDENT_ID_REQUIRED` / `VOCAB_AUDIO_LOCALE_INVALID`；无题与他人题均404
`VOCAB_QUESTION_NOT_FOUND`；中译英或填字母未答409 `VOCAB_AUDIO_LOCKED`，不调用 Lexarbor。

允许时用题目保存的完整 wordId/bookId/meaningId 调用
`GET {Lexarbor:BaseUrl}/api/vocabulary/{wordId}/audio?bookId=&meaningId=&locale=`，全部值转义，
只请求一个口音。使用既有匿名内网 HttpClient 和5秒超时，不新增配置。200响应严格投影
`{success:true,data:{locale,status,url,expiresAt}}`，只有这四个 data 字段。ready/stale 原样返回绝对
HTTP(S) URL 和 UTC ISO 时间，stale 可直接播放；missing 的 URL/时间均 null。上游404也成功返回missing。
其他状态（含400/422/429/5xx）、网络/超时、错误信封、非JSON、条目不恰好一个、口音不匹配、
未知status、缺字段/非法类型、非HTTP(S) URL或非法/非UTC时间统一503 `VOCAB_AUDIO_UNAVAILABLE`，
固定英文消息不含上游正文。请求取消沿仓储、HTTP和正文读取传播，不转成503。
所有成功与业务失败响应带 `Cache-Control: no-store`。

不写题目、Attempt、Card或PlanDay，不改FSRS、进度或打卡，也不缓存链接。日志/异常不记录签名URL。
URL是短期凭证，只经本响应→BFF白名单→当前浏览器媒体请求；Student不抓取音频，BFF不代理下载，
浏览器媒体请求不携带BFF Bearer。BFF/前端不得写storage、分析日志或持久化，每次点击现取，不自动播放。
签出后无法撤销，拿到链接者在 Lexarbor `Audio:PlaybackTtlSeconds`（默认900秒）内可下载。
Student uses its backend catalog credential for Lexarbor audio link issuance. The browser receives only the signed playback link. See [deployment settings](../../development/Deployment.md#lexarbor-business-api-keys).
签名前存储检查最长60秒，超过Student5秒超时会503；本项不调整。

Student先部署，Portal后部署。Lexarbor must have audio enabled, S3 configured and MP3s uploaded；实际部署和手机播放
需独立验收，受控测试不代表已上线。旧Portal无需调用新路由；无迁移，可回退Student路由而不改数据。
本能力是题目发音，仍不包含听音题型。

验证：`Tests/Vocabulary/VocabularyAudioTests.cs` 使用随机端口Kestrel、严格仓储替身与受控HTTP覆盖
门禁、四字段响应、上游校验、无写入、固定错误与取消；已有出题/作答合同保持。

## 错误码

| code | HTTP | 语义 |
|---|---|---|
| `VOCAB_PLAN_NOT_FOUND` | 404 | 无进行中计划（today/next 需要 Active 计划） |
| `VOCAB_QUESTION_NOT_FOUND` | 404 | 题目不存在或不属于该学生 |
| `VOCAB_QUESTION_EXPIRED` | 410 | 题目已过期（默认 30 分钟），不判分 |
| `VOCAB_DAY_NOT_COMPLETED` | 409 | 当天打卡未完成，不能开始或恢复再学一组 |
| `VOCAB_LETTERS_INVALID` | 400 | Invalid letters, action combination or direction; fixed message without submitted content |
| `VOCAB_OPTION_INVALID` | 400 | 所选选项不属于该题目，或 optionId 与 unknown 同时/均未提供 |
| `VOCAB_MODE_INVALID` | 400 | mode 不是 new/review/extra |
| `VOCAB_EXTRA_BATCH_INVALID` | 400 | 批次ID不是非空GUID，或在非extra模式携带 |
| `VOCAB_LOCAL_DATE_INVALID` / `VOCAB_TIMEZONE_INVALID` | 400 | localDate 非法 / 时区偏移超出 -720..840 |
| `VOCAB_ELAPSED_INVALID` | 400 | elapsedMs 不在 0..86400000 |
| `VOCAB_CATALOG_UNAVAILABLE` | 503 | Lexarbor 5xx/429/超时/网络故障或未配置；**开始学习/发题 503 且不改任何状态，已发出的题目仍可判分** |

## 关键决定

- **选词（IKKT3Y 技术决定）**：新词 = 范围内尚无任何对应卡（键 = normalizedWord + meaningKey，
  含跨书同键）的**单词**；一个单词的未学词义同一天一起出、计数按单词（作答时按"批次内全部
  题目已判分"结算一次）。顺序 = 书段顺序（[ADR-0019「持续计划」](https://gitee.com/philfanzhou/Ruoyu.Study/blob/ee58b013057858e9e17b4073be5131fdecebc046/docs/adr/0019-vocabulary-learning-context.md#持续计划)），
  段内为单元顺序（单元范围 = 该段 unitIds 顺序；整书 = 单元号升序）、
  Section（无/其他、A、B）、Lexarbor 返回顺序；同一词条在最早范围单元有多个位置时取最低 Section 档位，整书范围未分配单元的词条排最后。
  同一卡键出现在多个书段时只保留第一个书段的词条；新词题使用该词条所在书段的 bookId，书段限定单元时携带 unitId。
- **生词本优先（[ADR-0027](https://gitee.com/philfanzhou/Ruoyu.Study/blob/ee58b013057858e9e17b4073be5131fdecebc046/docs/adr/0027-vocabulary-notebook-and-lexarbor-submissions.md)）**：今日学习组与继续学习批次的新词来源先是
  [生词本](./Notebook.md)里已可学（ready）的条目（按加入先后），再是上述 Plan Scope 顺序，同卡键只保留第一次；`new_words_exhausted` 表示两者都已没有可学新词。
  `total_words` 与学习进度仍只按 Plan Scope 计算。Learning waits for approval: a pending item is not a new word until
  Lexarbor approves it and sync makes it ready, and a rejected item never is.
- **Paused cards**: a memory card keyed by a pending notebook item (learned from it before learning waited for
  approval) is left out of the independent review group and the fill group when the day's lists are frozen, and free
  review skips it. Once the submission is approved it is scheduled again and its questions use the approved catalog
  meaning. `review.allDue` and the free-review due count still include it; free review answers
  `no-reviewable-due-cards` when only such cards are due.
- **在途新词**：冻结每日或加学名单前先跳过其他计划占用的待答新词，再顺延选择后续可学词以补足目标；本计划的待答新词可直接恢复。暂被占用的词不代表范围已学完，不据此永久标记耗尽。同一单词不会在一天内既作新词又作复习：冻结当日名单时，任何计划中仍有待答新词或加学题的单词不进入独立复习组和补位组；加学批次选词跳过当日独立复习组与补位组里的单词。
- **固定任务存储**：`vocab_plan_day.daily_tasks` 保存所选新词卡键与词库定位快照、实际新词要求、补位卡键及已完成键、已计数新词和已签发题目 ID。`due_in_scope` / `reviewed_in_scope` 改为独立复习组，展示计数按不同 wordKey，全部所选词义作答后该词才完成。跨组按 wordKey 去重；全量到期查询使用游标分页，先过滤范围再选词，没有全学生前500张卡的截断。
- **Daily check-in**: follows the two groups in ADR-0019 "持续计划". Fill reviews remain kind=Review, are requested like every review (choice-only until the card graduates, then Lexarbor picks the type) and update the existing memory card; they only advance fill progress, never new_words_learned or new-word statistics. Regular review only serves the day's independent review group and does not keep clearing the backlog after it; mode=new serves new words first, then fill reviews. Days already checked in keep their lists; an unchecked older day keeps its real progress on first access and then builds lists by the new rules, and a reviewed card counts for both the independent and the fill group. When the catalog fails on the answer path of an old question, conversion is deferred and old progress kept; an incomplete new list is never saved.
- **today additive contract**：新增 `learning:{required,completed,fillReviewRequired,fillReviewCompleted}`，全部为按词计数的非负整数；required 为第一组实际任务量，不足时可小于计划数量。`newWords.learned` 仍只计真正新词（含自愿再学），`review.inScopeRequired/inScopeCompleted` 为独立复习组的词数，`review.allDue` 保留全部到期卡数量。`learning.completed` 包含补位，不能用于学习进度或词汇量统计。
- **New-word exhaustion**
  The daily exhaustion flag means the plan and Ready notebook have no remaining unlearned meanings.
  A new extra batch reads current sources, and a new Ready notebook meaning clears the exhausted state
  in the Today response. Plan progress and total word count still use the Plan Scope. Expanding the
  Plan Scope clears the persisted flags under the plan version check. Extra learning or the next day
  can use additions made after check-in.
- **再学一组**：`daily_tasks` 的 `ExtraBatches` 保存有限批次（按持久JSON采用类属性名序列化），每批含 id、请求别名、开始时目标/计划版本、实际要求、词库定位快照、已学词集合、题目ID和完成时刻。大小及行为规则唯一引用 ADR-0019「继续学习批次」。不新增数据库列或迁移；旧JSON缺少批次字段时读为空列表，旧已打卡日只附加标记为 legacyDay 的批次容器，原日口径保留。历史无限加学计数不回填成虚构批次。
- **extra request/response**：extra 和 extra-review 模式可提交非空GUID `extraBatchId`，其他模式携带或非法值为400 `VOCAB_EXTRA_BATCH_INVALID`。新ID表示显式开始下一批，有未完成批时恢复原批并保存请求别名；旧ID重放始终返回原批。省略ID只允许首批/恢复，完成后停止。extra 的 question/done data 可带 `extraBatch:{id,target,required,completed,completedAt}`，不返回词表、定位或正确答案。`today.extraBatchSize` 为当前计划设置，`today.extraBatch` 优先返回跨日未完成批，否则返回当日最近批次。批次按不同词计数，待答复用与签发同计划日版本事务保存，跨日作答对批次和当日增量同次保存。

- **计划不自动结束**：选词器扫描发现范围内全部单词都已有卡时，计划保持 Active，不写 PlanChange，只按当前范围词数
  刷新 `total_words`（计划 `version+1`）；之后每天只有范围内到期复习，学生追加范围后继续学新词。
- **判分与并发**：错/不认识 → Again；对且实际用时（客户端上报与服务端 issuedAt→answeredAt
  取较大值）超过选择题 `SlowAnswerMs`（填字母用 `FillLettersSlowAnswerMs`）→ Hard；否则 Good。attempt 与 issued_question 一对一
  （主键兜底）：并发重复提交第二次整体失败后重读首次结果，卡只更新一次；过期（410）不判分。
- **Unavailable targets**: only 404 `QUESTION_TARGET_NOT_FOUND` and 422 `QUESTION_SOURCE_UNAVAILABLE` or
  `QUESTION_UNAVAILABLE` (with `success:false`) mean the target is unavailable. A unit-scoped request then
  retries once without `unitId` using the same target and mode. Student skips unavailable meanings and
  fills open new-word slots as described [below](#family-notebook-additions). Every
  other answer (a bare 404 from a Lexarbor without the route, a status/code mismatch, an unknown code, 400,
  401/403, 429, 5xx, an invalid envelope or response, a timeout or network failure) is 503
  `VOCAB_CATALOG_UNAVAILABLE` with no learning change and no skip; cancellation propagates. Reviews send no
  `unitId` (the card may span books) and reuse the complete bookId/wordId/meaningId of the student's latest
  issued question for that card, not the current plan's book. Catalog requests always send
  `sameEntryKind=true`; Lexarbor treats unclassified entries as words.
- **Question type**: new and extra-set words are always EnglishToChinese; reviews of cards not yet in the FSRS Review
  state are EnglishToChinese unless no choice question exists; other reviews get the type Lexarbor chose (see "Question generation" above).
- **PlanDay 归属**：作答按请求 `localDate` 归属（跨时区/跨零点）；`completedAt` 一旦写入不撤销，
  后续进度仍可计入同日但完成时刻不变。作答路径生成当日行时若词库不可用，退化为空复习快照
  （已发出的题仍可判分；该日范围内复习要求因此缺失，属已知边界）；`today`/`next` 首次生成
  失败则直接 503 且不落任何行。
- **性能取舍**：每次选词从范围头扫描词库分页（跳过已有卡/在途词），扫描在第一个可学单词处
  停止；一个单词的全部词义一次签发后由待答队列复用，词库扫描次数 ≈ 当日学到的单词数。

## 配置

| 键 | 默认 | 说明 |
|---|---|---|
| `VocabularyLearning:SlowAnswerMs` | 8000 | 答对但用时超过该毫秒数评 Hard |
| `VocabularyLearning:FillLettersSlowAnswerMs` | 15000 | Correct fill-in-letters answers above this duration receive Hard; must be strictly positive |
| `VocabularyLearning:QuestionExpiryMinutes` | 30 | 题目有效期（分钟），过期作答 410 |

与 `VocabularyLearning:Fsrs` 相同模式：启动时校验，非法值使启动失败，错误只引用对应配置键。

## 能力边界

The four question types support issuance, safe projection, judging, pronunciation and attempt statistics in Student and the portals.
易错词与统计见 [ErrorProne](./ErrorProne.md)，词汇量概览见 [Overview](./Overview.md)。
听音题型和 FSRS 参数优化器仍不包含。无进行中计划的到期复习使用独立入口，见
[FreeReview](./FreeReview.md)，不生成计划日。实际部署与手机验收由
[IKMCXG](https://gitee.com/philfanzhou/Ruoyu.Study/issues/IKMCXG) 跟踪。

## 数据库依赖

- 表 [vocab_plan_day](../../database/tables/vocab_plan_day.md)、
  [vocab_issued_question](../../database/tables/vocab_issued_question.md)、
  [vocab_attempt](../../database/tables/vocab_attempt.md)
  （迁移 `20261011020000_AddVocabularyLearningDaily`，`DatabaseInitializer` 双轨幂等建表）。
- 三张表均随学生级联删除（issued_question 直挂 `student_profile`；plan_day/attempt 经
  plan/question 链式级联）。

## 验证入口

当前网关的建档和路由转发验证见 [LearningGatewayPostgresTests](../../../src/Tests/LearningGatewayPostgresTests.cs)。测出题、判分或进度时还需核对 Lexarbor 返回的业务结果。

以下旧测试类名仅用于追溯迁出前的验证记录。

- 领域行为（InMemory）：`Tests/Vocabulary/VocabularyLearningServiceTests.cs`
  （场景：学完当日新词完成/范围内复习要求/范围外到期词、多词义计 1 词、跨书同键、
  再学一组、范围学完仍 Active + total_words 刷新、新词不足当日目标即打卡、无任务日不打卡与追加范围后打卡、
  新词学完只复习即打卡、多书段顺序与出题书、判分映射、重复提交、过期、单元重试、
  跳过、词库故障不改状态、本地日期归属）。
- FillLetters: `Tests/VocabularyFillLettersAnswerPostgresTests.cs` covers real PostgreSQL/HTTP projection, scalar judging, invalid-input no-write fingerprints, concurrency and both save boundaries; `Tests/Vocabulary/VocabularyLearningOptionsTests.cs` covers startup validation.
- Issuance: `Tests/Vocabulary/VocabularyQuestionIssuanceTests.cs` uses real PostgreSQL and controlled Lexarbor HTTP for the exact review-mode request, saving each provider type as received, pending reuse and judging without another request, no-write provider failures, invalid responses and cancellation, and pre-upgrade questions that survive repeated startup and are judged while Lexarbor is down. Request modes for new, extra, daily review and fill reviews are covered in `VocabularyLearningServiceTests`; `VocabularyLearningServiceTests.Spelling.cs` covers choice-only reviews before graduation, the review-mode fallback, and keeping one word out of review and new learning on the same day, and `ReviewOfACardStillLearningAsksForAChoiceQuestion` checks the new-mode request over real HTTP.
- HTTP 契约（Kestrel）：`Tests/Vocabulary/VocabularyLearningHttpEndpointTests.cs`
  （出题响应不含对错字段的序列化断言、参数校验、404/409/410/503 信封）。
- Lexarbor client and adapter (fake HTTP): `Tests/Vocabulary/LexarborQuestionClientTests.cs` covers the
  exact catalog request, every current response shape, the business codes that may skip a target, every
  other status or code, contract violations, timeouts, cancellation and an unconfigured catalog, without
  leaking response bodies, and that a pending submission target is never sent to Lexarbor; it also covers the
  IKKT3Y scope order.
- Notebook sources and paused cards: `Tests/Vocabulary/VocabularyNotebookServiceTests.cs` (see
  [Notebook](./Notebook.md#验证)).
- PostgreSQL：`Tests/VocabularyDailyPostgresTests.cs`（并发作答只评分一次、并发生成单行、
  级联删除）、`Tests/VocabularyDailyMigrationPostgresTests.cs`（迁移三形态 + Down 只删新表）。
- 需要环境变量 `STUDENT_SCAN_TEST_CONNECTION`（与其他 Student PostgreSQL 套件相同的专用
  PG15 管理员连接串）。
- 真实镜像冒烟：`ghcr.io/philfanzhou/lexarbor` 须含 #239/#240（`edge` 或 ≥0.1.2 版本镜像；
  `latest`/`0.1.1` 不含），完成一天学习与一次复习的端到端核对。

## Family notebook additions

When creating a day roster or extra batch, Student follows [ADR-0032](https://gitee.com/philfanzhou/Ruoyu.Study/blob/ee58b013057858e9e17b4073be5131fdecebc046/docs/adr/0032-vocabulary-notebook-word-family.md) for the ordering of manual notebook words, family-only words and Plan Scope. It counts eligible words for the family limit. The daily roster and extra batch use their saved
assignments and issue one word at a time. When Lexarbor reports a selected meaning unavailable,
Student records the failed catalog location for that day. A word with an issuable or already learned
meaning keeps its slot. When every meaning in a selected slot is unavailable, Student looks for the
next eligible word in the same source order, within the group and family limits and outside both
review groups. Catalog failures leave the saved requirements and assignments intact. Issued
questions, answered progress and completed check-ins keep their snapshots.

The Student gateway forwards the new `extra-review` mode. The provider advertises `extraReviewBatchSize` and `extraReviewBatch` on Today. Review batch issuance returns `extraBatch` metadata and Review questions. The previous `extra` protocol retains its new-word batches.
