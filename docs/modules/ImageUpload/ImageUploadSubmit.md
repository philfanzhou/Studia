# Shared originals and historical upload records

### Ready images for tutoring and shared extraction

Studia commits the ordered turn and its holds before waiting for the worker. A tutoring request
loads the published bytes again for every referenced page, including retries. An uncertain decision
is complete. Pending and failed media never reach the tutor. Waiting ends on cancellation or after
two minutes. A failed attempt retains its references for the existing resume operation.

Authorized metadata returns `orientationStatus` for the requested holder and revision. Original
display is available during processing. Job reads return 503 until publication and 422 on invalid
media. Older rows without orientation work remain readable. No separate orientation model runs.

Emenda owns new worksheet uploads. Student stores exact original bytes by student and serves them only to the conversation or Emenda job that holds them. Attaching an original does not create or append a Student upload record, write a legacy fingerprint, or enqueue classification.

## Shared original intake

With [owner-published orientation](../../development/Deployment.md#owner-published-orientation)
enabled, both routes accept up to 30 MiB of JPEG, PNG, WebP, BMP, HEIC, HEIF
or AVIF. StructaDoc validates one frame, at most 16384 per side and 52 million
pixels. The current file may change asynchronously while the admission digest
stays fixed. The limits below apply with orientation disabled.

[Studia tutoring](../Tutoring.md#photo-storage) registers chat holds internally during admission for all authorized students. It uses the same store and requires no enrollment.

For the external attachment routes below, `SharedOriginals:EnabledStudents:<index>` lists the allowed student IDs. The default list is empty. Keep the Portal cohort in sync. Removing a student from the cohort stops new attachments, not reads of existing holds. See [ADR-0036](https://gitee.com/philfanzhou/Ruoyu.Study/blob/ee58b013057858e9e17b4073be5131fdecebc046/docs/adr/0036-shared-student-originals.md).

| Holder | Attach | Read and release |
|---|---|---|
| Conversation | `POST /api/students/{s}/conversations/{c}/originals`: raw JPEG, PNG or WebP, matching `Content-Type`, up to 10 MiB, a single frame, at most 8192 pixels per side and 16 million pixels. Returns `{success:true,data:{imageId,sha256,mimeType,byteLength}}`. | `GET` the same path plus `/{imageId}` for verified bytes. Soft-clearing the conversation retains its hold; there is no chat release endpoint. |
| Emenda job | `POST /api/students/{s}/emenda-jobs/{job}/originals`: raw JPEG or PNG up to 15 MiB. Uses the same path-free descriptor as conversations. | `GET .../{imageId}` reads verified bytes. `DELETE .../{imageId}` releases only that job's hold, idempotently; it does not delete the object. |

Conversation, job and image IDs are UUIDs. Both reads use `Cache-Control: private, no-store` and require a matching student, holder kind and owner ID. Portal authenticates with a server-only bearer key (`SharedOriginals:PortalKey`, minimum 32 characters) over internal TLS; Portal must authorize the user, student and conversation. Emenda always requires an ADR-0014 RS256 service token with `originals.hold`. Emenda verifies the job/student mapping. The generic OSS signing endpoint cannot sign shared originals.

Studia serializes admission per student. Send a fresh UUID in `Idempotency-Key` for each upload. Reusing the key for the same input and holder returns the same image and its current description. Changing the input or holder returns 409. An independent upload of the same input bytes returns 409 without granting a hold. An authorized Portal can link an existing conversation hold to a verified job with `PUT .../conversations/{c}/originals/{imageId}/emenda-jobs/{jobId}`. The Portal must verify the student and both owners. A released hold cannot be recreated by replaying a receipt.

Both POST and GET `.../{imageId}/metadata` return imageId, uploadSha256, contentSha256, revision, byteLength, mimeType, width and height. The compatibility field sha256 denotes current content. Dimensions on old rows are populated by offline relocation. Use GET `.../{imageId}?revision={n}` for a version-bound read. A job service with a matching hold can PUT corrected JPEG or PNG bytes to `.../{imageId}/content?expectedRevision={n}`. A stale revision returns 409. Refresh metadata before retrying. Unchanged bytes keep their revision. No object key is returned.

See [original relocation](../../development/OriginalRelocation.md) before upgrading.

## Historical records

`GET /api/uploads` without a student filter pages uploads across all existing student profiles, newest uploads first. The optional status filter applies to both the page and the total. An out-of-range page returns an empty list with the matching total.

`GET /api/students/{s}/uploads` and `GET /api/students/{s}/uploads/{recordId}` retain the historical list/detail contract. `imageEntries` contains the existing case-sensitive `path` and `type`, not a shared `imageId`. Existing [record maintenance](./UploadRecordRevision.md), [orientation compatibility](./ImageRotation.md) and [historical Emenda integration](../../Integration/Mistake/README.md) are separate from shared originals.

No cohort can create a record through `POST .../uploads`, `/by-paths` or `/returned`, append via `.../{recordId}/append`, or submit a held chat image via `.../{imageId}/submit`. There is no `from-upload` attachment or record-specific shared-original signing endpoint. Retired methods return 404 or 405 without changing storage, historical rows, fingerprints, or the analysis queue.

## Private re-practice worker reads

GET /api/oss/repractice/{homework}/{student}/{part} serves one promoted homework JPEG to a private worker using Authorization Bearer and Repractice:WorkerKey (a dedicated secret of at least 32 characters). Restrict ingress to the homework service. No arbitrary path or browser credentials are accepted. Exercita owns the page references, including saved drafts. Promotion uses the existing homework promotion API before a durable page is attached. Clean up abandoned replacements only after resolving uncertain writes.
