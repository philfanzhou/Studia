namespace Ruoyu.Study.Student.Database;

/// <summary>The student sign-in page's rotation pool of motivational lines.</summary>
internal static class LoginQuoteSchema
{
    internal const string Sql = """
        CREATE TABLE IF NOT EXISTS login_quote (
          id uuid PRIMARY KEY,
          text varchar(40) NOT NULL,
          enabled boolean NOT NULL DEFAULT true,
          source varchar(16) NOT NULL CHECK (source IN ('ai', 'manual')),
          created_at timestamptz NOT NULL);
        CREATE UNIQUE INDEX IF NOT EXISTS ux_login_quote_text ON login_quote(text);
        """;
}
