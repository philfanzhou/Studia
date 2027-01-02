# Notebook — 学生生词本

> 决策与业务规则见 [ADR-0027](https://gitee.com/philfanzhou/Ruoyu.Study/blob/ee58b013057858e9e17b4073be5131fdecebc046/docs/adr/0027-vocabulary-notebook-and-lexarbor-submissions.md)；术语见
> [Vocabulary Learning CONTEXT](https://gitee.com/philfanzhou/Ruoyu.Study/blob/ee58b013057858e9e17b4073be5131fdecebc046/docs/contexts/vocabulary-learning/CONTEXT.md)（Vocabulary Notebook、Notebook Item、
> Meaning Submission、Supplementary Book）。本文只记录 Student 的接口、数据与集成契约。

## Student notebook reads after the learning migration

Under [ADR-0033](https://gitee.com/philfanzhou/Ruoyu.Study/blob/ee58b013057858e9e17b4073be5131fdecebc046/docs/adr/0033-lexarbor-learner-handoff.md), Lexarbor owns notebook data, review synchronization and query execution. Student forwards each authorized learner path under `/api/vocabulary/students/{studentId}/notebook` to the same path under `/learning/v1`, using the existing learning caller and store binding.

| Route suffix | Provider response |
|---|---|
| `GET /summary` | `words, meanings, teacher, recent, rejected`. Recent covers today and the six preceding Beijing calendar dates. |
| `GET /query` | `total, page, pageSize, items`. The provider intersects filters, orders by addition time descending and ID ascending, and clamps the requested page. Each item retains review details, learned state and family sources. |
| `POST /membership` | `included` contains exact, non-rejected pairs present in the request. |

Deploy a Lexarbor release implementing [Lexarbor #466](https://github.com/philfanzhou/Lexarbor/issues/466) before enabling this portal version. The full-list endpoint remains available for existing callers.

## HTTP 接口

受信任内部调用（ADR-0002/ADR-0019）：studentId 与 actor 由 Portal 在请求边界校验后注入。

| 方法与路由 | 说明 |
|---|---|
| `GET /api/vocabulary/notebook/search?keyword=` | 转发 Lexarbor `GET /integration/vocabulary/search`；`keyword` 1–100 字符。返回 `items`：`wordId, word, wordKey, phoneticUk, phoneticUs, bookId, bookName, meaningId, partOfSpeech, meaning, meaningKey` |
| `GET /api/vocabulary/students/{studentId}/notebook` | 先尽力同步审核结果，再返回全部条目（最近加入在前）：`id, wordKey, meaningKey, word, partOfSpeech, meaning, status, reviewComment, original, addedBy(student/teacher), addedByTeacherId, addedAt, learned`, plus `familySources: [{word,relationType,direction}]`. `status` is `ready`, `pending` or `rejected`. `reviewComment` is Lexarbor's reason on a rejected item, or its note on a revised item, and `null` otherwise, or when none was given. `original` is `{word, partOfSpeech, meaning}` as entered on a ready item that review approved with changed text (see [Revised items](#revised-items)), and `null` on every other item |
| `POST /api/vocabulary/students/{studentId}/notebook/items` | `{actor, word, meaningId}` 引用已有释义（`word` 为搜索用拼写，服务端用它重新搜索并核对 `meaningId`）；`{actor, word, partOfSpeech?, meaning}` 提交投稿。返回条目 |
| `POST /api/vocabulary/students/{studentId}/notebook/items/{itemId}/remove` | `{actor}`；学生不能移除教师加入的条目 |
| `POST /api/vocabulary/students/{studentId}/notebook/items/{itemId}/resubmit` | `{actor, word, partOfSpeech?, meaning}`: edits a rejected item and submits it to Lexarbor again (see [Resubmitting a rejected item](#resubmitting-a-rejected-item)). Returns the stored item |
| `POST /api/vocabulary/students/{studentId}/notebook/photo` | 上传一张图片，返回候选词预览。预览不会自动加入生词本，详见[拍照导入](#photo-import)。 |

`actor` 为 `{"type":"student"}` 或 `{"type":"teacher","teacherId":"…"}`。错误：400 `VOCAB_NOTEBOOK_INVALID`（空或超长：单词 100、释义 500、词性 32）/ `VOCAB_NOTEBOOK_ACTOR_INVALID`；403 `VOCAB_NOTEBOOK_REMOVE_FORBIDDEN`；404 `VOCAB_STUDENT_NOT_FOUND` / `VOCAB_NOTEBOOK_ITEM_NOT_FOUND` / `VOCAB_NOTEBOOK_MEANING_NOT_FOUND`（引用的释义已不在启用词书中）；409 `VOCAB_NOTEBOOK_ITEM_NOT_REJECTED` (resubmit only: the item is not rejected, or stopped being rejected while the request ran)；503 `VOCAB_CATALOG_UNAVAILABLE`（Lexarbor 不可用或未启用集成，状态不变）。The photo route also answers 400 `VOCAB_PHOTO_INVALID` (no single `file` part, not a JPEG or PNG by signature, empty, over 20 MB, or refused by StructaDoc) and 503 `VOCAB_PHOTO_IMPORT_UNAVAILABLE` (photo import off, or StructaDoc unavailable, timed out or answering outside its contract).

## 条目与合并

条目按 `(student_id, word_key, meaning_key)` 唯一，与记忆卡同键：引用已有释义时键取 Lexarbor 的 `wordKey`/`meaningKey`，投稿取投稿返回的同名键。同键再次加入不新增条目：教师加入覆盖学生加入（之后学生不能移除）；保留最早加入时间。Status ranks ready > pending > rejected: an incoming item of a higher rank replaces the existing status, location or submission ID and snapshot, and clears the review comment. So adding the catalog meaning, or submitting the same text again (Lexarbor answers with a new pending submission), replaces a rejected item. A lower or equal rank keeps the existing location. An incoming item carrying a revised mark (`original` and the note) replaces the existing mark and note at any rank; an incoming item without a mark never clears one. 移除只删条目，不动记忆卡、复习和 Lexarbor 内容；the removal rule is the same for rejected items.

## Resubmitting a rejected item

- Validation is the same as for a new submission (word 1–100, meaning 1–500, part of speech up to 32 characters after trimming). The item is looked up by `(studentId, itemId)`. A missing item, or another student's item, answers 404 `VOCAB_NOTEBOOK_ITEM_NOT_FOUND`. An item that is not rejected answers 409 `VOCAB_NOTEBOOK_ITEM_NOT_REJECTED`, and Lexarbor is not called.
- Either actor may resubmit any rejected item, whoever added it. The actor only has to be valid. The item keeps `addedBy`, `addedByTeacherId` and `addedAt`.
- The text, changed or not, goes to Lexarbor `POST /integration/meaning-submissions`. Lexarbor answers a new pending submission for a definition it rejected before, or an equivalent pending or kept-approved submission. The item becomes pending with that submission ID, or ready at the approved location when Lexarbor approves at once. The review comment is cleared.
- Same key: the row is updated in place and keeps its ID. Changed key: the rejected row is removed and the item for the new key is merged by the rules above (ready > pending > rejected, teacher precedence, earliest `addedAt`). Both happen in one save.
- Failures leave the state unchanged:
  - Lexarbor unavailable, or an unexpected rejected answer: 503 `VOCAB_CATALOG_UNAVAILABLE`.
  - Lost race: 409 `VOCAB_NOTEBOOK_ITEM_NOT_REJECTED`, and the winner's committed state stays as it is.
- How the race is detected:
  - Lexarbor is called first, outside any transaction.
  - The item is then read again and written in one REPEATABLE READ transaction.
  - The request loses if the item is gone, is no longer rejected, or now has another submission ID.
  - It also loses if its update or delete hits a row changed concurrently (serialization failure), or if its insert hits a key added concurrently (unique violation).
  - An extra pending Lexarbor submission made by a losing request is acceptable, because Lexarbor holds no student identity.
- Only that student's row changes. Another student's item that shared the rejected submission keeps its submission ID, status and reason, because sync only looks up pending items.

## 审核结果同步

读取生词本和安排当日新词时，Student 对待审条目批量调用 Lexarbor `POST /integration/meaning-submissions/lookup`（每批 100 个）：

| 投稿结果 | 条目 |
|---|---|
| 仍待审 / 查不到 | 不变 |
| 通过且未改字（`definitionKept`） | 改为 Ready，指向补充词书里的释义，键不变；从此作为新词学习，已有的卡恢复安排复习 |
| 通过但改了单词或释义 | 改指新键并合并到同键条目；旧卡保留为历史，不再出题. With `definitionKept = false` the ready item is also marked revised (see below) |
| Rejected | The item becomes `rejected` and keeps its submission ID, snapshot, adder and `addedAt`; `updatedAt` changes. `reviewComment` (Lexarbor's optional reason) is stored trimmed: empty becomes null, and anything longer than 500 characters is cut to 500. A Lexarbor version without the field gives null. A rejected item is not looked up again, and its memory card and attempts stay as history |

查询失败只记录告警并沿用现有快照，不影响读取和背单词。When several students' items share one submission, each item is synchronized on its own student's reads, so all of them become rejected.

## Revised items

- A submission approved with `definitionKept = false` gives a ready item that stores the pending item's snapshot (word, part of speech and meaning as entered) as `original`, and Lexarbor's `reviewComment` as the note. The note is trimmed like a rejection reason: empty becomes null, and anything longer than 500 characters is cut to 500. A Lexarbor version without the field gives null.
- Lexarbor sets `definitionKept = false` for every revision, even one that only changed the part of speech or phonetics, so the mark follows the flag rather than comparing the text. When the key does not change, the item keeps its ID.
- An approval with `definitionKept = true` has no mark and no note, even if Lexarbor sends a note.
- Merging: when the corrected key lands on an item the student already has, that item takes the incoming mark and note (the latest review result for that key wins). Adding the same catalog meaning again, a new submission for the key, or a resubmission carries no mark and leaves an existing mark unchanged. The mark stays until the item is removed; the removal rule is unchanged.
- Learning is unchanged: the card for the entered text stays as history, and the corrected meaning is a new word.
- Only marks from sync are recorded. An immediate approval from `POST /integration/meaning-submissions` is an equivalent kept definition, so it has no mark. Items revised before this change have no mark, because what was entered was not stored.

## 新词来源与出题

[DailyLearning](./DailyLearning.md) 的今日学习组与继续学习批次先取生词本中尚无记忆卡的词义（按加入先后），再取 Plan Scope；计划总词数与学习进度只按 Plan Scope 计算。

Learning waits for approval ([ADR-0027](https://gitee.com/philfanzhou/Ruoyu.Study/blob/ee58b013057858e9e17b4073be5131fdecebc046/docs/adr/0027-vocabulary-notebook-and-lexarbor-submissions.md#learning-waits-for-approval)), for every way of adding:

- Only ready items are new-word sources. A pending item becomes a new word once sync makes it ready, at the approved catalog meaning (the corrected meaning when review changed the text). A submission Lexarbor approves at once is ready immediately. Rejected items are never learned.
- Student no longer calls Lexarbor `POST /integration/meaning-submissions/{id}/learning-question`; a pending word gets no questions and no pronunciation.
- Cards learned from a pending item before this rule saved questions with `bookId = "lexarbor-submission"` and `wordId = meaningId = 投稿 ID`. While the item at the card's key is pending, the card is paused: the daily review and fill groups leave it out and free review skips it (the pending keys are read after a best-effort sync). It is not changed, so its due date and history stay as they were.
- When such a card is up for a question, its target is resolved before generation: a ready item at the card's key gives the approved location, so the card continues and later questions are saved at that location; a pending or rejected item gives no question (a rejected item follows the rejection rule above). With no item at the key (the item was removed, or an approval with changed text moved it to a new key), Student looks the submission up through `POST /integration/meaning-submissions/lookup`: an approval whose result keeps the card's key continues at the approved location, anything else gives no question, and Lexarbor unavailable is 503 as for any question.
- A question already issued from a submission stays answerable.

## Photo import

[Studia 网关](../../../src/Service/LearningGateway.cs)转发 `notebook/photo` 请求。[Lexarbor 预览接口](https://github.com/philfanzhou/Lexarbor/blob/main/src/Lexarbor.Service/Learning/VocabularyNotebookEndpoints.cs)接收 multipart 字段 `file` 并返回候选词。确认后再通过普通添加接口写入生词本。验证时分别检查预览、确认和重新查询，不能用预览成功证明已经收录。

接入时核对[学习服务配置](../../development/Deployment.md#lexarbor-business-api-keys)。图片与诊断记录的保留方式见 [Lexarbor 拍照导入记录](https://github.com/philfanzhou/Lexarbor/blob/main/docs/api/LearnerProgress.md#photo-import-traces)。

**历史实现。** 以下识别流程和诊断方式适用于迁出前的 Student。

Decision: [ADR-0027 Photo import](https://gitee.com/philfanzhou/Ruoyu.Study/blob/ee58b013057858e9e17b4073be5131fdecebc046/docs/adr/0027-vocabulary-notebook-and-lexarbor-submissions.md#photo-import). The preview is one request. Confirmation uses the ordinary add route once per selected candidate with a complete meaning, applying the actor and merge rules above. Each add can succeed or fail independently.

1. **Input.** The photo is read into memory, checked (JPEG `FF D8 FF` or the PNG signature, 1 byte to 20 MB) and the student must exist; then it is passed on and dropped. Nothing about it is stored.
2. **Recognition.** StructaDoc `POST /api/v1/image/recognize` (StructaDoc ADR-0015, first in v0.1.14-rc.1): multipart with one `file` part, `Authorization: ApiKey <key>` for a client holding only `image:recognize`. Student reads `blocks[]` (`type`, `content`, `contentFormat` `plain`/`html`/`latex`, `lines[] {text, bbox}`); the frame fields are not used. 400/413/415 are `VOCAB_PHOTO_INVALID`; any other status, a transport failure, the budget (default 150 s) or a body outside that shape is `VOCAB_PHOTO_IMPORT_UNAVAILABLE`. A page without text is an empty preview, and the model is not called.
3. **Extract entries.** Student reads OCR lines in visual rows and HTML tables by row and cell. Explicit separators such as list numbers can distinguish entries on a single OCR line. The recognized spelling, optional part of speech and complete Chinese definition stay together, including punctuation. Distinct printed entries can carry different definitions for one spelling. An entry may have only a spelling.
4. **Exact lookup.** Student sends each distinct spelling once to Lexarbor `POST /api/vocabulary/meanings/lookup` with the `catalog` key, up to 100 spellings per request. Lexarbor returns meanings from enabled books. Options with the same `meaningKey` across books use the first catalog result.
5. **Answer.** `candidates[]` has entries `{word, recognized, partOfSpeech, meaning, state, meaningId, meanings[]}`.
   - `matched` preselects the only distinct catalog meaning by `meaningId` and uses its catalog spelling. Candidates with the same preselected ID appear once.
   - `choose` lets the user select among multiple catalog meanings or enter a new definition. `meaningId` is null.
   - `new` keeps the OCR spelling and complete printed definition, if present. `meaningId` is null and `meanings` is empty.
   - `meaning` is the OCR definition or an empty string for spelling-only entries. `recognized` is null and remains in the response for compatibility. `meanings[]` contains `{meaningId, word, wordKey, partOfSpeech, meaning, meaningKey, bookName}`.
6. **Failures and diagnostics.** StructaDoc errors return 503 `VOCAB_PHOTO_IMPORT_UNAVAILABLE`. A failed or malformed Lexarbor batch returns 503 `VOCAB_CATALOG_UNAVAILABLE` for the whole preview. Student logs counts for the OCR response, extracted entries and matches.

旧版配置见[迁出前的拍照导入指南](https://gitee.com/philfanzhou/Ruoyu.Study/blob/7ae1659d0fd4fbec94dfe33c36ce1b7b74d4fd92/src/services/ruoyu.student/docs/development/Deployment.md#photo-import)。

## Lexarbor integration identity

Notebook search, submission and status lookup use a `meaning-submissions` API key. The catalog key is separate. See [Student deployment](../../development/Deployment.md#lexarbor-business-api-keys) for credentials, migration and legacy support.

Set `Lexarbor:SupplementaryBookId` to exclude the submission supplement from the plan book list and reject it as a plan scope.

## 数据

表 [`vocab_notebook_item`](../../database/tables/vocab_notebook_item.md)（迁移 `20261101000000_AddVocabularyNotebook`，`DatabaseInitializer` 双轨幂等建表）。`20261103000000_AddVocabularyNotebookRejection` adds `review_comment` and the rejected status, and `20261103010000_AddVocabularyNotebookRevision` adds the original-text columns of revised items; startup convergence runs the same idempotent SQL. See [migrations](../../database/migrations.md) for rollback.

## 验证

当前网关验证见 [LearningGatewayPostgresTests](../../../src/Tests/LearningGatewayPostgresTests.cs)。以下为迁出前的测试记录。

- `VocabularyNotebookServiceTests`：引用、合并与教师接管、删除权限、审核结果三种同步、查询失败、校验，以及生词先于 Plan Scope 出新词。
  Learning waits for approval: pending items added by the student or a teacher are not new words for the learning group or the Extra Learning Batch and become the first new word after approval; a submission approved at once is a new word immediately; a card learned from a pending item is left out of the daily review groups and free review until approval, then continues at the approved meaning; a removed item's card continues only after an approval that kept its key; no request reaches Lexarbor with the submission book ID.
  Rejection: the kept item and its reason (trimmed, empty, cut to 500), no further lookups, a submission shared by two students, removal rights, the merge rank, and that a rejected item is never a new word while its card and attempts stay.
  Revised items: an approval with changed text marks the item with the entered text and the trimmed note (or none), a part-of-speech-only revision is marked too, and a kept approval is not; a corrected key landing on a ready, pending or rejected item takes the mark, unmarked merges keep it, and a later revision replaces it; the old card and attempts stay and the corrected meaning is a new word.
  Resubmission: unchanged text gives a new pending submission that is learned once approved; approved at once becomes ready; changed text moves to a new key or merges into an existing one by the rank; either actor, with the adder and `addedAt` kept; 404/409/400 without calling Lexarbor; 503 with no change; another student's shared rejection unchanged; an item made ready while Lexarbor answered stays ready.
- `VocabularyPhotoImportServiceTests`: matched, choose and new candidates with Lexarbor's meanings preferred (prefix matches excluded, an unknown ID needs a choice), split definitions, marked corrections, entries the model added dropped (absent word, large respelling, unprinted definition, repeats), tables, an empty page without a model call, bad input and an unknown student refused before recognition, and 503 for each unavailable port; nothing is written.
- `VocabularyPhotoImportAdapterTests`: the settings snapshot (off by default, every key checked when on), the StructaDoc request (one `file` part, `ApiKey` header, route) and answer, its failure mapping and malformed answers, no request when off; the model request (positioned lines, table HTML, no image), tolerant JSON reading, index matching, and an unreadable or failed answer as 503.
- `VocabularyPhotoImportHttpEndpointTests`: the preview route's answer shape, 400 before recognition, 404 for an unknown student and 503 with its code.
- `VocabularyNotebookHttpEndpointTests`: the GET contract through the real Lexarbor integration client, with and without `reviewComment`, and `original` with the note on revised approvals (`null` otherwise). The resubmit route: actor and text validation, 404 and 409 without calling Lexarbor, the forwarded text and the returned item, and 503 with no change.
- `VocabularyNotebookResubmitPostgresTests`: in-place and changed-key resubmissions commit on PostgreSQL; a resubmission that loses the same row to a concurrent write, or the new key to a concurrent insert, answers 409 with the winner's row intact and no duplicate.
- `VocabularyNotebookPostgresTests`：真实 PostgreSQL 上的 CHECK、唯一键与学生级联删除；`MigrationDiscoveryPostgresTests` 覆盖迁移链，模型快照由 `TextbookListeningPostgresTests` 校验。`VocabularyNotebookRejectionMigrationPostgresTests` covers the upgrade through EF and through startup alone, a stamped table missing the column, repeated startup, unchanged pending and ready rows, and Down (refused with rejected rows, succeeds without). `VocabularyNotebookRevisionMigrationPostgresTests` covers the same for the revision migration: upgrade through EF and startup alone, a stamped table missing the columns or still holding the previous review-comment check, repeated startup, unchanged ready, pending and rejected rows with no backfill, the new checks, and Down (refused with revised rows, succeeds without). `VocabularyNotebookPostgresTests` also round-trips a revised item.
- PostgreSQL suites need `STUDENT_SCAN_TEST_CONNECTION` pointing at a dedicated test instance; a skip is not a pass.

## Word-family expansion

Student uses the catalog key on Lexarbor's `GET /api/vocabulary/{wordId}/relations` and `POST /api/vocabulary/relations/lookup`. Source words use the latest issued catalog question for each eligible learned meaning, including different catalog word IDs with the same spelling. Student checks sources with usable catalog locations in batches of up to 100 word IDs, with up to four catalog requests in flight per search. Source search is case-insensitive. The list includes only sources with at least one selectable related meaning. `addableCount` counts distinct spellings with meanings that can be selected to add an item or link an existing item. Student computes `total` and paginates after filtering, sorted by last review descending and then by word key. A page beyond the end returns an empty `items` list and the filtered `total` so the caller can return to the last populated page.

The routes below are under `/api/vocabulary/students/{studentId}/word-family`. The two GETs receive `actor=student|teacher` and `teacherId` for a teacher. Portals authenticate and set the actor. A student can expand Familiar or Mastered words. A teacher can expand any learned word of a student they manage.

| Method and path | Payload |
| --- | --- |
| `GET /sources?q=&page=1&size=20` | `{page,size,total,items}`. Each item has `wordKey,word,lastReviewedAt,addableCount`. |
| `GET /candidates?wordKey=...` | `{wordKey,word,derivedWords,wordForms}`. The key is a query value so it can contain characters such as a slash. |
| `POST /items` | `{actor,sourceWordKey,items:[{relationId,meaningId}]}` with 1–20 selections. Returns a status for each selection. |

A candidate gives the relation ID, type, direction, usage note, spelling, meanings in enabled books, a suggested meaning when available and a status (`learned`, `in-notebook`, `addable`, or `unavailable`). Student matches the exact learned catalog reference against Lexarbor's confirmed meaning pairs. It preselects a meaning when exactly one selectable meaning matches. The matching-learned-meaning flag reports a confirmed match among selectable meanings. Word-level relations remain available for browsing and manual selection. The portals show an explicit meaning control for these relations, including when there is a single selectable meaning.

The add endpoint rechecks the source and Lexarbor relation before writing. It records `added` for a new item or `linked` for an existing one. Individual skips return `in-notebook`, `invalid-relation` or `invalid-meaning`. Multiple relations and different meanings of one spelling can be selected together. The item key remains `(student_id, word_key, meaning_key)`; each item holds unique relationships, with independent source and target catalog references. A new item returns `added`, a new or upgraded source on an existing item returns `linked`, and a repeated source returns `in-notebook`. Learned meanings may acquire sources without changing their memory cards. Family writes serialize per student, including concurrent requests that target the same key. A failed catalog request returns 503 `VOCAB_CATALOG_UNAVAILABLE`. An ineligible source returns 403 `VOCAB_FAMILY_SOURCE_FORBIDDEN`. Invalid requests return 400 `VOCAB_FAMILY_INVALID`.

Notebook responses include `familySources: [{word,relationType,direction}]` for all recorded relationships, including word-level provenance. The nullable `familySource` remains a single confirmed-source compatibility projection for older clients. The shared UI displays all sources as plain text and allows multiple rows with the same spelling to be selected. Student stores the relation ID, exact source reference and exact target location. A verified choice can attach a missing pair to an existing item and retains the selected catalog target on that source, preserving the existing item location. New daily rosters and extra batches apply the scheduling priority in [ADR-0032](https://gitee.com/philfanzhou/Ruoyu.Study/blob/ee58b013057858e9e17b4073be5131fdecebc046/docs/adr/0032-vocabulary-notebook-word-family.md).


### Multiple-source verification

`VocabularyNotebookSourcesPostgresTests` verifies automatic upgrade and stamped repair, repeat startup, unchanged legacy item fields and learning facts, guarded downgrade, batch and concurrent past-tense/past-participle additions, repeated selections, learned-card preservation, teacher ownership and cascade removal. `VocabularyNotebookFamilyPostgresTests` also verifies distinct meanings of the same spelling under concurrency. The built student and teacher browser check selects both `eased` relations together and verifies both labels on a single item.
