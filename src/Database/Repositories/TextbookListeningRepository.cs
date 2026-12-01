using Microsoft.EntityFrameworkCore;
using Npgsql;
using NpgsqlTypes;
using Ruoyu.Study.Student.Domain.Models;
using Ruoyu.Study.Student.Domain.Repositories;

namespace Ruoyu.Study.Student.Database.Repositories;

public sealed class TextbookListeningRepository(StudentDbContext dbContext) : ITextbookListeningRepository
{
    public async Task<TextbookListeningSession?> FindAsync(Guid id, CancellationToken cancellationToken = default)
    {
        var row = await dbContext.TextbookListeningSessions.AsNoTracking().SingleOrDefaultAsync(e => e.Id == id, cancellationToken);
        return row is null ? null : new TextbookListeningSession(row.Id, row.VisitId, row.StudentId, row.DocumentId, row.ScopeNodeId, row.NodeId,
            row.AudioId, new(row.DocumentTitle, row.ScopePath, row.NodePath, row.LevelName, row.FileName),
            new(row.ListenedMs, row.MaxPositionMs, row.DurationMs, row.Completed), row.StartedAt, row.UpdatedAt);
    }

    public async Task<TextbookListeningInsertResult> TryAddAsync(TextbookListeningSession session, CancellationToken cancellationToken = default)
    {
        try
        {
            var inserted = await dbContext.Database.ExecuteSqlInterpolatedAsync($"""
                INSERT INTO textbook_listening_session (id, visit_id, student_id, document_id, scope_node_id, node_id, audio_id,
                  document_title, scope_path, node_path, level_name, file_name, listened_ms, max_position_ms, duration_ms, completed,
                  started_at, updated_at)
                VALUES ({session.Id}, {session.VisitId}, {session.StudentId}, {session.DocumentId}, {session.ScopeNodeId}, {session.NodeId},
                  {session.AudioId}, {session.Snapshot.DocumentTitle}, {session.Snapshot.ScopePath}, {session.Snapshot.NodePath},
                  {session.Snapshot.LevelName}, {session.Snapshot.FileName}, {session.Progress.ListenedMs}, {session.Progress.MaxPositionMs},
                  {Bigint(session.Progress.DurationMs)}, {session.Progress.Completed}, {session.StartedAt}, {session.UpdatedAt})
                ON CONFLICT (id) DO NOTHING
                """, cancellationToken);
            return inserted == 1 ? TextbookListeningInsertResult.Inserted : TextbookListeningInsertResult.AlreadyExists;
        }
        catch (PostgresException error) when (error.SqlState == PostgresErrorCodes.ForeignKeyViolation)
        {
            return TextbookListeningInsertResult.StudentMissing;
        }
    }

    public async Task<bool> UpdateProgressAsync(Guid id, TextbookListeningProgress progress, DateTimeOffset now, long toleranceMs,
        CancellationToken cancellationToken = default)
    {
        // One statement keeps concurrent or out-of-order reports monotonic without a read-modify-write race.
        var updated = await dbContext.Database.ExecuteSqlInterpolatedAsync($"""
            UPDATE textbook_listening_session SET
              listened_ms = GREATEST(listened_ms, LEAST({progress.ListenedMs},
                (EXTRACT(EPOCH FROM ({now} - started_at)) * 1000)::bigint + {toleranceMs})),
              max_position_ms = GREATEST(max_position_ms, {progress.MaxPositionMs}),
              duration_ms = COALESCE(duration_ms, {Bigint(progress.DurationMs)}),
              completed = completed OR {progress.Completed},
              updated_at = {now}
            WHERE id = {id}
            """, cancellationToken);
        return updated == 1;
    }

    private static NpgsqlParameter Bigint(long? value) => new() { NpgsqlDbType = NpgsqlDbType.Bigint, Value = value is { } number ? number : DBNull.Value };
}
