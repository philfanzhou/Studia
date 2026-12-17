# Learning analysis archive

Studia stores externally authored reports. There is no model invocation, assignment publication or grading. A revision corrects a report. A later assessment of new work starts another report referencing the earlier version.

## Access

[Agent keys](AgentAccess.md#http-compatibility) can also use the archive with explicit HTTP permission. The configured credentials below retain their existing HTTP scope. They do not grant MCP access.

Use a trusted internal network with TLS termination. Provision distinct random bearer secrets of 32–4096 printable ASCII characters without spaces through the deployment secret provider. Do not put secrets in browser code, reports or Git. No credential grants access by default.

| Studia setting | Access |
|---|---|
| `AnalysisArchive:StudentPortalKey` | Read public fields and student PDFs. The student portal enforces account mapping |
| `AnalysisArchive:TeacherPortalKey` | Additionally read teacher PDFs. The teacher portal verifies staff, student and subject. A single subject query is required |
| `AnalysisArchive:Tools:<index>` | Configure Key, StudentId (UUID), Subject (1–9), Author, ExpiresAt (UTC timestamp) and Write (defaults to false). Only this learner and subject, including private evidence and materials |

Send `Authorization: Bearer <secret>`. The optional X-Archive-Audience assertion must match the credential (student, teacher or private). Remove expired grants and reload configuration when rotating keys. Use one grant per author and scope.

## HTTP contract

Paths below are relative to `/api/students/{studentId}/analysis-reports`. JSON responses have no envelope.

| Operation | Result |
|---|---|
| GET collection | Optional subject, exact term and one-based page. Returns studentId, up to 20 items with latest revision and summary, and hasMore. Newest analysis date first |
| GET `/{id}/revisions/{number}` | Selected body, file metadata, previous report reference and all revision numbers, reasons and save times. The tool also receives author and digest |
| GET `/{id}/revisions/{number}/files/{fileId}` | Reauthorized private binary download |
| POST collection | Create a report. Return id, revision and request digest |
| POST `/{id}/revisions` | Append a complete snapshot with the current expectedRevision. Term, subject, analysisDate and previous report reference are immutable |

## Exercise homework

The teacher portal may call `PUT /{id}/revisions/{number}/files/{fileId}/homework?subject={subject}` under the same collection root. This is the teacher key's only mutation. Each call verifies the learner, subject, report, revision and file. The file must be a student-visible exercise. Student and tool keys cannot call this endpoint. Invalid targets return 404.

The first call reserves a random homework UUID. Concurrent calls and retries return the same homeworkId, confirmed flag and name. The portal checks Exercita for an existing assignment at that ID before creating ordinary homework. After verifying the creation receipt or recovering the matching saved assignment, repeat the PUT with `&confirm={homeworkId}`. A mismatched or missing reservation cannot be confirmed. Confirmation is idempotent.

On detail reads, a file exposes homeworkId only after confirmation. Teachers can see publicationPending while a reservation awaits reconciliation. Use the confirmed ID with separately authorized homework access to retrieve current answers, annotations and feedback. A link grants no access and does not prove that an assignment still exists or that a learner submitted it. Editing or adding a report revision leaves earlier links intact.

The `analysis_archive.exercise_homework` table is keyed by attachment_id with a unique homework_id and a confirmed flag. An attachment deletion cascades to its link. Include the table in archive backups. The migration refuses downgrade while any link exists.

## External authoring

Set STUDIA_ARCHIVE_URL to the trusted HTTPS origin and STUDIA_ARCHIVE_KEY to the scoped tool secret. Plain HTTP is allowed by the CLI for loopback tests only. Use a protected directory. Example report.json with synthetic data:

```json
{
  "requestId":"2a12c6d8-4f43-4b60-936b-83d3973c0f58",
  "term":"9A", "subject":2, "analysisDate":"2026-12-13",
  "expectedRevision":0, "reason":"First comparison",
  "body":{
    "title":"Possible positions",
    "summary":"Check both sides of the axis.",
    "scope":"Two geometry exercises",
    "findings":[{
      "title":"Look for a second position",
      "facts":"One answer omits a point. Another includes both.",
      "assessment":"The student can enumerate positions in some contexts.",
      "direction":"Identify what the distance determines.",
      "nextQuestion":"Does a fresh answer include both sides?",
      "changeIf":"Reduce practice when both points are found independently.",
      "evidence":["a","b"], "comparison":["b"]
    }],
    "evidence":{
      "a":{"kind":"exam","question":"15","reading":"One side"},
      "b":{"kind":"homework","question":"18","reading":"Both sides"}
    }
  },
  "files":[]
}
```

```sh
python script/analysis_archive.py --student "$STUDENT_ID" save report.json
python script/analysis_archive.py --student "$STUDENT_ID" list --term 9A
python script/analysis_archive.py --student "$STUDENT_ID" read "$REPORT_ID" 1 --out new-private-directory
python script/analysis_archive.py --student "$STUDENT_ID" save correction.json --report "$REPORT_ID"
```

Use a fresh requestId for each distinct save. Keep the same request and files on retry, including after a failed read-back. On revision increment expectedRevision to the current number, update the reason and include all current materials. On a new follow-up supply both previousReport and previousRevision for the same student and subject. The CLI re-reads the saved version, compares the body and verifies downloaded hashes. Conflicting retries, stale revisions or unavailable write targets return 409. Invalid input returns 400, invalid credentials 401, insufficient scope 403, and unavailable scoped reads 404.

Title, scope, summary, revision reasons and the finding fields title, facts, assessment, direction, nextQuestion, changeIf and material are learner-facing. Other fields including evidence and tutoring are for the authorized tool only. Use stable source IDs, version or hash, question, step, necessary excerpts and limitations. Reuse an observation ID across findings to avoid counting a shared answer twice. Evidence is an author-supplied snapshot. Verify linked sources independently. No reference grants source access.

Place files beside the manifest and add entries like `{"name":"report.pdf","purpose":"report","audience":"student"}`. The CLI supplies sha256 (lowercase hex) and content (base64). Purpose is report, exercise, notes or answer. Audience is student, teacher or private. Teacher scope includes student materials. Answers and notes cannot be student files. JSON, Markdown (.md) and HTML must be private. Never put answers or private material in public summaries. Empty findings require an attached report.

## Persistence and verification

The analysis_archive schema holds report identity, append-only revision JSONB and revision-owned attachment bytes. The single transaction avoids orphaned uploads. A student row lock serializes imports. Limits are 20 MiB per encoded request, 512 KiB body, 24 files, 8 MiB per file and 12 MiB decoded in total. Physical profile deletion cascades to reports. Back up and restore the schema with the learner database. Downgrade refuses populated archives. Preserve compatible readers if imports are disabled.

Run [the service suite](../development/Verification.md). AnalysisArchiveTests uses authenticated HTTP on a disposable PostgreSQL database. Verify that a clean client can recover a previous version and its files before relying on the archive.
