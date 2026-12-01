# vocab_plan_legacy_history

Minimal calendar/origin facts preserved after an explicitly approved consolidation of obsolete plan settings. This SQL-managed table does not contain runnable settings, books, word limits or control permissions.

| Column | Type | Meaning |
|---|---|---|
| source_plan_id | uuid, primary key | Original retired plan identity; also resolves memory-card first-learning origins |
| student_id | uuid, student cascade FK | Owner of the historical facts |
| target_plan_id | uuid | Consolidation destination identity; an audit value rather than a live foreign key |
| status | smallint, 2 or 3 | Original Completed/Ended coverage semantics |
| started_at / ended_at | timestamptz | Original plan creation/final-update instants |
| completed_at / reactivated_at | nullable timestamptz pair | Original reactivation gap, when present |
| completed_days | jsonb array | Original `{date, completedAt}` facts, retaining saved dates and completion instants |
| migrated_at | timestamptz | Maintenance timestamp |

Historical identities remain meaningful after later consolidations. Student deletion removes the facts. Check-in reads combine current plans and these original intervals, unioning completed dates. Memory-card first-learning identities and FSRS values are not rewritten.

`20261028010000_AddVocabularyLegacyHistory` and startup create the schema only; they never delete business data. Down refuses while history exists. See [consolidation](../../modules/VocabularyLearning/Consolidation.md).
