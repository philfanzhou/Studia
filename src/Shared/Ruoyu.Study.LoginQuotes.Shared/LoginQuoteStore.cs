using System.Data.Common;
using Microsoft.EntityFrameworkCore;

namespace Ruoyu.Study.LoginQuotes;

/// <summary>One line of a Portal's sign-in rotation pool, stored in that Portal's own database.</summary>
public sealed class LoginQuoteEntity
{
    public Guid Id { get; set; }
    public string Text { get; set; } = string.Empty;
    public bool Enabled { get; set; } = true;
    public string Source { get; set; } = LoginQuoteText.SourceManual;
    public DateTimeOffset CreatedAt { get; set; }
}

public sealed record LoginQuoteItem(Guid Id, string Text, bool Enabled, string Source, DateTimeOffset CreatedAt);

public static class LoginQuoteModel
{
    public const string TableName = "login_quote";

    /// <summary>
    /// The table as the Portals' <c>AddLoginQuotes</c> migrations create it, for
    /// <c>DatabaseInitializer</c>'s repair of a legacy database whose migrations were stamped
    /// as applied without running.
    /// </summary>
    public const string CreateTableSql = """
        CREATE TABLE IF NOT EXISTS login_quote (
            id uuid NOT NULL CONSTRAINT "PK_login_quote" PRIMARY KEY,
            text character varying(40) NOT NULL,
            enabled boolean NOT NULL,
            source character varying(16) NOT NULL,
            created_at timestamp with time zone NOT NULL
        );
        CREATE UNIQUE INDEX IF NOT EXISTS ux_login_quote_text ON login_quote (text);
        """;

    /// <summary>Pass as <c>DatabaseInitializer.InitializeAsync</c>'s <c>getTableCreationSql</c>.</summary>
    public static string? TableCreationSql(string tableName) => tableName == TableName ? CreateTableSql : null;

    /// <summary>Maps the <c>login_quote</c> table (unique text) into a Portal's DbContext.</summary>
    public static ModelBuilder AddLoginQuotes(this ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<LoginQuoteEntity>(entity =>
        {
            entity.ToTable(TableName);
            entity.HasKey(e => e.Id);
            entity.Property(e => e.Id).HasColumnName("id").ValueGeneratedNever();
            entity.Property(e => e.Text).HasColumnName("text").HasMaxLength(LoginQuoteText.MaxLength).IsRequired();
            entity.Property(e => e.Enabled).HasColumnName("enabled");
            entity.Property(e => e.Source).HasColumnName("source").HasMaxLength(16).IsRequired();
            entity.Property(e => e.CreatedAt).HasColumnName("created_at");
            entity.HasIndex(e => e.Text).IsUnique().HasDatabaseName("ux_login_quote_text");
        });
        return modelBuilder;
    }
}

/// <summary>The pool over a Portal's own DbContext. Small by nature, so the random pick happens in memory.</summary>
public sealed class LoginQuoteStore<TContext>(TContext db) : ILoginQuoteStore where TContext : DbContext
{
    public async Task<IReadOnlyList<LoginQuoteItem>> ListAsync(CancellationToken ct)
        => await db.Set<LoginQuoteEntity>().AsNoTracking()
            .OrderByDescending(q => q.CreatedAt).ThenBy(q => q.Text)
            .Select(q => new LoginQuoteItem(q.Id, q.Text, q.Enabled, q.Source, q.CreatedAt))
            .ToListAsync(ct);

    public async Task<string?> RandomEnabledAsync(CancellationToken ct)
    {
        var texts = await db.Set<LoginQuoteEntity>().AsNoTracking().Where(q => q.Enabled).Select(q => q.Text).ToListAsync(ct);
        return texts.Count == 0 ? null : texts[Random.Shared.Next(texts.Count)];
    }

    public async Task<IReadOnlyList<LoginQuoteItem>> AddAsync(IReadOnlyList<string> texts, string source, DateTimeOffset now, CancellationToken ct)
    {
        var wanted = texts.Distinct(StringComparer.Ordinal).ToList();
        for (var attempt = 1; ; attempt++)
        {
            var present = await db.Set<LoginQuoteEntity>().Where(q => wanted.Contains(q.Text)).Select(q => q.Text).ToListAsync(ct);
            var added = wanted.Except(present, StringComparer.Ordinal)
                .Select(text => new LoginQuoteEntity { Id = Guid.NewGuid(), Text = text, Enabled = true, Source = source, CreatedAt = now })
                .ToList();
            if (added.Count == 0) return [];
            db.Set<LoginQuoteEntity>().AddRange(added);
            try
            {
                await db.SaveChangesAsync(ct);
                return added.Select(q => new LoginQuoteItem(q.Id, q.Text, q.Enabled, q.Source, q.CreatedAt)).ToList();
            }
            catch (DbUpdateException ex) when (IsUniqueViolation(ex))
            {
                // Another administrator added one of these lines at the same moment. Nothing was
                // saved: look again, so that line counts as skipped (as Student's ON CONFLICT does).
                db.ChangeTracker.Clear();
                if (attempt == MaxAddAttempts) throw new LoginQuoteConflictException();
            }
        }
    }

    private const int MaxAddAttempts = 2;

    private static bool IsUniqueViolation(DbUpdateException ex) => ex.InnerException is DbException { SqlState: "23505" };

    public async Task<bool> SetEnabledAsync(Guid id, bool enabled, CancellationToken ct)
    {
        var quote = await db.Set<LoginQuoteEntity>().FirstOrDefaultAsync(q => q.Id == id, ct);
        if (quote is null) return false;
        quote.Enabled = enabled;
        await db.SaveChangesAsync(ct);
        return true;
    }

    public async Task<bool> DeleteAsync(Guid id, CancellationToken ct)
    {
        var quote = await db.Set<LoginQuoteEntity>().FirstOrDefaultAsync(q => q.Id == id, ct);
        if (quote is null) return false;
        db.Set<LoginQuoteEntity>().Remove(quote);
        await db.SaveChangesAsync(ct);
        return true;
    }
}

public interface ILoginQuoteStore
{
    Task<IReadOnlyList<LoginQuoteItem>> ListAsync(CancellationToken ct);
    Task<string?> RandomEnabledAsync(CancellationToken ct);
    Task<IReadOnlyList<LoginQuoteItem>> AddAsync(IReadOnlyList<string> texts, string source, DateTimeOffset now, CancellationToken ct);
    Task<bool> SetEnabledAsync(Guid id, bool enabled, CancellationToken ct);
    Task<bool> DeleteAsync(Guid id, CancellationToken ct);
}

public sealed class LoginQuoteConflictException() : Exception("login_quote_conflict");
