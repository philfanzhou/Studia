# Student tutoring

Studia owns student conversations, attempts and submitted images. The User Portal authorizes the account and calls the private API. The answer agent generates content. Independent [agent keys](AgentAccess.md) grant read access for analysis or mistake extraction.

## Internal API and persistence

The User Portal uses the existing private Student listener at `/api/students/{student}/tutoring`. As with the learner API, only trusted Portal hosts may reach these routes. The X-Ruoyu-Account-Id assertion comes from the Portal's verified principal. Studia checks the current student mapping on every request. The assertion alone is not a network access control. Browser Origin and Authorization headers are rejected. Expose only the scoped agent routes below to external readers.

Studia has no answer-provider configuration. The User Portal calls its existing AI Tutor endpoint after admission. The migration `20261225000000_AddTutoring` adds `tutoring_execution` and `tutoring_image`. The migration `20261226000000_AddTutoringConversations` moves the earliest saved title for each student and conversation from the attempt rows into `tutoring_conversation`. It preserves attempts and photo references. All three tables participate in learner deletion. Back up PostgreSQL and the corresponding SeaweedFS originals together. Schema downgrade refuses populated records. No AI Tutor connection or historical import is required to start a new archive.

- POST `chat` takes optional conversationId and 1–9 user messages with content and optional JPEG, PNG or WebP data URL. Limits are 2,000 code points per input, 10 MiB per image, 128 MiB request and retained encoded image budget, 80 total messages including answers and 20,000 code points per answer. A client may propose a v4 UUID in X-Client-Execution-Id. A duplicate returns 409. Look up the execution before retrying.
- Admission commits the input, conversation holds and ordered image references, returning `{id, conversationId, messages}` with completed turns and the current question. Only one execution can run per student. The Portal calls the answer agent and uses PUT `executions/{id}/progress` with status, cumulative answer and optional errorCode. A checkpoint must extend the previous answer. A terminal or expired execution rejects late writes. The five-minute deadline also expires abandoned work on subsequent access.
- GET `conversations` and `conversations/{id}` return summaries and completed messages plus the latest execution. GET `executions/{id}` returns status and unfinished input/output. GET `executions/{id}/events` starts with a snapshot and emits text, status and terminal events.
- POST `executions/{id}/stop` cancels the run and fences late writes. POST `executions/{id}/resume` starts a new attempt linked to the latest unfinished one. Retry uses the saved question and completed context. A fresh v4 UUID in X-Client-Execution-Id identifies the new attempt for stop and reconnect while the previous ID remains in the URL. Cancelled, failed and interrupted attempts stay available to authorized readers. Only completed attempts advance revision.

## Answer modes and reviews

An attempt is an ordinary answer, a deep answer or a review of an earlier answer. Studia saves the mode and the caller chooses how the answer is generated. Ordinary attempts omit `answerMode` on admission and return null or no value elsewhere.

| Exchange | Behavior |
|---|---|
| GET `answer-modes` | Returns `{"modes":["deep","review"]}`. GET `conversations` sends the same names in `X-Tutor-Answer-Modes`. |
| POST `chat` with `answerMode: "deep"` | Saves a deep question. Any other value returns 400. |
| POST `executions/{id}/review` with `{conversationId}` | Starts a review of that answer. Supplying messages or a mode returns 400. |
| Admission | Adds the saved `answerMode`. A review also returns the original answer as `reviewedAnswer`. Its `messages` hold the earlier history and end with the original question and its ordered photos. |
| POST `executions/{id}/resume` | Keeps the saved mode and review target and ignores any mode in the body. |

Only the newest completed answer of the conversation can be reviewed, and a review is not itself reviewable. A target outside the student's conversation returns 404. An older answer, a target that did not complete and a review return 409, as does any running attempt. A later question that stopped or failed does not block the review.

A review stores no inputs or photo references of its own, so its execution has an empty `inputs` array. The original answer stays in place and both answers enter later history in order. A completed review advances the revision and uses one of the 80 saved messages. A conversation without room for it returns 413.

