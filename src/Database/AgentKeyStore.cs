using System.Security.Cryptography;
using System.Text;
using Microsoft.EntityFrameworkCore;

namespace Ruoyu.Study.Student.Database;

public sealed record AgentKey(Guid Id, string Name, string[] Protocols, Guid[] Students, int[] Subjects,
    string[] Permissions, DateTime CreatedAt, DateTime? ExpiresAt, DateTime? LastUsedAt, DateTime? RevokedAt)
{
    public bool Has(string permission) => Permissions.Contains(permission);
}

public sealed class AgentKeyStore(StudentDbContext db)
{
    internal const string Schema = """
        CREATE TABLE IF NOT EXISTS agent_key (
            id uuid PRIMARY KEY, name varchar(100) NOT NULL,
            digest bytea NOT NULL UNIQUE CHECK (octet_length(digest)=32),
            protocols text[] NOT NULL, subjects integer[] NOT NULL, permissions text[] NOT NULL,
            created_at timestamptz NOT NULL DEFAULT now(), expires_at timestamptz,
            last_used_at timestamptz, revoked_at timestamptz
        );
        CREATE TABLE IF NOT EXISTS agent_key_student (
            key_id uuid NOT NULL REFERENCES agent_key(id) ON DELETE CASCADE,
            student_id uuid NOT NULL REFERENCES student_profile(id) ON DELETE CASCADE,
            PRIMARY KEY (key_id,student_id)
        );
        CREATE INDEX IF NOT EXISTS ix_agent_key_student ON agent_key_student(student_id);
        """;

    public const string Prefix = "studia_";
    private static byte[] Digest(string token) => SHA256.HashData(Encoding.UTF8.GetBytes(token));

    public async Task<(Guid Id, string Token)> IssueAsync(string name, string[] protocols, Guid[] students,
        int[] subjects, string[] permissions, DateTimeOffset? expiresAt, CancellationToken ct)
    {
        var id = Guid.NewGuid();
        var token = Prefix + Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(32));
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await db.Database.ExecuteSqlAsync($"""
            INSERT INTO agent_key (id,name,digest,protocols,subjects,permissions,expires_at)
            VALUES ({id},{name},{Digest(token)},{protocols},{subjects},{permissions},{expiresAt?.UtcDateTime})
            """, ct);
        await db.Database.ExecuteSqlAsync($"""
            INSERT INTO agent_key_student (key_id,student_id) SELECT {id},unnest({students})
            """, ct);
        await tx.CommitAsync(ct);
        return (id, token);
    }

    public Task<int> RevokeAsync(Guid id, CancellationToken ct) =>
        db.Database.ExecuteSqlAsync($"UPDATE agent_key SET revoked_at=now() WHERE id={id} AND revoked_at IS NULL", ct);

    // Never project the credential digest into application responses.
    public Task<List<AgentKey>> ListAsync(int page, CancellationToken ct) =>
        db.Database.SqlQuery<AgentKey>($"""
            SELECT id AS "Id",name AS "Name",protocols AS "Protocols",subjects AS "Subjects",permissions AS "Permissions",
                created_at AS "CreatedAt", expires_at AS "ExpiresAt",last_used_at AS "LastUsedAt",revoked_at AS "RevokedAt",
                ARRAY(SELECT student_id FROM agent_key_student WHERE key_id=k.id ORDER BY student_id) AS "Students"
            FROM agent_key k ORDER BY created_at DESC,id LIMIT 21 OFFSET {(page-1)*20}
            """).ToListAsync(ct);

    public async Task<AgentKey?> AuthenticateAsync(string token, string protocol, CancellationToken ct)
    {
        if (token.Length != Prefix.Length + 64 || !token.StartsWith(Prefix, StringComparison.Ordinal)) return null;
        var rows = await db.Database.SqlQuery<AgentKey>($"""
            UPDATE agent_key k SET last_used_at=clock_timestamp()
            WHERE digest={Digest(token)} AND {protocol}=ANY(protocols) AND revoked_at IS NULL
                AND (expires_at IS NULL OR expires_at>clock_timestamp())
                AND EXISTS (SELECT FROM agent_key_student WHERE key_id=k.id)
            RETURNING id AS "Id",name AS "Name",protocols AS "Protocols",subjects AS "Subjects",permissions AS "Permissions",
                created_at AS "CreatedAt", expires_at AS "ExpiresAt",last_used_at AS "LastUsedAt",revoked_at AS "RevokedAt",
                ARRAY(SELECT student_id FROM agent_key_student WHERE key_id=k.id) AS "Students"
            """).ToListAsync(ct);
        return rows.SingleOrDefault();
    }
}
