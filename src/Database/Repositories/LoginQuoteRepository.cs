using System.Data.Common;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using Ruoyu.Study.Student.Domain.Models;
using Ruoyu.Study.Student.Domain.Repositories;

namespace Ruoyu.Study.Student.Database.Repositories;

public sealed class LoginQuoteRepository(StudentDbContext db) : ILoginQuoteRepository
{
    public Task<IReadOnlyList<LoginQuote>> ListAsync(CancellationToken ct) =>
        WithCommandAsync<IReadOnlyList<LoginQuote>>(
            "SELECT id, text, enabled, source, created_at FROM login_quote ORDER BY created_at DESC, text",
            async command =>
            {
                await using var row = await command.ExecuteReaderAsync(ct);
                var quotes = new List<LoginQuote>();
                while (await row.ReadAsync(ct))
                    quotes.Add(new(row.GetGuid(0), row.GetString(1), row.GetBoolean(2), row.GetString(3), row.GetFieldValue<DateTimeOffset>(4)));
                return quotes;
            }, ct);

    public Task<string?> RandomEnabledAsync(CancellationToken ct) =>
        WithCommandAsync<string?>("SELECT text FROM login_quote WHERE enabled ORDER BY random() LIMIT 1",
            async command => await command.ExecuteScalarAsync(ct) as string, ct);

    public Task<IReadOnlyList<LoginQuote>> AddAsync(IReadOnlyList<string> texts, string source, DateTimeOffset now, CancellationToken ct)
    {
        // One statement: the whole batch is added or nothing is, and concurrent adds of a line skip it.
        return WithCommandAsync<IReadOnlyList<LoginQuote>>("""
            INSERT INTO login_quote(id, text, enabled, source, created_at)
            SELECT gen_random_uuid(), t.text, true, @source, @now FROM unnest(@texts) AS t(text)
            ON CONFLICT (text) DO NOTHING
            RETURNING id, text
            """, async command =>
        {
            command.Parameters.Add(new NpgsqlParameter("texts", texts.ToArray()));
            command.Parameters.Add(new NpgsqlParameter("source", source));
            command.Parameters.Add(new NpgsqlParameter("now", now));
            await using var row = await command.ExecuteReaderAsync(ct);
            var added = new List<LoginQuote>();
            while (await row.ReadAsync(ct)) added.Add(new(row.GetGuid(0), row.GetString(1), true, source, now));
            return added;
        }, ct);
    }

    public async Task<bool> SetEnabledAsync(Guid id, bool enabled, CancellationToken ct)
        => await db.Database.ExecuteSqlInterpolatedAsync($"UPDATE login_quote SET enabled = {enabled} WHERE id = {id}", ct) == 1;

    public async Task<bool> DeleteAsync(Guid id, CancellationToken ct)
        => await db.Database.ExecuteSqlInterpolatedAsync($"DELETE FROM login_quote WHERE id = {id}", ct) == 1;

    private async Task<T> WithCommandAsync<T>(string sql, Func<DbCommand, Task<T>> read, CancellationToken ct)
    {
        await db.Database.OpenConnectionAsync(ct);
        try
        {
            await using var command = db.Database.GetDbConnection().CreateCommand();
            command.CommandText = sql;
            return await read(command);
        }
        finally { await db.Database.CloseConnectionAsync(); }
    }
}
