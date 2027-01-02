# Historical upload record revisions

Student maintains existing upload records. It does not create new ones, append images, or create a returned upload. For new worksheet images, use Emenda. A chat or job [shared original](./ImageUploadSubmit.md) is not an upload record. The legacy statuses remain Pending=1, Processing=2 and Returned=5; Student does not own mistake review states.

## Published pixels

Historical upload records keep their existing case-sensitive object keys. The retired manual rotation route cannot replace bytes, change fingerprints or publish a new revision. Keep historical rotation metadata for revision comparison and source handoffs. Do not apply those angles again when displaying an already edited file. Display clients still honor embedded EXIF.

## Existing record maintenance

- Removing one image checks student ownership and rejects Processing records. Removing the last image deletes the record. The bulk removal route uses the requested paths; surviving entries keep their order.
- Resetting a record to Pending queues it for analysis. After review, a nonempty record is retained. See [Emenda integration](../../Integration/Mistake/README.md) for the retired managed-source removal.

## 消费兼容与验证

Portal and Emenda must treat paths as opaque and re-read the record after edits. `ImageObjectWritesPostgresTests` checks that stale rotation requests leave the record intact and that image removal publishes a new revision. `SharedOriginalHttpTests` also verifies that retired writer paths cannot change historical data. Use an owned PostgreSQL 15 instance via `STUDENT_SCAN_TEST_CONNECTION`; the fixture creates isolated databases.

```bash
cd src
dotnet build Studia.sln --configuration Release
dotnet test Tests/Ruoyu.Study.Student.Domain.Tests.csproj --configuration Release
```

## 数据库来源内容修订

`ContentRevision` and `Version` are distinct. The database's BEFORE INSERT/UPDATE trigger owns the persistent revision for EF, background workers, raw SQL and older binaries. An insert receives a new nonzero UUID. Updates compare the student ID, ordered `(Path, Type)` entries and ordered rotations. A change receives a new UUID; an unchanged description keeps the old UUID even if the writer supplies another. A→B→A therefore produces two new revisions.

The comparison matches the historical reader for object arrays, string arrays, JSON strings and plain paths. Missing types default to `mistake`. Invalid entries and blank paths are ignored using .NET Unicode whitespace semantics. Object property order and serialization whitespace do not affect identity. Non-numeric rotation entries are ignored; numeric entries must be valid Int32 values. Status, comments, return reason, timestamps and version do not affect the revision. Zero-degree rotation does not publish a new revision.

EF treats `ContentRevision` as database-generated. After a successful save the domain model receives the database's revision and version. Detail, list and other record responses expose `contentRevision` as a UUID string. It identifies the current source description, not immutable bytes, historical versions, a freeze, or a lease to remove objects. See the [migration notes](../../database/migrations.md) for upgrades.

## Read a historical page

The internal student service serves the current JPEG at GET /api/students/{studentId}/uploads/{recordId}/pages/{position}. Position is one-based. Resolve membership in the current record on each request, never a client object key or URL. Only student-prefixed legacy upload keys qualify. Missing, foreign and unsupported entries return 404. A successful read is private, no-store. Clients must bind visual observations to the exact returned bytes and refresh after changes. No submission, rotation, review, fingerprint or ownership is created. This is separate from homework and shared original access.
