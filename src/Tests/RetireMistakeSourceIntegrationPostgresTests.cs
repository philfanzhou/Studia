using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.Logging.Abstractions;
using Npgsql;
using Ruoyu.Study.Student.Database;
using Xunit;

namespace Ruoyu.Study.Student.Domain.Tests;

/// <summary>
/// The retired Mistake source integration schema (scan fence, removal tombstones, returned operations, source
/// snapshots and handoff receipts) through migration, refusal, Down and startup convergence.
/// </summary>
public sealed class RetireMistakeSourceIntegrationPostgresTests
{
    private const string Previous = "20261130000000_AddSharedOriginal";
    private const string Current = "20261130100000_RetireMistakeSourceIntegration";
    private const string RetiredTables = """
        SELECT count(*)::int FROM unnest(ARRAY['upload_source_snapshot','source_handoff_receipt','returned_record_operation','upload_record_removal_tombstone']) t
        WHERE to_regclass('public.' || t) IS NOT NULL
        """;
    private const string RetiredFunctions = """
        SELECT count(*)::int FROM pg_proc WHERE proname IN ('guard_acquired_upload_source','guard_active_source_truncate','guard_source_handoff_receipt',
          'guard_handoff_receipt_result','guard_upload_source_snapshot','handoff_snapshot_projection','handoff_snapshot_paths','handoff_projection',
          'handoff_payload','handoff_encode','set_processing_entered_at')
        """;
    private const string FenceColumn = """
        SELECT count(*)::int FROM information_schema.columns WHERE table_name='image_upload_record' AND column_name='processing_entered_at'
        """;
    private const string UploadTriggers = """
        SELECT string_agg(tgname, ',' ORDER BY tgname) FROM pg_trigger WHERE tgrelid='image_upload_record'::regclass AND NOT tgisinternal
        """;

    [Fact]
    public async Task MigrationDropsTheEmptySchemaAndDownRestoresItAsync()
    {
        await using var f = await StudentPostgresFixture.CreateAsync(initialize: false);
        await using (var context = f.Context()) await context.Database.GetService<IMigrator>().MigrateAsync(Previous);
        var processing = await f.SeedAsync(["uploads/processing.jpg"], status: 2);
        Assert.Equal(4, await f.ScalarAsync<int>(RetiredTables));

        await using (var context = f.Context()) await context.Database.MigrateAsync();
        Assert.Equal(0, await f.ScalarAsync<int>(RetiredTables));
        Assert.Equal(0, await f.ScalarAsync<int>(RetiredFunctions));
        Assert.Equal(0, await f.ScalarAsync<int>(FenceColumn));
        Assert.Equal("trg_upload_content_revision", await f.ScalarAsync<string>(UploadTriggers));
        Assert.False(await f.ScalarAsync<bool>("SELECT to_regclass('public.\"IX_image_upload_record_status_created_at_id\"') IS NOT NULL"));

        // Uploads stay editable and deletable once the guards are gone.
        await f.SqlAsync($"UPDATE image_upload_record SET image_paths='[\"uploads/edited.jpg\"]' WHERE id='{processing.Id}'");
        await f.SqlAsync($"DELETE FROM image_upload_record WHERE id='{processing.Id}'");
        var stillProcessing = await f.SeedAsync(["uploads/still-processing.jpg"], status: 2);

        await using (var context = f.Context()) await context.Database.GetService<IMigrator>().MigrateAsync(Previous);
        Assert.Equal(4, await f.ScalarAsync<int>(RetiredTables));
        Assert.Equal(1, await f.ScalarAsync<int>(FenceColumn));
        Assert.Equal("trg_acquired_upload_source,trg_active_source_truncate,trg_processing_entered_at,trg_upload_content_revision",
            await f.ScalarAsync<string>(UploadTriggers));
        Assert.True(await f.ScalarAsync<bool>($"SELECT processing_entered_at IS NOT NULL FROM image_upload_record WHERE id='{stillProcessing.Id}'"));

        await using (var context = f.Context()) await context.Database.MigrateAsync();
        Assert.Equal(0, await f.ScalarAsync<int>(RetiredTables));
        Assert.Equal(0, await f.ScalarAsync<int>(RetiredFunctions));
    }

    [Theory]
    [InlineData("returned_record_operation", "INSERT INTO returned_record_operation VALUES ('operation-1','student-a',repeat('a',64),gen_random_uuid(),now())")]
    [InlineData("upload_record_removal_tombstone", "INSERT INTO upload_record_removal_tombstone VALUES (gen_random_uuid(),now(),1)")]
    public async Task MigrationRefusesWhileARetiredTableHoldsRowsAsync(string table, string insert)
    {
        await using var f = await StudentPostgresFixture.CreateAsync(initialize: false);
        await using (var context = f.Context()) await context.Database.GetService<IMigrator>().MigrateAsync(Previous);
        await f.SqlAsync(insert);

        await using (var context = f.Context())
        {
            var error = await Assert.ThrowsAsync<PostgresException>(() => context.Database.MigrateAsync());
            Assert.Contains(table, error.MessageText);
        }

        Assert.Equal(4, await f.ScalarAsync<int>(RetiredTables));
        Assert.Equal(1, await f.ScalarAsync<int>(FenceColumn));
        Assert.Equal(1L, await f.ScalarAsync<long>($"SELECT count(*) FROM {table}"));
        Assert.Equal(0L, await f.ScalarAsync<long>($"SELECT count(*) FROM \"__EFMigrationsHistory\" WHERE \"MigrationId\"='{Current}'"));
    }

    [Fact]
    public async Task StartupDropsTheSchema_WhenHistoryIsStampedButTheTablesRemainAsync()
    {
        await using var f = await StudentPostgresFixture.CreateAsync();
        await f.SqlAsync("BEGIN;" + RetiredMistakeSourceSchema.RestoreSql + "COMMIT;");
        Assert.Equal(4, await f.ScalarAsync<int>(RetiredTables));
        Assert.Equal(1L, await f.ScalarAsync<long>($"SELECT count(*) FROM \"__EFMigrationsHistory\" WHERE \"MigrationId\"='{Current}'"));

        await using (var context = f.Context())
        {
            await DatabaseInitializer.InitializeAsync(context, NullLoggerFactory.Instance);
            await DatabaseInitializer.InitializeAsync(context, NullLoggerFactory.Instance);
        }

        Assert.Equal(0, await f.ScalarAsync<int>(RetiredTables));
        Assert.Equal(0, await f.ScalarAsync<int>(RetiredFunctions));
        Assert.Equal(0, await f.ScalarAsync<int>(FenceColumn));
    }
}
