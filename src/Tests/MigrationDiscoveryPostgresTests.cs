using Microsoft.EntityFrameworkCore;
using Npgsql;
using Ruoyu.Study.Student.Database;
using Ruoyu.Study.Student.Database.Entities;
using Xunit;

namespace Ruoyu.Study.Student.Domain.Tests;

/// <summary>
/// IKJFJ4 gate tests for the restored migration discovery: the three
/// historically undiscoverable migrations (AddSubjectGradeToUploadRecord,
/// AddImageRotationsToUploadRecord, RemoveCheckInTables) must be applied by a
/// plain MigrateAsync on a fresh database, the pure chain must support the
/// current entity shape (including image_rotations, which used to be silently
/// missing with 42703 on insert), migration must be idempotent, and applying
/// the three on stamped legacy shapes (columns already present) or on a
/// ten-history chain shape (columns missing) must be safe thanks to the
/// IF [NOT] EXISTS guards. None of these tests call DatabaseInitializer, so
/// the dual-track startup convergence cannot mask a broken chain.
/// Requires STUDENT_SCAN_TEST_CONNECTION (same dedicated-admin contract as
/// the other Student PostgreSQL suites).
/// </summary>
public sealed class MigrationDiscoveryPostgresTests
{
    private const string SubjectGradeMigration = "20260520150000_AddSubjectGradeToUploadRecord";
    private const string ImageRotationsMigration = "20260522142154_AddImageRotationsToUploadRecord";
    private const string RemoveCheckInMigration = "20260608150000_RemoveCheckInTables";

    private static readonly string[] ExpectedChain =
    {
        "20260501151838_InitialCreate",
        "20260501162413_AddIsDefaultToStudentUserMapping",
        "20260503023934_AddImageUploadTables",
        "20260509061947_AddCleanupIndexes",
        "20260509120000_AddRecordTypeToUploadRecord",
        SubjectGradeMigration,
        ImageRotationsMigration,
        RemoveCheckInMigration,
        "20260628000000_FingerprintSetNullOnDelete",
        "20260628000001_AddReturnReasonToUploadRecord",
        "20260929000000_AddProcessingScanFence",
        "20260930000000_AddReturnedRecordOperation",
        "20260930100000_AddUploadRecordRemovalTombstone",
        "20261002000000_AddUploadContentRevision",
        "20261002100000_AddUploadSourceSnapshot",
        "20261003020000_AddSourceHandoffReceipt",
        "20261003030000_AddStorageReferenceSnapshots",
        "20261025000000_AddTextbookListeningSessions",
        "20261027000000_AddListeningCalendar",
        "20261028000000_AddLegacyListeningCalendar",
        "20261107000000_AddLoginQuotes",
        "20261107010000_DropStorageReferenceSnapshots",
        "20261119000000_AddLearningHandoff",
        "20261130000000_AddSharedOriginal",
        "20261130100000_RetireMistakeSourceIntegration",
        "20261210000000_AddExamArchive",
        "20261210010000_AddWorksheetPages",
        "20261210020000_RetireWorksheetArchive",
        "20261213000000_AddAnalysisArchive",
        "20261213010000_LinkExerciseHomework",
        "20261217000000_AddAgentKeys",
        "20261225000000_AddTutoring",
        "20261226000000_AddTutoringConversations",
        "20261226010000_AddTutoringSoftDeletion",
        "20261228000000_AddTutoringReviewLink",
        "20270101010000_ImageIdentity",
        "20270102010000_ImageOrientation",
    };

    [Fact]
    public async Task FreshDatabaseMigratesFullChainAndSupportsCurrentEntity()
    {
        await using var database = await IsolatedDatabase.CreateAsync();

        await using (var context = database.CreateContext())
        {
            var discoverable = context.Database.GetMigrations().ToList();
            Assert.Equal(ExpectedChain.Length, discoverable.Count);
            Assert.Equal(ExpectedChain, discoverable);
            await context.Database.MigrateAsync();
        }

        var history = await database.ReadHistoryAsync();
        Assert.Equal(ExpectedChain, history);

        // The pure chain alone must carry the current entity shape: the insert
        // below used to fail with 42703 (missing image_rotations) when the
        // AddImageRotationsToUploadRecord migration was skipped.
        await using (var context = database.CreateContext())
        {
            context.ImageUploadRecords.Add(new ImageUploadRecordEntity
            {
                StudentId = "migration-discovery-gate",
                Status = 0,
                ImagePaths = "[\"uploads/gate/a.jpg\"]",
                ImageRotations = "[90,270]",
                Version = 3,
                Comments = null,
                CreatedAt = DateTimeOffset.UtcNow,
            });
            await context.SaveChangesAsync();
        }

        await using (var context = database.CreateContext())
        {
            var record = await context.ImageUploadRecords
                .SingleAsync(r => r.StudentId == "migration-discovery-gate");
            Assert.Equal("[90,270]", record.ImageRotations);
            Assert.Equal(3, record.Version);
        }

        // Repeated MigrateAsync is idempotent: no new history rows, no errors.
        await using (var context = database.CreateContext())
        {
            await context.Database.MigrateAsync();
        }
        Assert.Equal(ExpectedChain, await database.ReadHistoryAsync());
    }

