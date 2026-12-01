# Legacy vocabulary-plan consolidation

This is an explicit maintenance operation approved by the owner, not application startup behavior. Keep existing Active settings. For a student with only Completed/Ended settings, copy the latest settings into one new Active routine. Students with neither are untouched.

Before deleting retired settings, preserve calendar intervals, reactivation gaps, original checked-in dates/times and source/destination identities in [vocab_plan_legacy_history](../../database/tables/vocab_plan_legacy_history.md). Check-in reads combine these facts with current plans/days in the same read-only snapshot. Historical completion is never judged again using current requirements. Current routine creation/start dates stay unchanged, preserving gaps and the calendar's first date.

Current-plan statistics also union archived completion dates for that student, including dates before the current routine was created. Dates are counted once and future dates are excluded. Existing elapsed-day and learning/provenance calculations remain unchanged.

The [Student maintenance SQL](https://gitee.com/philfanzhou/Ruoyu.Study/blob/ee58b013057858e9e17b4073be5131fdecebc046/script/ops/consolidate-vocabulary-plans.sql) reparents issued questions without changing IDs or answers, moves historical day rows and merges same-date completion. It preserves original first-learning origins, memory states, due dates and review logs. Old configuration changes are removed after backup; minimal historical facts and the operational manifest remain. Current settings and learning facts are fingerprinted and checked unchanged. Conflicting nonzero progress/frozen lists, current-day legacy progress or unexpired old questions abort for review. Repeating completed consolidation is a no-op.

Coordinate any maintenance of legacy Homework references with the Exercita database owner. The Student consolidation applies only to the Student database.

Stop Student writers, back up the database and rehearse the SQL on an isolated restore. Verify check-in responses, current settings, learning counts, fingerprints and source mappings before restoring traffic. Coordinate recovery points with Exercita if the same operation involves both databases.

`VocabularyConsolidationPostgresTests` covers current/old-only cases, same-day completion, calendar gaps, origin/question preservation, repeatability, rollback and guarded downgrade. Production restores add full-data and HTTP evidence. Build/test Student Release with dedicated PostgreSQL and run documentation checks.
