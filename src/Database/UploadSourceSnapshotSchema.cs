namespace Ruoyu.Study.Student.Database;

/// <summary>Retired by <see cref="RetiredMistakeSourceSchema"/>; kept only for the historical migrations.</summary>
internal static class UploadSourceSnapshotSchema
{
    internal const string CreateTableSql = """
        CREATE TABLE IF NOT EXISTS upload_source_snapshot (
            snapshot_id uuid PRIMARY KEY,
            source_upload_id uuid NOT NULL REFERENCES image_upload_record(id) ON DELETE RESTRICT,
            content_revision uuid NOT NULL,
            manifest text NOT NULL,
            object_keys text[] NOT NULL,
            acquired_at timestamptz NOT NULL,
            acquired_by text NOT NULL,
            CONSTRAINT uq_upload_source_snapshot_source_revision UNIQUE(source_upload_id,content_revision)
        );
        """;

    internal const string Sql = "LOCK TABLE image_upload_record IN ACCESS EXCLUSIVE MODE;\n" + CreateTableSql + """
        CREATE OR REPLACE FUNCTION guard_upload_source_snapshot() RETURNS trigger LANGUAGE plpgsql AS $body$
        BEGIN
          RAISE EXCEPTION 'snapshot_immutable' USING ERRCODE='P0001';
        END $body$;
        DROP TRIGGER IF EXISTS trg_snapshot_immutable ON upload_source_snapshot;
        CREATE TRIGGER trg_snapshot_immutable BEFORE UPDATE OR DELETE ON upload_source_snapshot
          FOR EACH ROW EXECUTE FUNCTION guard_upload_source_snapshot();
        DROP TRIGGER IF EXISTS trg_snapshot_no_truncate ON upload_source_snapshot;
        CREATE TRIGGER trg_snapshot_no_truncate BEFORE TRUNCATE ON upload_source_snapshot
          FOR EACH STATEMENT EXECUTE FUNCTION guard_upload_source_snapshot();
        CREATE OR REPLACE FUNCTION guard_acquired_upload_source() RETURNS trigger LANGUAGE plpgsql AS $body$
        BEGIN
          IF EXISTS(SELECT 1 FROM upload_source_snapshot WHERE source_upload_id=OLD.id) THEN
            IF TG_OP='DELETE' THEN RAISE EXCEPTION 'source_frozen' USING ERRCODE='P0001'; END IF;
            IF (NEW.student_id,upload_revision_paths(NEW.image_paths),upload_revision_rotations(NEW.image_rotations))
               IS DISTINCT FROM (OLD.student_id,upload_revision_paths(OLD.image_paths),upload_revision_rotations(OLD.image_rotations)) THEN
              RAISE EXCEPTION 'source_frozen' USING ERRCODE='P0001';
            END IF;
          END IF;
          IF TG_OP='DELETE' THEN RETURN OLD; END IF;
          RETURN NEW;
        END $body$;
        DROP TRIGGER IF EXISTS trg_acquired_upload_source ON image_upload_record;
        CREATE TRIGGER trg_acquired_upload_source BEFORE UPDATE OR DELETE ON image_upload_record
          FOR EACH ROW EXECUTE FUNCTION guard_acquired_upload_source();
        """;

    internal const string Down = """
        LOCK TABLE image_upload_record,upload_source_snapshot IN ACCESS EXCLUSIVE MODE;
        DO $body$ BEGIN
          IF EXISTS(SELECT 1 FROM upload_source_snapshot) THEN
            RAISE EXCEPTION 'Acquired source snapshots prohibit schema downgrade';
          END IF;
        END $body$;
        DROP TRIGGER IF EXISTS trg_acquired_upload_source ON image_upload_record;
        DROP FUNCTION IF EXISTS guard_acquired_upload_source();
        DROP TABLE upload_source_snapshot;
        DROP FUNCTION IF EXISTS guard_upload_source_snapshot();
        """;
}
