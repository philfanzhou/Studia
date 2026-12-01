using System.Data.Common;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using Ruoyu.Study.Common.Learning;
using Ruoyu.Study.Student.Domain.Models;
using Ruoyu.Study.Student.Domain.Repositories;

namespace Ruoyu.Study.Student.Database.Repositories;

public sealed class ListeningCalendarRepository(StudentDbContext db) : IListeningCalendarRepository
{
    private async Task<T> QueryAsync<T>(string sql, Func<DbCommand, Task<T>> read, CancellationToken ct,
        params (string Name, object Value)[] args)
    {
        await db.Database.OpenConnectionAsync(ct);
        try
        {
            await using var command = db.Database.GetDbConnection().CreateCommand();
            command.CommandText = sql;
            foreach (var (name, value) in args) command.Parameters.Add(new NpgsqlParameter(name, value));
            return await read(command).ConfigureAwait(false);
        }
        finally { await db.Database.CloseConnectionAsync().ConfigureAwait(false); }
    }
    public async Task<ListeningCalendar.Pass?> FindAsync(Guid id, CancellationToken ct)
    {
        return await QueryAsync<ListeningCalendar.Pass?>("SELECT id,student_id,visit_id,document_id,scope_node_id,node_id,audio_id,duration_ms,listened_ms,covered_ms,completed,started_at,legacy_session_id FROM textbook_listening_pass WHERE id=@id", async cmd =>
        {
            await using var row = await cmd.ExecuteReaderAsync(ct);
            return !await row.ReadAsync(ct) ? null : new(row.GetGuid(0), row.GetGuid(1), row.GetGuid(2), row.GetGuid(3), row.GetGuid(4), row.GetGuid(5), row.GetGuid(6),
                row.IsDBNull(7) ? null : row.GetInt64(7), row.GetInt64(8), row.GetInt64(9), row.GetBoolean(10), row.GetFieldValue<DateTimeOffset>(11),
                row.IsDBNull(12) ? null : row.GetGuid(12));
        }, ct, ("id", id));
    }
    public async Task InsertAsync(ListeningCalendar.Pass pass, TextbookListeningSnapshot snapshot, CancellationToken ct)
    {
        await db.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO textbook_listening_pass(id,student_id,visit_id,document_id,scope_node_id,node_id,audio_id,
              document_title,scope_path,node_path,file_name,duration_ms,started_at,updated_at)
            VALUES({pass.Id},{pass.StudentId},{pass.VisitId},{pass.DocumentId},{pass.ScopeNodeId},{pass.NodeId},{pass.AudioId},
              {snapshot.DocumentTitle},{snapshot.ScopePath},{snapshot.NodePath},{snapshot.FileName},{pass.DurationMs},{pass.StartedAt},{pass.StartedAt})
            ON CONFLICT(id) DO NOTHING
            """, ct);
    }
    public async Task UpdateAsync(Guid id, long listenedMs, long coveredMs, bool completed, DateTimeOffset now, CancellationToken ct)
    {
        // Two-times playback is supported; each pass is bounded by both duration and server elapsed time.
        await db.Database.ExecuteSqlInterpolatedAsync($"""
            UPDATE textbook_listening_pass SET
              listened_ms=GREATEST(listened_ms,LEAST({listenedMs},duration_ms,(EXTRACT(EPOCH FROM ({now}-started_at))*2000)::bigint+1000)),
              covered_ms=GREATEST(covered_ms,LEAST({coveredMs},{listenedMs},duration_ms,(EXTRACT(EPOCH FROM ({now}-started_at))*2000)::bigint+1000)),
              completed=completed OR {completed}, updated_at=GREATEST(updated_at,{now}) WHERE id={id} AND legacy_session_id IS NULL
            """, ct);
    }
    public async Task<DateOnly?> TrackingFromAsync(Guid student, CancellationToken ct)
    {
        return await QueryAsync<DateOnly?>("SELECT GREATEST(e.started_at,s.created_at) FROM listening_calendar_epoch e CROSS JOIN student_profile s WHERE s.id=@student", async cmd =>
        {
            var instant = await cmd.ExecuteScalarAsync(ct);
            return instant is DateTime date ? LearningDay.From(new DateTimeOffset(DateTime.SpecifyKind(date, DateTimeKind.Utc))) : null;
        }, ct, ("student", student));
    }
    public async Task<IReadOnlyDictionary<DateOnly, long>> TotalsAsync(Guid student, DateOnly from, DateOnly to, CancellationToken ct)
    {
        return await QueryAsync<IReadOnlyDictionary<DateOnly, long>>("SELECT ((started_at AT TIME ZONE 'UTC') + INTERVAL '8 hours')::date,sum(listened_ms)::bigint FROM textbook_listening_valid_pass WHERE student_id=@student AND started_at>=@start AND started_at<@end GROUP BY 1", async cmd =>
        {
            await using var rows = await cmd.ExecuteReaderAsync(ct); var result = new Dictionary<DateOnly, long>();
            while (await rows.ReadAsync(ct)) result.Add(rows.GetFieldValue<DateOnly>(0), rows.GetInt64(1));
            return result;
        }, ct,
            ("student", student), ("start", LearningDay.Start(from).ToUniversalTime()), ("end", LearningDay.Start(to.AddDays(1)).ToUniversalTime()));
    }
    public async Task<(long Count, long TotalMs, IReadOnlyList<ListeningCalendar.Entry> Items)> DetailsAsync(Guid student, DateOnly date, int page, int size, CancellationToken ct)
    {
        var args = new (string, object)[] { ("student", student), ("start", LearningDay.Start(date).ToUniversalTime()), ("end", LearningDay.Start(date.AddDays(1)).ToUniversalTime()), ("skip", (long)(page - 1) * size), ("size", size) };
        // A single MVCC snapshot keeps page rows, count, total and check-in consistent during live reports.
        return await QueryAsync<(long Count, long TotalMs, IReadOnlyList<ListeningCalendar.Entry> Items)>("""
            WITH valid AS MATERIALIZED (
              SELECT * FROM textbook_listening_valid_pass
              WHERE student_id=@student AND started_at>=@start AND started_at<@end
            )
            SELECT totals.count,totals.ms,p.id,p.started_at,p.document_title,p.scope_path,p.node_path,p.file_name,p.listened_ms
            FROM (SELECT count(*) AS count,COALESCE(sum(listened_ms),0)::bigint AS ms FROM valid) totals
            LEFT JOIN LATERAL (SELECT * FROM valid ORDER BY started_at DESC,id LIMIT @size OFFSET @skip) p ON true
            ORDER BY p.started_at DESC,p.id
            """, async cmd =>
        {
            await using var rows = await cmd.ExecuteReaderAsync(ct);
            long count = 0, total = 0;
            var items = new List<ListeningCalendar.Entry>();
            while (await rows.ReadAsync(ct))
            {
                count = rows.GetInt64(0); total = rows.GetInt64(1);
                if (!rows.IsDBNull(2)) items.Add(new(rows.GetGuid(2), rows.GetFieldValue<DateTimeOffset>(3), rows.GetString(4),
                    rows.GetString(5), rows.GetString(6), rows.GetString(7), rows.GetInt64(8)));
            }
            return (count, total, items);
        }, ct, args);
    }
}
