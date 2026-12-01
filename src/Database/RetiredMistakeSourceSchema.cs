namespace Ruoyu.Study.Student.Database;

/// <summary>
/// The managed-source integration with the former Mistake service (cursor scan, processed-image removal,
/// returned-operation receipts, source snapshots and handoff receipts) is retired: Emenda dropped its side in
/// Emenda #23. <see cref="DropSql"/> removes the tables, guards and scan fence, and refuses to run while a
/// retired table still holds a row so that no integration history is discarded silently. It is idempotent so
/// startup can also converge a database whose migration history was stamped.
/// </summary>
internal static class RetiredMistakeSourceSchema
{
    internal const string DropSql = """
        LOCK TABLE image_upload_record IN ACCESS EXCLUSIVE MODE;
        DO $body$
        DECLARE retired text; populated boolean;
        BEGIN
          FOREACH retired IN ARRAY ARRAY['source_handoff_receipt','upload_source_snapshot','returned_record_operation','upload_record_removal_tombstone'] LOOP
            IF to_regclass('public.' || retired) IS NOT NULL THEN
              EXECUTE format('LOCK TABLE %I IN ACCESS EXCLUSIVE MODE', retired);
              EXECUTE format('SELECT EXISTS(SELECT 1 FROM %I)', retired) INTO populated;
              IF populated THEN
                RAISE EXCEPTION 'Retired Mistake source table % still holds rows; archive and empty it before upgrading.', retired;
              END IF;
            END IF;
          END LOOP;
        END $body$;
        DROP TRIGGER IF EXISTS trg_acquired_upload_source ON image_upload_record;
        DROP TRIGGER IF EXISTS trg_active_source_truncate ON image_upload_record;
        DROP TABLE IF EXISTS source_handoff_receipt;
        DROP TABLE IF EXISTS upload_source_snapshot;
        DROP TABLE IF EXISTS returned_record_operation;
        DROP TABLE IF EXISTS upload_record_removal_tombstone;
        DROP FUNCTION IF EXISTS guard_acquired_upload_source(), guard_active_source_truncate(),
          guard_source_handoff_receipt(), guard_handoff_receipt_result(), guard_upload_source_snapshot(),
          handoff_snapshot_projection(text), handoff_snapshot_paths(text), handoff_projection(text),
          handoff_payload(uuid,uuid,uuid,text,text,text), handoff_encode(text[]);
        DROP TRIGGER IF EXISTS trg_processing_entered_at ON image_upload_record;
        DROP FUNCTION IF EXISTS set_processing_entered_at();
        DROP INDEX IF EXISTS "IX_image_upload_record_status_created_at_id";
        ALTER TABLE image_upload_record DROP COLUMN IF EXISTS processing_entered_at;
        """;

    /// <summary>Recreates the empty retired schema exactly as the previous migrations left it.</summary>
    internal static readonly string RestoreSql = """
        ALTER TABLE image_upload_record ADD COLUMN processing_entered_at timestamp with time zone NULL;
        UPDATE image_upload_record SET processing_entered_at = clock_timestamp() WHERE status = 2;
        CREATE FUNCTION set_processing_entered_at() RETURNS trigger LANGUAGE plpgsql AS $body$
        BEGIN
            IF TG_OP = 'INSERT' THEN
                IF NEW.status = 2 THEN NEW.processing_entered_at := clock_timestamp(); END IF;
            ELSIF NEW.status = 2 AND OLD.status IS DISTINCT FROM 2 THEN
                NEW.processing_entered_at := clock_timestamp();
            ELSIF NEW.status IS DISTINCT FROM 2 THEN
                NEW.processing_entered_at := NULL;
            END IF;
            RETURN NEW;
        END
        $body$;
        CREATE TRIGGER trg_processing_entered_at
            BEFORE INSERT OR UPDATE OF status ON image_upload_record
            FOR EACH ROW EXECUTE FUNCTION set_processing_entered_at();
        CREATE INDEX "IX_image_upload_record_status_created_at_id" ON image_upload_record (status, created_at, id);
        CREATE TABLE returned_record_operation (
            operation_id character varying(128) NOT NULL,
            student_id character varying(36) NOT NULL,
            payload_digest character varying(64) NOT NULL,
            upload_record_id uuid NOT NULL,
            created_at timestamp with time zone NOT NULL,
            CONSTRAINT "PK_returned_record_operation" PRIMARY KEY (operation_id)
        );
        CREATE TABLE upload_record_removal_tombstone (
            record_id uuid NOT NULL,
            removed_at timestamp with time zone NOT NULL,
            removed_image_count integer NOT NULL,
            CONSTRAINT "PK_upload_record_removal_tombstone" PRIMARY KEY (record_id)
        );
        """ + UploadSourceSnapshotSchema.Sql + SourceHandoffSchema.Sql;
}
