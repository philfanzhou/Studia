namespace Ruoyu.Study.Student.Database;

/// <summary>Versioned content-time passes; legacy elapsed-time sessions remain untouched.</summary>
internal static class ListeningCalendarSchema
{
    internal const string Sql = """
        CREATE TABLE IF NOT EXISTS listening_calendar_epoch (
          id boolean PRIMARY KEY DEFAULT true CHECK(id), started_at timestamptz NOT NULL DEFAULT now());
        INSERT INTO listening_calendar_epoch(id) VALUES(true) ON CONFLICT DO NOTHING;
        CREATE TABLE IF NOT EXISTS textbook_listening_pass (
          id uuid PRIMARY KEY, student_id uuid NOT NULL REFERENCES student_profile(id) ON DELETE CASCADE,
          visit_id uuid NOT NULL, document_id uuid NOT NULL, scope_node_id uuid NOT NULL,
          node_id uuid NOT NULL, audio_id uuid NOT NULL,
          document_title text NOT NULL, scope_path text NOT NULL, node_path text NOT NULL,
          file_name text NOT NULL, duration_ms bigint NOT NULL CHECK(duration_ms > 0),
          listened_ms bigint NOT NULL DEFAULT 0, covered_ms bigint NOT NULL DEFAULT 0,
          completed boolean NOT NULL DEFAULT false, started_at timestamptz NOT NULL, updated_at timestamptz NOT NULL,
          CHECK(listened_ms BETWEEN 0 AND duration_ms), CHECK(covered_ms BETWEEN 0 AND listened_ms));
        CREATE INDEX IF NOT EXISTS ix_textbook_listening_pass_student_started ON textbook_listening_pass(student_id, started_at);
        CREATE OR REPLACE VIEW textbook_listening_valid_pass AS
          SELECT * FROM textbook_listening_pass
          WHERE (duration_ms >= 20000 AND listened_ms >= 20000)
             OR (duration_ms < 20000 AND completed AND covered_ms >= duration_ms);
        """;
}
