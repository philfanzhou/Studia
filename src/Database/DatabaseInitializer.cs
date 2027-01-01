using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Ruoyu.Study.Common.Database;

namespace Ruoyu.Study.Student.Database;

public static class DatabaseInitializer
{
    public static async Task InitializeAsync(StudentDbContext context, Microsoft.Extensions.Logging.ILoggerFactory loggerFactory, CancellationToken cancellationToken = default)
    {
        var logger = loggerFactory.CreateLogger("DatabaseInitializer");
        // Serialize startup migration discovery, history stamping and convergence across instances.
        // The session lock spans EF migration commits; transaction locks alone would not protect discovery.
        var connected = await context.Database.CanConnectAsync(cancellationToken);
        if (connected) await context.Database.OpenConnectionAsync(cancellationToken);
        try
        {
            if (connected) await context.Database.ExecuteSqlRawAsync("SELECT pg_advisory_lock(72786553492055101)", cancellationToken);
            cancellationToken.ThrowIfCancellationRequested();
            if (connected && await context.Database.SqlQueryRaw<bool>(
                """SELECT EXISTS (SELECT FROM pg_tables WHERE schemaname='public' AND left(tablename,6)='vocab_') AS "Value" """)
                .SingleAsync(cancellationToken))
                throw new InvalidOperationException("Complete the verified vocabulary handoff and retire-local with Student 7ae1659d before upgrading.");
            await Common.Database.DatabaseInitializer.InitializeAsync(context, loggerFactory, GetTableCreationSql);
            await EnsureUploadRecordSchemaAsync(context, logger);
            await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);
            await context.Database.ExecuteSqlRawAsync(UploadContentRevisionSchema.Sql.Replace("{", "{{").Replace("}", "}}"), cancellationToken);
            // The Mistake source integration is retired; also covers a legacy database whose history was stamped.
            await context.Database.ExecuteSqlRawAsync(RetiredMistakeSourceSchema.DropSql, cancellationToken);
            // StorageReferences is retired (ADR-0030); also covers a legacy database whose history was stamped.
            await context.Database.ExecuteSqlRawAsync(RetiredStorageReferenceSchema.DropSql, cancellationToken);
            await context.Database.ExecuteSqlRawAsync(LearningHandoffSchema.Sql, cancellationToken);
            await context.Database.ExecuteSqlRawAsync(SharedOriginalSchema.Sql, cancellationToken);
            await context.Database.ExecuteSqlRawAsync(TextbookListeningSchema.ViewSql, cancellationToken);
            await context.Database.ExecuteSqlRawAsync(ListeningCalendarSchema.Sql, cancellationToken);
            await context.Database.ExecuteSqlRawAsync(LegacyListeningCalendarSchema.Sql, cancellationToken);
            await context.Database.ExecuteSqlRawAsync(LoginQuoteSchema.Sql, cancellationToken);
            await context.Database.ExecuteSqlRawAsync(AnalysisArchiveSchema.Sql, cancellationToken);
            await context.Database.ExecuteSqlRawAsync(AnalysisArchiveSchema.ExerciseHomework, cancellationToken);
            await context.Database.ExecuteSqlRawAsync(AgentKeyStore.Schema, cancellationToken);
            await context.Database.ExecuteSqlRawAsync(TutoringStore.Schema, cancellationToken);
            await context.Database.ExecuteSqlRawAsync(Migrations.AddTutoringConversations.Sql, cancellationToken);
            await context.Database.ExecuteSqlRawAsync(Migrations.AddTutoringSoftDeletion.Sql, cancellationToken);
            await context.Database.ExecuteSqlRawAsync(Migrations.AddTutoringReviewLink.Sql, cancellationToken);
            await context.Database.ExecuteSqlRawAsync(Migrations.ImageIdentity.Sql, cancellationToken);
            await context.Database.ExecuteSqlRawAsync(Migrations.ImageOrientation.Sql, cancellationToken);
            await transaction.CommitAsync(cancellationToken);
        }
        finally
        {
            if (connected)
            {
                try { await context.Database.ExecuteSqlRawAsync("SELECT pg_advisory_unlock(72786553492055101)"); }
                finally { await context.Database.CloseConnectionAsync(); }
            }
        }
    }

    private static string? GetTableCreationSql(string tableName)
    {
        return tableName switch
        {
            "student_profile" => @"
                CREATE TABLE IF NOT EXISTS student_profile (
                    id uuid NOT NULL,
                    name character varying(100) NOT NULL,
                    grade integer NOT NULL,
                    created_at timestamp with time zone NOT NULL,
                    updated_at timestamp with time zone NOT NULL,
                    CONSTRAINT PK_student_profile PRIMARY KEY (id)
                );
                CREATE INDEX IF NOT EXISTS IX_student_profile_name ON student_profile (name);",

            "student_user_mapping" => @"
                CREATE TABLE IF NOT EXISTS student_user_mapping (
                    student_id uuid NOT NULL,
                    user_id character varying(36) NOT NULL,
                    is_default boolean NOT NULL DEFAULT false,
                    CONSTRAINT PK_student_user_mapping PRIMARY KEY (student_id, user_id),
                    CONSTRAINT FK_student_user_mapping_student_profile_student_id 
                        FOREIGN KEY (student_id) REFERENCES student_profile(id) ON DELETE CASCADE
                );
                CREATE INDEX IF NOT EXISTS IX_student_user_mapping_user_id ON student_user_mapping (user_id);",

            "student_open_subjects" => @"
                CREATE TABLE IF NOT EXISTS student_open_subjects (
                    id uuid NOT NULL,
                    student_id uuid NOT NULL,
                    subject integer NOT NULL,
                    open_start_date date NOT NULL,
                    open_end_date date NULL,
                    created_at timestamp with time zone NOT NULL,
                    updated_at timestamp with time zone NOT NULL,
                    CONSTRAINT PK_student_open_subjects PRIMARY KEY (id),
                    CONSTRAINT FK_student_open_subjects_student_profile_student_id 
                        FOREIGN KEY (student_id) REFERENCES student_profile(id) ON DELETE CASCADE
                );
                CREATE UNIQUE INDEX IF NOT EXISTS IX_student_open_subjects_student_id_subject 
                    ON student_open_subjects (student_id, subject);
                CREATE INDEX IF NOT EXISTS IX_student_open_subjects_student_id_open_start_date_open_end_date 
                    ON student_open_subjects (student_id, open_start_date, open_end_date);",

            "image_upload_record" => @"
                CREATE TABLE IF NOT EXISTS image_upload_record (
                    id uuid NOT NULL,
                    student_id character varying(36) NOT NULL,
                    status integer NOT NULL,
                    classification integer NOT NULL DEFAULT 0,
                    subject integer NOT NULL DEFAULT 0,
                    grade integer NOT NULL DEFAULT 0,
                    content_revision uuid NOT NULL DEFAULT gen_random_uuid(),
                    image_paths text NOT NULL DEFAULT '[]',
                    image_rotations text NOT NULL DEFAULT '[]',
                    comments text NULL,
                    created_at timestamp with time zone NOT NULL,
                    updated_at timestamp with time zone NULL,
                    version integer NOT NULL DEFAULT 0,
                    CONSTRAINT PK_image_upload_record PRIMARY KEY (id)
                );
                CREATE INDEX IF NOT EXISTS IX_image_upload_record_student_id ON image_upload_record (student_id);
                CREATE INDEX IF NOT EXISTS IX_image_upload_record_student_id_status ON image_upload_record (student_id, status);
                CREATE INDEX IF NOT EXISTS IX_image_upload_record_status_created_at ON image_upload_record (status, created_at);",

            "image_fingerprint" => @"
                CREATE TABLE IF NOT EXISTS image_fingerprint (
                    id uuid NOT NULL,
                    hash character varying(64) NOT NULL,
                    student_id character varying(36) NOT NULL,
                    upload_record_id uuid NOT NULL,
                    image_index integer NOT NULL,
                    oss_path text NOT NULL,
                    created_at timestamp with time zone NOT NULL,
                    CONSTRAINT PK_image_fingerprint PRIMARY KEY (id),
                    CONSTRAINT FK_image_fingerprint_image_upload_record_upload_record_id 
                        FOREIGN KEY (upload_record_id) REFERENCES image_upload_record(id) ON DELETE CASCADE
                );
                CREATE INDEX IF NOT EXISTS IX_image_fingerprint_hash_student_id ON image_fingerprint (hash, student_id);
                CREATE INDEX IF NOT EXISTS IX_image_fingerprint_upload_record_id ON image_fingerprint (upload_record_id);",

            // Textbook listening (ADR-0022): the view is recreated on every startup after the table exists.
            "textbook_listening_session" => TextbookListeningSchema.TableSql,
            _ => null
        };
    }

    private static async Task EnsureUploadRecordSchemaAsync(
        StudentDbContext context,
        Microsoft.Extensions.Logging.ILogger logger)
    {
        var alterSql = new[]
        {
            "ALTER TABLE image_upload_record ADD COLUMN IF NOT EXISTS version integer NOT NULL DEFAULT 0",
            "ALTER TABLE image_upload_record ADD COLUMN IF NOT EXISTS image_rotations text NOT NULL DEFAULT '[]'",
            "ALTER TABLE image_upload_record DROP COLUMN IF EXISTS classification",
            "ALTER TABLE image_upload_record DROP COLUMN IF EXISTS subject",
            "ALTER TABLE image_upload_record DROP COLUMN IF EXISTS grade",
        };

        foreach (var sql in alterSql)
        {
            await context.Database.ExecuteSqlRawAsync(sql);
        }

        var indexSql = new[]
        {
            "CREATE INDEX IF NOT EXISTS IX_image_upload_record_student_id ON image_upload_record (student_id)",
            "CREATE INDEX IF NOT EXISTS IX_image_upload_record_student_id_status ON image_upload_record (student_id, status)",
            "CREATE INDEX IF NOT EXISTS IX_image_upload_record_status_created_at ON image_upload_record (status, created_at)",
        };

        foreach (var sql in indexSql)
        {
            await context.Database.ExecuteSqlRawAsync(sql);
        }

        logger.LogInformation("已确认 image_upload_record 表结构兼容当前版本（已移除废弃列）");
    }
}
