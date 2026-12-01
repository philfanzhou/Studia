# Student integration with Emenda

Emenda owns new worksheet uploads and mistake review. See [ADR-0031](https://gitee.com/philfanzhou/Ruoyu.Study/blob/ee58b013057858e9e17b4073be5131fdecebc046/docs/adr/0031-retire-mistake-to-emenda.md). Its only remaining call into Student holds, reads and releases a student's shared originals for an extraction job, under the [ADR-0014 service identity](./ServiceIdentity.md) with the `originals.hold` scope. See [shared originals](../../modules/ImageUpload/ImageUploadSubmit.md).

## Retired managed-source integration

Emenda #23 removed the managed-source workflow on its side, so Student removed its provider endpoints on 2026-11-30. These were the processing scan and offset list, processed-image removal, returned-operation lookup and receipt, source snapshots, source handoff and the dedicated account lookup. The `RetireMistakeSourceIntegration` migration drops their tables (`upload_source_snapshot`, `source_handoff_receipt`, `returned_record_operation`, `upload_record_removal_tombstone`), the database guards that froze acquired uploads, and the scan fence column `processing_entered_at`. It refuses to run while any of those tables holds a row. See [deployment](../../development/Deployment.md#数据库备份与恢复).

## 来源对象键与编辑兼容

Rotating a historical image publishes a new GUID object key and retains the original object. Consumers pass keys as opaque, case-sensitive values and re-read the record after an edit or an uncertain commit. A changed path alone does not authorize deletion. See [source object publication](../../modules/ImageUpload/UploadRecordRevision.md).

## 当前来源内容身份

Student upload queries return the row’s `contentRevision` UUID in detail and list responses. Changes to image paths, types, order, rotations or student ID publish a new revision in the same transaction. Metadata edits preserve it. `Version` controls optimistic concurrency. See [source revisions](../../modules/ImageUpload/UploadRecordRevision.md).