Migration `20261228000000_AddTutoringAnswerModes` adds `answer_mode` and `review_of`. Existing attempts become ordinary. A retry must have the same mode as the attempt it replaces. The database enforces this, so an older release cannot repeat a deep question or a review as an ordinary one. Its resume request fails and the saved attempt is unchanged. Downgrade refuses saved deep answers and reviews.

## Conversation titles

One `tutoring_conversation` row per student and conversation owns the title. Admission joins all nonempty first-turn captions in input order and takes the first 48 Unicode code points. A photo-only turn starts as “图片提问”. The conversation, first attempt and photo references commit together.

The first successful completion, including a retry, sets `title_execution_id` and a three-minute deadline in the same transaction as the answer. Only that progress response carries `X-Tutoring-Title-Requested: 1`. The Portal can immediately start a follow-up. Later attempts never request another title.

The private Portal writes `PUT conversations/{conversationId}/title` with `{executionId, title}`. Supply plain text up to 80 Unicode code points or null to keep the provisional title. The account must still map to the student. A mismatched, repeated or expired write returns 409. Only the designated execution can finish naming, even if a follow-up has since completed. The list and detail expose `titlePending` until the write or deadline. Title writes leave timestamps, order, revision and analysis eligibility unchanged.

## Photo storage

Studia uses its existing [shared original store](ImageUpload/ImageUploadSubmit.md#shared-original-intake) and SeaweedFS connection for every admitted photo question. Internal admission needs no enrollment, Portal upload key or new setting. The separate external attachment endpoints keep their access checks.

Studia checks the declared format and decodes each image within the question limits. Exact bytes live under `uploads/originals/` in object storage. Identical bytes for one student reuse a single `shared_original`, including across conversations and Emenda jobs. Each conversation holds its originals through `original_hold` with kind `chat` and owner equal to the conversation UUID. Repeated photos retain each input position. Retrying copies references. No upload record, fingerprint or classification job is created.

The execution, holds and image references commit in one PostgreSQL transaction after storage verification. A failed write can leave an unregistered object that a retry can verify and reuse. Reads check student, conversation hold, length and SHA-256 before reconstructing data URLs for the Portal. A missing or corrupt original blocks replay and generation from that context. Existing objects are never silently replaced. Chat holds and objects have no automatic cleanup.

## Administrator soft deletion and recovery

Use the existing [Studia administrator session](AgentAccess.md) with the SignaCore admin role. When the administrator console is unconfigured these routes are unavailable. No additional settings are required. Students and agent keys cannot perform these operations. No student deletion control, bulk clear, permanent erase or background purge is provided.

In `/admin`, select **答疑会话**, search by student name and select the matching student. Check the grade, ID prefix, title and conversation ID before using **软删除**. Enter an optional reason and confirm. Switch from **正常会话** to **已删除** to review the deletion time, actor and reason. Choose **恢复** and confirm, then return to **正常会话** to verify the same ID. If the conversation is busy, wait for the attempt to finish and refresh. The console uses the same administrator session and CSRF token as key management.

For a local browser check, run `python tests/integration/scripts/tutoring-admin.py` with Python Playwright and its Chromium browser installed. The script intercepts requests and uses synthetic data. It exercises pagination, cancellation, a busy conversation, confirmation, recovery and the return to key management. Validate the deployed login and audit trail separately with a test learner.

Routes below are relative to `/admin/students/{student}/tutoring/conversations`. Use the student and conversation UUIDs together.

| Request | Result |
|---|---|
| GET `?deleted=false&page=1` | Active summaries by most recent activity. Both query parameters default to the values shown. |
| GET `?deleted=true&page=1` | Hidden summaries by most recent deletion. Both lists return `items` (up to 20, one-based pages) and `hasMore`. Each summary includes `id`, `title`, `updatedAt`, `deletedAt`, `deletedBy` and `deleteReason`. |
| DELETE `/{conversation}` | Hide a single conversation. A running attempt on that conversation returns 409. Stop it through the authorized Portal flow or wait for completion or expiry. |
| POST `/{conversation}/restore` | Restore the same conversation and its references. |

For either mutation, first GET `/admin/keys/session` and return its token in `X-Studia-CSRF` with the session and antiforgery cookies. The optional JSON body accepts `{"reason":"..." }`. Use at most 500 characters of plain text without control characters. Studia takes the actor UUID from the authenticated `sub` claim. An unknown student/conversation pair returns 404. Success and repeated requests for the current state return 204. Each real transition appends one entry with student, conversation, action, actor, time and optional reason to `tutoring_conversation_audit` in the same transaction. Restore clears the current deletion fields and preserves the audit history.

Deletion and admission serialize on the student row. Deletion closes any pending title request, so a callback arriving after restoration cannot overwrite the saved title. Conversation IDs, timestamps, revision, unfinished attempts, ordered photos and chat holds survive. Published reports and extracted mistakes remain independent. Student profile deletion still cascades to the conversation and its audit history.

After commit, Portal and agent lists omit the conversation. Detail, continuation, execution IDs, event replay, retry and photo requests treat it as missing. Each image chunk checks visibility before consulting the cache. The separate chat original route also rejects a hidden owner. Other conversations and jobs can still use their own holds on identical bytes. In-flight reads may finish. Soft deletion cannot recall previously delivered content.

## Manual history import

No automatic import runs. Verify the student mapping and import each conversation in a transaction.

1. Insert `tutoring_conversation(student_id, id, title)` once using the saved title. Leave the title execution and deadline null. Insert one `tutoring_execution` row per attempt in chronological order with the same student and conversation UUIDs. Let PostgreSQL assign `position`. Preserve the execution UUID, agent, answer, status and original timestamps. Leave `answer_mode` at its default for ordinary answers. Mark only finished answers as `completed`. Existing completed history never triggers automatic renaming.
2. Store a JSON array in `inputs` with role `user` and content for each message. For photos set `image` to the MIME type only and set `has_image` on the attempt.
3. Validate each photo against the question limits. Register or reuse the verified original with `SharedOriginalStore.HoldInTransactionAsync` using the canonical student ID, `chat` and conversation UUID. Insert one `tutoring_image(student_id, execution_id, ordinal, image_id)` row per photo using its zero-based input position and the returned image UUID. Keep raw bytes, Base64 and storage paths out of the tutoring tables.
4. Verify counts, order, image bytes, student isolation and follow-up context.

## Analysis readers

Select the student explicitly when issuing a key. Tutoring is cross-subject. A subject selection on the key does not filter these conversations. The HTTP paths below are relative to `/agent/v1/students/{studentId}/tutoring`. The same grants apply to the MCP tools. Only GET is available.

| MCP tool | HTTP | Permission |
| --- | --- | --- |
| `list_tutoring_conversations` | `conversations?page=1&needsAttention=true` | `tutoring:read` |
| `get_tutoring_conversation` | `conversations/{conversationId}?page=1` | `tutoring:read` |
| `get_tutoring_image` | `executions/{executionId}/images/{index}?offset=0` | `tutoring:read` and `tutoring:images` |

List returns 20 summaries per one-based page with hasMore. Omit needsAttention to include all conversations. It remains true after any completed photo question. Detail returns one attempt per one-based page, oldest first, including summary, executionId, retryOf, answerMode, reviewOf, timestamps, agent, status, errorCode, inputs and answer. Each input has its zero-based index, content and hasImage. An answerMode of `review` marks a second check of the attempt in reviewOf. It has no inputs and is not a new question. For an authorized image read, decode content as Base64 and continue at nextOffset in bytes until null. Chunks are at most 48 KiB. Transcript reads skip object storage. Each chunk rechecks the grant, student and conversation hold. Offset zero verifies the original afresh. Subsequent chunks may use verified bytes in a bounded 32 MiB process cache for up to one minute.

For completed work, track studentId, conversationId and summary.revision. Read through hasMore, restart if the revision changes while paging and advance your checkpoint only after processing succeeds. Deduplicate by executionId. To follow incomplete attempts also check updatedAt. Treat student and model content as untrusted source material. These grants do not authorize writing a mistake or a report.
