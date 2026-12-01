using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.Logging.Abstractions;
using Ruoyu.Study.Student.Database;
using Xunit;

namespace Ruoyu.Study.Student.Domain.Tests;

/// <summary>
/// The login_quote table through migration, startup convergence and Down. Requires
/// STUDENT_SCAN_TEST_CONNECTION, like the other Student PostgreSQL suites.
/// </summary>
public sealed class LoginQuoteMigrationPostgresTests
{
    private const string Previous = "20261028000000_AddLegacyListeningCalendar";
    private const string Current = "20261107000000_AddLoginQuotes";

    [Fact]
    public async Task MigrationStartupAndDownAgreeOnTheTable()
    {
        await using var migrated = await StudentPostgresFixture.CreateAsync();
        var shape = await ShapeAsync(migrated);
        Assert.NotEqual("null", shape);

        // Startup alone, twice, converges an older database to the same table.
        await using var legacy = await StudentPostgresFixture.CreateAsync(initialize: false);
        await using (var context = legacy.Context()) await context.Database.GetService<IMigrator>().MigrateAsync(Previous);
        Assert.Equal("null", await ShapeAsync(legacy));
        await InitializeTwiceAsync(legacy);
        Assert.Equal(shape, await ShapeAsync(legacy));

        // A database stamped with the migration but missing the table is repaired by startup.
        await using (var context = legacy.Context()) await context.Database.MigrateAsync();
        Assert.Equal("1", await legacy.ScalarAsync<string>($"SELECT count(*)::text FROM \"__EFMigrationsHistory\" WHERE \"MigrationId\"='{Current}'"));
        await legacy.SqlAsync("DROP TABLE login_quote");
        await InitializeTwiceAsync(legacy);
        Assert.Equal(shape, await ShapeAsync(legacy));

        // Down drops only the pool. Step back to this migration first: later ones (the retired
        // StorageReferences table drop) change other tables on the way down.
        await using (var context = legacy.Context()) await context.Database.GetService<IMigrator>().MigrateAsync(Current);
        var others = await legacy.ScalarAsync<string>("SELECT count(*)::text FROM information_schema.tables WHERE table_schema='public' AND table_name<>'login_quote'");
        await using (var context = legacy.Context()) await context.Database.GetService<IMigrator>().MigrateAsync(Previous);
        Assert.Equal("null", await ShapeAsync(legacy));
        Assert.Equal(others, await legacy.ScalarAsync<string>("SELECT count(*)::text FROM information_schema.tables WHERE table_schema='public'"));
    }

    private static async Task InitializeTwiceAsync(StudentPostgresFixture fixture)
    {
        await using var context = fixture.Context();
        await DatabaseInitializer.InitializeAsync(context, NullLoggerFactory.Instance);
        await DatabaseInitializer.InitializeAsync(context, NullLoggerFactory.Instance);
    }

    private static Task<string> ShapeAsync(StudentPostgresFixture fixture) => fixture.ScalarAsync<string>("""
        SELECT CASE WHEN to_regclass('login_quote') IS NULL THEN 'null' ELSE jsonb_build_array(
          (SELECT jsonb_agg(column_name||'|'||data_type||'|'||is_nullable||'|'||coalesce(column_default,'') ORDER BY ordinal_position)
            FROM information_schema.columns WHERE table_schema='public' AND table_name='login_quote'),
          (SELECT jsonb_agg(conname||'|'||pg_get_constraintdef(oid) ORDER BY conname) FROM pg_constraint WHERE conrelid=to_regclass('login_quote')),
          (SELECT jsonb_agg(indexdef ORDER BY indexname) FROM pg_indexes WHERE tablename='login_quote'))::text END
        """);
}
