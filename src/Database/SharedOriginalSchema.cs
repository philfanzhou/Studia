namespace Ruoyu.Study.Student.Database;

internal static class SharedOriginalSchema
{
    internal const string Sql = """
        CREATE TABLE IF NOT EXISTS shared_original (
          image_id uuid PRIMARY KEY DEFAULT gen_random_uuid(), student_id varchar(36) NOT NULL,
          sha256 varchar(64) NOT NULL, object_key text NOT NULL UNIQUE,
          mime_type text NOT NULL, byte_length integer NOT NULL CHECK (byte_length > 0),
          UNIQUE(student_id, sha256));
        CREATE TABLE IF NOT EXISTS original_hold (
          image_id uuid NOT NULL REFERENCES shared_original(image_id),
          kind text NOT NULL CHECK (kind IN ('chat','emenda-job')), owner_id uuid NOT NULL,
          PRIMARY KEY(image_id, kind, owner_id));
        """;
}
