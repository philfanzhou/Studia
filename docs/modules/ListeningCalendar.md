# Textbook listening calendar

[ADR-0025](https://gitee.com/philfanzhou/Ruoyu.Study/blob/ee58b013057858e9e17b4073be5131fdecebc046/docs/adr/0025-server-learning-calendar.md) owns the calendar, per-pass content-time, effectiveness, strict ten-minute check-in and legacy exclusion decisions. Student owns listening data; Doctheca owns recordings. No vocabulary plan is needed.

## Internal HTTP contract

Portal callers authenticate and authorize the student; Student is restricted to trusted internal networking. All routes use `/api/textbook-audio` and `Cache-Control: no-store`. Existing catalog, media relay and legacy reporting are unchanged.

| Route | Contract |
|---|---|
| `PUT listening-passes/{id}?studentId=` | Canonical nonempty GUIDs. Exactly `visitId,documentId,scopeNodeId,nodeId,audioId,listenedMs,coveredMs,durationMs,completed`. All required. First request must be zero progress, false completed; success 204. |
| `GET listening-calendar?studentId=&month=yyyy-MM` | Optional month defaults to server Beijing month. Returns studentId, today, trackingFrom, month, goalMs and all days in that month. |
| `GET listening-days/{yyyy-MM-dd}?studentId=&page=1&pageSize=50` | Page >=1, pageSize 1..100; returns studentId,today,trackingFrom,date,goalMs,listenedMs,completed,page,pageSize,totalCount,items. |

Progress values are integer milliseconds. Duration is 1..86,400,000, played content is 0..duration, unique covered content is 0..played content. A pass ID permanently identifies one student, visit, document, selected scope, recording node, audio and duration; mismatch is 409. Invalid inputs are 400, missing student/content is 404 and dependency failure is 503. Errors retain safe TEXTBOOK_AUDIO / TEXTBOOK_LISTENING codes. Cancellation propagates.

Calendar days contain date, nullable listenedMs, completed and state (`noData`, `future`, `pending`, `missed`, `checkedIn`). Before trackingFrom and after today, duration is null. On tracked dates, no effective records means zero. Check-in is strictly listenedMs > goalMs, calculated by Student. `goalMs` is the daily check-in goal in integer milliseconds, currently 600000 (`ListeningCalendar.CheckInGoalMs`, the only copy of the value). Both responses return it so the portals draw progress and goal copy from it instead of keeping their own copy. It is a code constant, not configuration: changing it is an ADR-0025 decision, and because each request recalculates history from stored totals, a new value also changes the result of earlier days. Details contain effective native passes and legacy compatibility sessions, never merged: id,startedAt,documentTitle,scopePath,nodePath,fileName,listenedMs. Ordering is start descending then ID; totals cover both sources, independently of the selected page. All UTC start instants display as Beijing time in both portals. Native reports cannot update a compatibility row (409).

## Storage and migration

`20261027000000_AddListeningCalendar` adds `textbook_listening_pass`, `textbook_listening_valid_pass` and singleton `listening_calendar_epoch`. These SQL-managed structures do not change the EF entity model. Each record has a student cascade foreign key and a `(student_id,started_at)` index. Creation-time Doctheca names are snapshots; later reports only update progress. trackingFrom is the later Beijing date of activation and student creation.

`20261028000000_AddLegacyListeningCalendar` adds nullable, unique `legacy_session_id` referencing the original session with cascade deletion. NULL identifies a native pass; a non-NULL value identifies one compatibility session with a separately generated calendar ID. `duration_ms` becomes nullable only for compatibility rows; native rows still require a positive duration and played time within that duration. Compatibility rows retain legacy elapsed time, which can exceed duration, and use zero `covered_ms` because legacy clients never measured coverage.

The `mirror_legacy_listening_calendar` trigger mirrors accepted legacy inserts/updates in the same transaction, after the original time bounds and Doctheca checks. Failure rolls back the original write. A unique source reference and monotonic upsert prevent retry/concurrency duplication; duration keeps its first known value. No additional Doctheca requests are made. Migration/startup backfills sessions starting at or after the persistent activation instant; earlier sessions remain excluded. Repeating startup preserves IDs, progress, snapshots and activation. The validity view applies the native rule to native rows and `textbook_listening_effective_session` to compatibility rows, including when later recordings make earlier sessions in a visit effective. See the [ADR amendment](https://gitee.com/philfanzhou/Ruoyu.Study/blob/ee58b013057858e9e17b4073be5131fdecebc046/docs/adr/0025-server-learning-calendar.md#legacy-client-compatibility-amendment-2026-10-28) for the elapsed-time exception. Compatibility Down refuses while compatibility rows exist; see [deployment](../development/Deployment.md#legacy-listening-calendar-compatibility).

Reports send zero registration when playback starts, cumulative progress at first advancement and every further 30 content seconds, and on pause/end/change/leave. Native loop wrap closes the previous pass and registers another. The browser also auto-advances and wraps inside the chosen top-level Unit, and each recording start is an independent pass, so one Unit loop iteration reports one pass per recording. The server contract needs no change: a pass reports the top-level Unit as its scope node, so its recording node is the scope itself or a descendant. Page hiding/unmount uses keepalive. Failed reports remain best effort and never interrupt audio; there is no durable offline queue. A delayed/rejected registration can lose listening and fixes its date at first accepted server registration. Physical phone background delivery remains a separate deployment verification.

## Verification

- `Tests/ListeningCalendarPostgresTests.cs` extends the actual Student HTTP/PostgreSQL fixture: native thresholds/coverage, server bounds, repeats, monotonic replay, exact ten minutes, goalMs on calendar and details (including untracked dates), pagination, ineffective legacy exclusion, history, midnight and student cascade.
- `Tests/LegacyListeningCalendarPostgresTests.cs` covers legacy HTTP reports, visit effectiveness, concurrent retries, loops, unknown duration, source isolation, mixed totals, exact ten minutes, upgrade backfill, repeated startup, pre-activation exclusion, atomic failures, midnight and guarded downgrade.
- `tests/frontend/textbook-audio.test.cjs`: production playback/reporting, per-loop separation, seek coverage and final ended interval.
- Both Portal boundary suites cover login, student linkage/teacher scope, canonical forwarding, strict report fields and response whitelists.
- `tests/frontend/listening-calendar.test.cjs`: both portal URLs, server dates, separate passes, old dates, failures and late student responses.

Build/test Student in `src/` with the existing solution. PostgreSQL cases require `STUDENT_SCAN_TEST_CONNECTION`. Build both Portal solutions/frontends and run the focused frontend tests from the repository root. Deploy in the ADR order; controlled tests do not establish physical-device acceptance.
