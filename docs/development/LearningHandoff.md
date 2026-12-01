# Vocabulary learning handoff

This is the upgrade procedure for the historical mixed-routing release of Student at commit `7ae1659d`. Complete retirement using that version before upgrading to the gateway-only release. For fresh installations, use [Student deployment](Deployment.md#lexarbor-business-api-keys).

Run the [operator tools](../../script/ops/learning/) from this repository root with Python 3 and psycopg 3. The [isolated rehearsal](../../tests/integration/scripts/learning-handoff-rehearsal.py) exercises the historical mixed-routing build and its matching Lexarbor service.


Deploy the Lexarbor version implementing learner schema v2 and the `learning` scope. Deploy this Student gateway on **every** writer and reader before moving a learner. Finish in-flight old-version requests, suspend direct SQL writers and legacy consolidation jobs, and verify the target, source, catalog, key material and historical backups can be restored. Keep normal student and teacher traffic on Student. Deployment alone keeps all existing routes local.

## Prepare

1. Issue a learning-scoped business key in Lexarbor to a stable caller ID. Supply its secret to Student as `Lexarbor:Learning:ApiKey` and configure `Lexarbor:BaseUrl` over HTTPS. Existing Portal authentication and authorization still apply. Rotate using the same caller ID.
2. On Lexarbor, configure its own reachable `Lexarbor:BaseUrl`, catalog and integration keys, original submission caller, supplement book, FSRS, learning thresholds and photo recognition settings to match Student. Retain the existing catalog IDs, books, audio and submissions database. Exercise catalog reads, new question generation and all enabled integrations using a synthetic learner.
3. Get the caller's `storeId` with authenticated `GET /learning/v1/storage`. Supply source and target libpq connections in `RUOYU_LEARNING_SOURCE_DSN` and `LEXARBOR_LEARNING_TARGET_DSN` through the operator secret store. The tool uses Python 3 and psycopg 3. Source tables are in `public`. The target database must match the authenticated store ID. The operator needs table read/write access to both learning stores and read access to Student profiles.
4. Inventory current rows, all previous backup sets, and any exports from earlier vocabulary plan and Homework consolidations. Identify which dates and stores each covers. Use original restored data to resolve incompatible layouts or unattributable rows. Keep every original backup. Record any date range for which evidence cannot be found.

## Transfer and verify

Run these commands from the repository root with the caller, store UUID and pilot learner supplied by the operator.

```bash
tool=script/ops/learning/transfer.py
binding=(--caller "$LEARNING_CALLER" --store-id "$LEARNING_STORE_ID")
python3 "$tool" preflight "${binding[@]}"
python3 "$tool" inventory "${binding[@]}"
python3 "$tool" migrate "${binding[@]}" --student "$STUDENT_ID"
python3 "$tool" verify "${binding[@]}" --student "$STUDENT_ID"
```

The preflight validates the vocabulary relation set, columns, types, primary keys, ownership and initial review-ID allocation. The handoff compares SHA-256 over each learner's ordered PostgreSQL rows, including nulls and every JSON column. It retains original IDs and absolute timestamps and checks the inactive copy before replacing it. The target allocates new review IDs from 2^62. Per-student copies use bounded memory. Inventory and ownership scans can read large tables, so measure their duration on a restored copy.

Save the `inventory` JSON as aggregate evidence. During a quiet pilot window, `inventory --student "$STUDENT_ID"` reports a row count and SHA-256 for every table in both snapshots without exposing the underlying records.

Verify the pilot's existing plan, today's assignments, saved question, calendar, notebook and teacher statistics. Submit and retry an answer, check the resulting due date and rehearse rollback on the restored databases. The separate `verify` command compares current snapshots. After new activity, the authoritative and frozen copies will legitimately differ. The cutover itself verifies the complete copy while the learner's requests are fenced.

Move more individual UUIDs, or run `migrate --all` with the same binding. Use `enroll-new` to route newly created profiles to Lexarbor, then rerun `migrate --all` to catch students created during the initial scan. Enrollment on first access is idempotent. Check `learning_destination` for empty pending fields, route totals against `student_profile`, and `learning_delete_outbox` for outstanding removals. Keep the former store and backups through the rollback period.

## Evidence from retired schemas

Restore each distinct original backup to a separate database. Give its immutable snapshot a UUID, set `LEARNING_BACKUP_DSN` to that restored database and retain the target DSN and binding above. Use `--kind student` for original vocabulary tables and `--kind homework` for retired VocabularyPlan homework and its detail, submission, annotation and log rows. Run for each affected enrolled learner or use `--all-enrolled`.

```bash
python3 script/ops/learning/archive.py "${binding[@]}" --kind homework \
  --snapshot-id "$BACKUP_SNAPSHOT_ID" --student "$STUDENT_ID"
```

The backup is opened in a read-only repeatable snapshot. Lexarbor records column names, types, complete JSON row values, duplicates and per-table counts and hashes. The importer verifies the stored evidence and rejects a different payload under the same snapshot UUID. Evidence remains in Lexarbor across routing reversals and is available to authorized database auditors. Audit-only rows never alter a current due date or create a new check-in. No migration can recover a deleted fact absent from every surviving source.

## Interruption and rollback

Inspect the pending fields in `learning_destination`, verify both configured database identities and run `resume` with the same binding. Other learners can continue during a student's copy. A pending learner waits during an active transfer and receives a retryable failure after an interrupted one. The gateway fails closed if a remote store is unavailable or its generation is stale. Retrying after recovery preserves the original question ID.

Use `rollback --student "$STUDENT_ID"` to bring back the latest verified state, including answers written after cutover. For a wider rollback, use `enroll-local`, then `rollback --all`; complete these operations before rolling back gateway binaries. Preserve both stores on a hash, ownership or integrity conflict and reconcile with originals before retrying. After a database restore, verify the matching source, destination, store ID and generation before reopening traffic. Follow the [release and deployment policy](https://gitee.com/philfanzhou/Ruoyu.Study/blob/ee58b013057858e9e17b4073be5131fdecebc046/docs/release-and-deployment.md) for environment-specific recovery.

## Retire the inactive Student tables

After the rollback window, deploy a retirement-aware Student gateway on every instance. Take and verify protected backups of both databases. Compare the student and teacher APIs immediately before and after retirement. With the same authenticated store binding, run:

```bash
python3 script/ops/learning/transfer.py retire-local "${binding[@]}" --all
```

This operation briefly locks learning requests. It requires automatic remote enrollment, every existing student routed remotely, matching store and generation, and an empty deletion outbox. It verifies the frozen source fingerprints, checks every original primary key and owner on Lexarbor, and compares every column of the original attempts, reviews, plan changes and legacy archive rows. Later revisions to current learning state and new rows on Lexarbor are expected. A missing original key requires independent reconciliation. Any failed check rolls back the operation.

Student drops exactly the ten local vocabulary tables with restricted dependency handling. The transaction records retirement in `learning_history_retirement` and constrains future routing to Lexarbor. The gateway continues to provision and delete learners. Startup skips vocabulary table repair and teacher requests use Lexarbor. Restart Student and verify that no public `vocab_` tables reappear.

Retirement closes the ordinary per-student rollback path. To reverse it, fence traffic, rehearse recovery on isolated restores, recover the frozen vocabulary tables and their sequences from the pre-retirement Student backup, and reconcile any learner creations or deletions since that backup. Remove the retirement marker and both retirement check constraints only after reconciling the restored rows and bindings. Use the existing handoff rollback against the **current** Lexarbor state before resuming local writes. An application downgrade alone can recreate empty tables and lose routing guarantees.
