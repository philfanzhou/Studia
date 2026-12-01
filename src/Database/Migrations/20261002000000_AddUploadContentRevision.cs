using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Ruoyu.Study.Student.Database.Migrations;

[DbContext(typeof(StudentDbContext))]
[Migration("20261002000000_AddUploadContentRevision")]
public sealed class AddUploadContentRevision : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder) => migrationBuilder.Sql(UploadContentRevisionSchema.Sql);

    protected override void Down(MigrationBuilder migrationBuilder) => migrationBuilder.Sql("""
        DROP TRIGGER IF EXISTS trg_upload_content_revision ON image_upload_record;
        DROP FUNCTION IF EXISTS set_upload_content_revision();
        ALTER TABLE image_upload_record DROP COLUMN IF EXISTS content_revision;
        DROP FUNCTION IF EXISTS upload_revision_paths(text);
        DROP FUNCTION IF EXISTS upload_revision_rotations(text);
        DROP FUNCTION IF EXISTS upload_revision_json(text);
        DROP FUNCTION IF EXISTS upload_revision_blank(text);
        DROP FUNCTION IF EXISTS upload_revision_encoded_blank(text);
        DROP FUNCTION IF EXISTS upload_revision_string(json);
        DROP FUNCTION IF EXISTS upload_revision_text(text);
        DROP FUNCTION IF EXISTS upload_revision_valid_string(text);
        """);
}
