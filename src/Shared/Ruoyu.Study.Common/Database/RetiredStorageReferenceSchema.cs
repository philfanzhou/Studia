namespace Ruoyu.Study.Common.Database;

/// <summary>
/// SQL for historical Student migrations and Student and Homework startup cleanup
/// of the retired StorageReferences v1 snapshot table (ADR-0030 step 4).
/// </summary>
public static class RetiredStorageReferenceSchema
{
    private const string GuardBody = """
        BEGIN
          IF TG_OP='DELETE' AND OLD.expires_at <= clock_timestamp() THEN RETURN OLD; END IF;
          RAISE EXCEPTION 'reference_snapshot_immutable';
        END
        """;
    public static readonly string Sql = """
        CREATE TABLE IF NOT EXISTS storage_reference_snapshot (
          snapshot_id uuid NOT NULL,
          requester text NOT NULL,
          provider text NOT NULL,
          version text NOT NULL,
          created_at timestamp with time zone NOT NULL,
          expires_at timestamp with time zone NOT NULL,
          coverage text NOT NULL,
          keys jsonb NOT NULL,
          entry_count integer NOT NULL,
          sha256 text NOT NULL,
          CONSTRAINT "PK_storage_reference_snapshot" PRIMARY KEY(snapshot_id)
        );
        CREATE INDEX IF NOT EXISTS "IX_storage_reference_snapshot_expiry" ON storage_reference_snapshot(expires_at);
        """ + $"""
        CREATE OR REPLACE FUNCTION guard_storage_reference_snapshot() RETURNS trigger LANGUAGE plpgsql AS $body$
        {GuardBody}
        $body$;
        DROP TRIGGER IF EXISTS trg_reference_snapshot ON storage_reference_snapshot;
        CREATE TRIGGER trg_reference_snapshot BEFORE UPDATE OR DELETE ON storage_reference_snapshot
          FOR EACH ROW EXECUTE FUNCTION guard_storage_reference_snapshot();
        DROP TRIGGER IF EXISTS trg_reference_snapshot_truncate ON storage_reference_snapshot;
        CREATE TRIGGER trg_reference_snapshot_truncate BEFORE TRUNCATE ON storage_reference_snapshot
          FOR EACH STATEMENT EXECUTE FUNCTION guard_storage_reference_snapshot();
        """;

    public const string DownSql = """
        DO $body$ BEGIN
          IF EXISTS(SELECT 1 FROM storage_reference_snapshot) THEN RAISE EXCEPTION 'nonempty_reference_snapshot_downgrade'; END IF;
        END $body$;
        DROP TABLE storage_reference_snapshot;
        DROP FUNCTION guard_storage_reference_snapshot();
        """;

    /// <summary>Drops the table and its guard function if they exist; snapshots are not business data.</summary>
    public const string DropSql = """
        DROP TABLE IF EXISTS storage_reference_snapshot;
        DROP FUNCTION IF EXISTS guard_storage_reference_snapshot();
        """;
}
