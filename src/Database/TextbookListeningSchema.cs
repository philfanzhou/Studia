namespace Ruoyu.Study.Student.Database;

/// <summary>
/// ADR-0022 听课记录：textbook_listening_session 表与有效收听视图（幂等）。
/// EF 迁移、盖章库补表与 DatabaseInitializer 双轨共用。视图每次启动 CREATE OR REPLACE，
/// 规则：同一次进入（visit）累计实际播放不足 30 秒的全部无效；单条录音播放不足 5 秒也无效。
/// Down 删除视图和表（丢失全部听课记录），执行前按 docs/database/migrations.md 先停写备份。
/// </summary>
internal static class TextbookListeningSchema
{
    internal const string TableSql = """
        CREATE TABLE IF NOT EXISTS textbook_listening_session (
          id uuid NOT NULL,
          visit_id uuid NOT NULL,
          student_id uuid NOT NULL,
          document_id uuid NOT NULL,
          scope_node_id uuid NOT NULL,
          node_id uuid NOT NULL,
          audio_id uuid NOT NULL,
          document_title text NOT NULL,
          scope_path text NOT NULL,
          node_path text NOT NULL,
          level_name text NOT NULL,
          file_name text NOT NULL,
          listened_ms bigint NOT NULL,
          max_position_ms bigint NOT NULL,
          duration_ms bigint NULL,
          completed boolean NOT NULL,
          started_at timestamp with time zone NOT NULL,
          updated_at timestamp with time zone NOT NULL,
          CONSTRAINT "PK_textbook_listening_session" PRIMARY KEY (id),
          CONSTRAINT "FK_textbook_listening_session_student_profile_student_id"
            FOREIGN KEY (student_id) REFERENCES student_profile (id) ON DELETE CASCADE
        );
        CREATE INDEX IF NOT EXISTS "IX_textbook_listening_session_student_id_started_at"
          ON textbook_listening_session (student_id, started_at);
        CREATE INDEX IF NOT EXISTS "IX_textbook_listening_session_visit_id"
          ON textbook_listening_session (visit_id);
        """;

    internal const string ViewSql = """
        CREATE OR REPLACE VIEW textbook_listening_effective_session AS
        SELECT s.id, s.visit_id, s.student_id, s.document_id, s.scope_node_id, s.node_id, s.audio_id,
               s.document_title, s.scope_path, s.node_path, s.level_name, s.file_name,
               s.listened_ms, s.max_position_ms, s.duration_ms, s.completed, s.started_at, s.updated_at,
               v.visit_listened_ms,
               (s.listened_ms >= 5000 AND v.visit_listened_ms >= 30000) AS effective
        FROM textbook_listening_session s
        JOIN (SELECT visit_id, student_id, sum(listened_ms) AS visit_listened_ms
              FROM textbook_listening_session GROUP BY visit_id, student_id) v
          ON v.visit_id = s.visit_id AND v.student_id = s.student_id;
        """;

    internal const string Sql = TableSql + "\n" + ViewSql;

    internal const string Down = """
        DROP VIEW IF EXISTS textbook_listening_effective_session;
        DROP TABLE IF EXISTS textbook_listening_session;
        """;
}