    [Fact]
    public async Task StampedLegacyShapeAppliesRestoredMigrationsWithoutDuplicateColumn()
    {
        await using var database = await IsolatedDatabase.CreateAsync();

        await using (var context = database.CreateContext())
        {
            await context.Database.MigrateAsync();
        }

        // Rewind to the stamped legacy shape the dual-track initializer could
        // produce: the full table shape (subject/grade/classification already
        // created) with only the ten previously discoverable history rows.
        await database.ExecuteAsync(
            $"DELETE FROM \"__EFMigrationsHistory\" WHERE \"MigrationId\" IN ('{SubjectGradeMigration}','{ImageRotationsMigration}','{RemoveCheckInMigration}')");
        Assert.Equal((ExpectedChain.Length - new[] { SubjectGradeMigration, ImageRotationsMigration, RemoveCheckInMigration }.Length).ToString(), await database.ScalarAsync("SELECT count(*) FROM \"__EFMigrationsHistory\""));

        // Without the guards this run would fail with 42701 duplicate column.
        await using (var context = database.CreateContext())
        {
            await context.Database.MigrateAsync();
        }

        Assert.Equal(ExpectedChain, await database.ReadHistoryAsync());
    }

    [Fact]
    public async Task TenHistoryChainShapeMissingColumnsAddsThemBackWithOriginalDefaults()
    {
        await using var database = await IsolatedDatabase.CreateAsync();

        await using (var context = database.CreateContext())
        {
            await context.Database.MigrateAsync();
        }

        // Rewind to the old ten-migration chain shape: the three restored
        // migrations never ran, so their columns are missing.
        await database.ExecuteAsync(
            $"DELETE FROM \"__EFMigrationsHistory\" WHERE \"MigrationId\" IN ('{SubjectGradeMigration}','{ImageRotationsMigration}','{RemoveCheckInMigration}')");
        await database.ExecuteAsync("ALTER TABLE image_upload_record DROP COLUMN subject");
        await database.ExecuteAsync("ALTER TABLE image_upload_record DROP COLUMN grade");
        await database.ExecuteAsync("ALTER TABLE image_upload_record DROP COLUMN image_rotations");

        await using (var context = database.CreateContext())
        {
            await context.Database.MigrateAsync();
        }

        Assert.Equal(ExpectedChain, await database.ReadHistoryAsync());
        // Guarded re-add preserves the original column semantics: NOT NULL with
        // the original defaults for pre-existing rows.
        var columnShape = await database.ReadListAsync(
            "SELECT column_name || '|' || data_type || '|' || is_nullable || '|' || coalesce(column_default, '-') FROM information_schema.columns WHERE table_schema='public' AND table_name='image_upload_record' AND column_name IN ('subject','grade','image_rotations') ORDER BY column_name");
        Assert.Equal(new[]
        {
            "grade|integer|NO|0",
            "image_rotations|text|NO|'[]'::text",
            "subject|integer|NO|0",
        }, columnShape);
    }

    private sealed class IsolatedDatabase : IAsyncDisposable
    {
        private readonly string _admin;
        private readonly string _name;
        private readonly string _connection;

        private IsolatedDatabase(string admin, string name)
        {
            _admin = admin;
            _name = name;
            _connection = new NpgsqlConnectionStringBuilder(admin) { Database = name }.ConnectionString;
        }

        public static async Task<IsolatedDatabase> CreateAsync()
        {
            var admin = Environment.GetEnvironmentVariable("STUDENT_SCAN_TEST_CONNECTION");
            if (string.IsNullOrWhiteSpace(admin))
                throw Xunit.Sdk.SkipException.ForSkip("Set STUDENT_SCAN_TEST_CONNECTION to a dedicated PostgreSQL admin connection string.");
            var name = "student_migration_gate_" + Guid.NewGuid().ToString("N");
            await using var connection = new NpgsqlConnection(admin);
            await connection.OpenAsync();
            await using var command = new NpgsqlCommand($"CREATE DATABASE \"{name}\"", connection);
            await command.ExecuteNonQueryAsync();
            return new IsolatedDatabase(admin, name);
        }

        public StudentDbContext CreateContext() =>
            new(new DbContextOptionsBuilder<StudentDbContext>().UseNpgsql(_connection).Options);

        public async Task ExecuteAsync(string sql)
        {
            await using var connection = new NpgsqlConnection(_connection);
            await connection.OpenAsync();
            await using var command = new NpgsqlCommand(sql, connection);
            await command.ExecuteNonQueryAsync();
        }

        public async Task<string> ScalarAsync(string sql)
        {
            await using var connection = new NpgsqlConnection(_connection);
            await connection.OpenAsync();
            await using var command = new NpgsqlCommand(sql, connection);
            return (await command.ExecuteScalarAsync())?.ToString() ?? string.Empty;
        }

        public async Task<string[]> ReadHistoryAsync()
        {
            return (await ReadListAsync(
                "SELECT \"MigrationId\" FROM \"__EFMigrationsHistory\" ORDER BY \"MigrationId\"")).ToArray();
        }

        public async Task<List<string>> ReadListAsync(string sql)
        {
            await using var connection = new NpgsqlConnection(_connection);
            await connection.OpenAsync();
            await using var command = new NpgsqlCommand(sql, connection);
            var rows = new List<string>();
            await using var reader = await command.ExecuteReaderAsync();
            while (await reader.ReadAsync())
                rows.Add(reader.GetString(0));
            return rows;
        }

        public async ValueTask DisposeAsync()
        {
            NpgsqlConnection.ClearAllPools();
            await using var connection = new NpgsqlConnection(_admin);
            await connection.OpenAsync();
            await using var command = new NpgsqlCommand($"DROP DATABASE \"{_name}\" WITH (FORCE)", connection);
            await command.ExecuteNonQueryAsync();
        }
    }
}
