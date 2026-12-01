# VocabularyWordList — Mastered and due word lists

The lists behind the staff-facing counts: which words a Student has mastered, and which meanings are due for review now. State rules come from [ADR-0019](https://gitee.com/philfanzhou/Ruoyu.Study/blob/ee58b013057858e9e17b4073be5131fdecebc046/docs/adr/0019-vocabulary-learning-context.md) and terms from [Vocabulary Learning](https://gitee.com/philfanzhou/Ruoyu.Study/blob/ee58b013057858e9e17b4073be5131fdecebc046/docs/contexts/vocabulary-learning/CONTEXT.md). The endpoint is read-only: it creates no plan day, grades nothing and does not call Lexarbor.

## Internal HTTP contract

`GET /api/vocabulary/students/{studentId}/words?view=mastered|due&q=&page=1&size=20`

The trusted internal boundary is the same as [Overview](./Overview.md) and [ErrorProne](./ErrorProne.md): Student checks no JWT, so a Portal must verify that the student belongs to the caller before injecting the ID. The Teacher Portal consumes it through [teacher word lists](https://gitee.com/philfanzhou/Ruoyu.Study/blob/ee58b013057858e9e17b4073be5131fdecebc046/src/teacher_portal/docs/modules/Vocabulary/TeacherVocabularyWords.md).

| Parameter | Rule |
|---|---|
| `view` | Required, exactly once: `mastered` or `due` (lower case) |
| `q` | Optional, at most once. Trimmed; blank means no filter; at most 50 characters. Case-insensitive substring of the opaque word key (Lexarbor `normalizedWord`) |
| `page` / `size` | Same rules as ErrorProne: page ≥ 1, size 1..100, offset representable as Int32; defaults 1 and 20 |

Success is `{success:true,data:...}`:

| Field | Meaning |
|---|---|
| `studentId`, `requestNow` | Requested student and the single UTC request instant |
| `view`, `query`, `page`, `size` | Echo of the request; `query` is the trimmed filter or null |
| `total` | Items matching the view and filter |
| `counts.mastered` / `counts.due` | Unfiltered totals of both views at the same snapshot |
| `items[]` | `wordKey`, `word`, `snapshotIncomplete`, `meanings[]` |
| `meanings[]` | `meaningKey`, `meaning`, `snapshotIncomplete`, `stage` (`learning`/`familiar`/`mastered`), `dueAt`, `reps`, `lapses`, `firstLearnedAt`, `lastReviewedAt`, and `latestLinkedQuestionType` when the latest snapshot is `FormChoice`, `RelationChoice` or `FormFill` |

### Views

- **mastered**: one item per word with at least one Mastered meaning — the same rule as Overview `vocabularySize`, so `counts.mastered` equals that number. Each item lists every learned meaning of the word, mastered meanings first, so a word can show another meaning still being learned. Items are ordered by the latest review of their mastered meanings (newest first), then word key.
- **due**: one item per memory card with `dueAt <= requestNow` — the same rule as Overview `dueReviews`, so `counts.due` equals that number. Each item has exactly one meaning. Items are ordered by `dueAt` (most overdue first), then word and meaning key.

Stages use the configured Fsrs thresholds (`VocabularyLearning:Fsrs`). There is no stored "mastered at" time, so the list reports first learned, last reviewed and next due instead.

### Display text

Cards store only opaque keys. Word and meaning text come from the latest issued question of each card on the page, with the same mapping and fallback as ErrorProne: a missing or damaged snapshot falls back to the key and sets `snapshotIncomplete`. The word of an item comes from any meaning with a complete snapshot. Question, option, book and answer identifiers are never returned.

| HTTP / code | Case |
|---|---|
| 400 / `VOCAB_STUDENT_ID_INVALID` | Invalid or empty GUID |
| 400 / `VOCAB_WORD_VIEW_INVALID` | Missing, repeated or unknown view |
| 400 / `VOCAB_WORD_QUERY_INVALID` | Repeated or over-long search text |
| 400 / `VOCAB_PAGING_INVALID` | Invalid paging |
| 404 / `VOCAB_STUDENT_NOT_FOUND` | Student does not exist |
| 500 / `VOCAB_STATISTICS_UNAVAILABLE` | Query failed; fixed message without SQL or exception text |

Invalid input never opens a database transaction. Request cancellation reaches the SQL reads and is not turned into a success or ordinary failure.

## Consistency and implementation

One explicit `REPEATABLE READ READ ONLY` transaction covers the student check, one projection of all the student's cards (keys, stability, due, reps, lapses, first learned, last reviewed) and, for a non-empty page, one batched read of the latest question snapshots by exact card key. Filtering, grouping, ordering and paging happen in memory; an empty page skips the snapshot read. Every exit rolls back; there is no SaveChanges, migration or new dependency. Removing the endpoint is a complete rollback.

## Verification

- `Tests/Vocabulary/VocabularyWordListServiceTests.cs`: grouping and counts, ordering, search, paging and snapshot reads, display fallback, thresholds, invalid input.
- `Tests/Vocabulary/VocabularyWordListHttpEndpointTests.cs`: loopback Kestrel, input validation without opening the database, explicit fields, fixed errors and cancellation.
- `Tests/VocabularyWordListPostgresTests.cs`: dedicated PG15 via `STUDENT_SCAN_TEST_CONNECTION`; cross-student isolation, latest snapshot before the request instant, zero-write fingerprint.
- Timing: `ColdAndFiveWarmCompleteHttpWith5000Cards15000QuestionsStayUnder500ms` seeds 5000 cards (3000 mastered, 1500 due) and 15000 questions, then sends six complete loopback HTTP requests with no warmup (both views, a later page, a 100-item page and a search). Each must stay under 500ms with exactly 4 SQL commands (3 SELECT) and write nothing. It runs as its own process in the [pre-commit Student timing groups](https://gitee.com/philfanzhou/Ruoyu.Study/blob/ee58b013057858e9e17b4073be5131fdecebc046/tests/integration/docs/pre-commit-check.md#student-http-性能进程边界). This is a controlled local measurement, not a production SLO.

```bash
cd src/services/ruoyu.student/src
dotnet build Ruoyu.Study.Student.sln --configuration Release
dotnet test Tests/Ruoyu.Study.Student.Domain.Tests.csproj --configuration Release --no-build --filter FullyQualifiedName~VocabularyWordList
```
