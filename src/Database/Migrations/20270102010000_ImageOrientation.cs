using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Ruoyu.Study.Student.Database.Migrations;

[DbContext(typeof(StudentDbContext))]
[Migration("20270102010000_ImageOrientation")]
public sealed class ImageOrientation : Migration
{
    internal const string Sql = """
        ALTER TABLE image
            ADD COLUMN IF NOT EXISTS orientation_status text,
            ADD COLUMN IF NOT EXISTS orientation_started timestamptz,
            ADD COLUMN IF NOT EXISTS orientation_attempt uuid,
            ADD COLUMN IF NOT EXISTS orientation_operation uuid,
            ADD COLUMN IF NOT EXISTS processing_until timestamptz,
            ADD COLUMN IF NOT EXISTS next_retry_at timestamptz,
            ADD COLUMN IF NOT EXISTS retry_count integer NOT NULL DEFAULT 0,
            ADD COLUMN IF NOT EXISTS last_error text,
            ADD COLUMN IF NOT EXISTS last_failure_at timestamptz,
            ADD COLUMN IF NOT EXISTS orientation_result jsonb,
            ADD COLUMN IF NOT EXISTS requested_degrees smallint;
        CREATE INDEX IF NOT EXISTS image_orientation_due ON image(next_retry_at,orientation_started)
            WHERE orientation_status IN ('pending','retry','processing');
        ALTER TABLE image_candidate DROP CONSTRAINT IF EXISTS image_candidate_extension_check;
        ALTER TABLE image_candidate ADD CONSTRAINT image_candidate_extension_check
          CHECK(extension IN ('.png','.jpg','.webp','.bmp','.heic','.heif','.avif'));
        """;

    protected override void Up(MigrationBuilder builder) => builder.Sql(Sql);
    protected override void Down(MigrationBuilder builder) => builder.Sql("""
        DROP INDEX IF EXISTS image_orientation_due;
        ALTER TABLE image DROP COLUMN orientation_status, DROP COLUMN orientation_started,
            DROP COLUMN orientation_attempt, DROP COLUMN orientation_operation, DROP COLUMN processing_until,
            DROP COLUMN next_retry_at, DROP COLUMN retry_count, DROP COLUMN last_error, DROP COLUMN last_failure_at,
            DROP COLUMN orientation_result, DROP COLUMN requested_degrees;
        ALTER TABLE image_candidate DROP CONSTRAINT image_candidate_extension_check;
        ALTER TABLE image_candidate ADD CONSTRAINT image_candidate_extension_check
          CHECK(extension IN ('.png','.jpg','.webp'));
        """);
}
