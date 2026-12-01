namespace Ruoyu.Study.Student.Database;

/// <summary>Mirrors accepted legacy elapsed-time sessions without inventing content-time passes.</summary>
internal static class LegacyListeningCalendarSchema
{
    private const string MirrorSql = """
        INSERT INTO textbook_listening_pass AS p
          (id,student_id,visit_id,document_id,scope_node_id,node_id,audio_id,
           document_title,scope_path,node_path,file_name,duration_ms,listened_ms,covered_ms,
           completed,started_at,updated_at,legacy_session_id)
        SELECT gen_random_uuid(),s.student_id,s.visit_id,s.document_id,s.scope_node_id,s.node_id,s.audio_id,
          s.document_title,s.scope_path,s.node_path,s.file_name,s.duration_ms,s.listened_ms,0,
          s.completed,s.started_at,s.updated_at,s.id
        FROM textbook_listening_session s CROSS JOIN listening_calendar_epoch e
        WHERE s.started_at >= e.started_at
        """;

    private const string MergeSql = """
        ON CONFLICT (legacy_session_id) DO UPDATE SET
          listened_ms=GREATEST(p.listened_ms,EXCLUDED.listened_ms),
          duration_ms=COALESCE(p.duration_ms,EXCLUDED.duration_ms),
          completed=p.completed OR EXCLUDED.completed,
          updated_at=GREATEST(p.updated_at,EXCLUDED.updated_at)
        WHERE p.listened_ms < EXCLUDED.listened_ms
           OR (p.duration_ms IS NULL AND EXCLUDED.duration_ms IS NOT NULL)
           OR (NOT p.completed AND EXCLUDED.completed)
           OR p.updated_at < EXCLUDED.updated_at;
        """;

    internal const string Sql = """
        SET LOCAL lock_timeout='5s';
        ALTER TABLE textbook_listening_pass ADD COLUMN IF NOT EXISTS legacy_session_id uuid
          REFERENCES textbook_listening_session(id) ON DELETE CASCADE;
        CREATE UNIQUE INDEX IF NOT EXISTS ux_listening_pass_legacy_session ON textbook_listening_pass(legacy_session_id);
        ALTER TABLE textbook_listening_pass ALTER COLUMN duration_ms DROP NOT NULL;
        ALTER TABLE textbook_listening_pass DROP CONSTRAINT IF EXISTS textbook_listening_pass_check;
        DO $$ BEGIN
          IF NOT EXISTS (SELECT 1 FROM pg_constraint WHERE conrelid='textbook_listening_pass'::regclass
                         AND conname='ck_listening_pass_source_bounds') THEN
            ALTER TABLE textbook_listening_pass ADD CONSTRAINT ck_listening_pass_source_bounds
              CHECK (listened_ms >= 0 AND (legacy_session_id IS NOT NULL
                     OR (duration_ms IS NOT NULL AND listened_ms <= duration_ms)));
          END IF;
        END $$;
        CREATE OR REPLACE VIEW textbook_listening_valid_pass AS
          SELECT p.* FROM textbook_listening_pass p
          WHERE (p.legacy_session_id IS NULL AND
                 ((p.duration_ms >= 20000 AND p.listened_ms >= 20000)
                  OR (p.duration_ms < 20000 AND p.completed AND p.covered_ms >= p.duration_ms)))
             OR (p.legacy_session_id IS NOT NULL AND EXISTS
                 (SELECT 1 FROM textbook_listening_effective_session s
                  WHERE s.id=p.legacy_session_id AND s.effective));
        CREATE OR REPLACE FUNCTION mirror_legacy_listening_calendar() RETURNS trigger LANGUAGE plpgsql AS $$
        BEGIN
        """ + "\n" + MirrorSql + " AND s.id=NEW.id\n" + MergeSql + """
        RETURN NEW;
        END $$;
        CREATE OR REPLACE TRIGGER mirror_legacy_listening_calendar
          AFTER INSERT OR UPDATE ON textbook_listening_session
          FOR EACH ROW EXECUTE FUNCTION mirror_legacy_listening_calendar();
        """ + "\n" + MirrorSql + "\n" + MergeSql;

    internal const string Down = """
        SET LOCAL lock_timeout='5s';
        LOCK TABLE textbook_listening_session, textbook_listening_pass IN ACCESS EXCLUSIVE MODE;
        DO $$ BEGIN
          IF EXISTS (SELECT 1 FROM textbook_listening_pass WHERE legacy_session_id IS NOT NULL) THEN
            RAISE EXCEPTION 'Legacy listening calendar records prevent schema downgrade.';
          END IF;
        END $$;
        DROP TRIGGER IF EXISTS mirror_legacy_listening_calendar ON textbook_listening_session;
        DROP FUNCTION IF EXISTS mirror_legacy_listening_calendar();
        DROP VIEW IF EXISTS textbook_listening_valid_pass;
        ALTER TABLE textbook_listening_pass DROP CONSTRAINT IF EXISTS ck_listening_pass_source_bounds;
        ALTER TABLE textbook_listening_pass DROP COLUMN legacy_session_id;
        ALTER TABLE textbook_listening_pass ALTER COLUMN duration_ms SET NOT NULL;
        ALTER TABLE textbook_listening_pass ADD CONSTRAINT textbook_listening_pass_check
          CHECK (listened_ms BETWEEN 0 AND duration_ms);
        """ + "\n" + ListeningCalendarSchema.Sql;
}
