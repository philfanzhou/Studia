# Student exam archive

Studia owns each learner's exam metadata, optional score and maximum, ordered original pages, and optional extraction job binding. Exam date is supplied by the learner and is independent of upload time. Exam pages reference shared originals by ID. This reference is distinct from a chat or extraction hold; any future original garbage collector must count exam pages as owners. The page foreign key also prevents removal of its registered original. Profile deletion cascades to the exam and page records. Unreferenced original bytes follow the existing shared-original retention policy.

All routes below are internal and require the configured portal bearer credential `SharedOriginals:PortalKey`. The portal checks current account-to-student mapping before forwarding a call. The base path is `/api/students/{studentGuid}/exams`.

| Method and suffix | Behavior |
|---|---|
| GET collection | Page of 20 exams ordered by exam date descending, then ID. Accepts optional subject ID and 1-based page. |
| PUT /{id} | Multipart create with title, subject, examDate, optional score and maxScore, and 1–30 ordered pages. Each JPEG/PNG is at most 15 MiB. The client provides the exam UUID. Replaying the same admission keeps subsequent score edits. Conflicting reuse returns 409. |
| GET /{id} | Read the exam, current score, page count, bound job and latest observed recognition counts. |
| GET /{id}/pages/{position} | Read one verified original by its 1-based position. |
| PUT /{id}/score | Update both score fields or clear both. Maximum is positive and score is between zero and the maximum. |
| PUT /{id}/analysis/{job} | Bind the first admitted job. Replaying the same binding is safe. |
| PUT /{id}/analysis/{job}/result | Store recognition counts from the portal's verified read of that bound job. Older revisions cannot replace newer ones. |

Archive creation writes exam metadata and ordered page references in one database transaction. Original bytes are verified before the transaction commits. The shared-original student lock serializes competing registrations and repeated creates. As with existing shared originals, an interrupted storage write can leave reusable bytes without a published record. Saving an exam creates no legacy upload, recognition task or homework submission. Back up the PostgreSQL database and uploads bucket together.
