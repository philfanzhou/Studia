using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Ruoyu.Study.Student.Database.Migrations
{
    /// <inheritdoc />
    [DbContext(typeof(StudentDbContext))]
    [Migration("20260520150000_AddSubjectGradeToUploadRecord")]
    public partial class AddSubjectGradeToUploadRecord : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // Guarded native SQL equivalent of the original AddColumn pair
            // (same names, types and defaults). The migration was not
            // discoverable before the discovery attributes were restored, so
            // it has never executed in any environment; the guards keep
            // stamped legacy databases (columns already created by the dual
            // track) safe from duplicate-column errors while still adding the
            // columns on pure migration-chain databases.
            migrationBuilder.Sql("ALTER TABLE image_upload_record ADD COLUMN IF NOT EXISTS grade integer NOT NULL DEFAULT 0");
            migrationBuilder.Sql("ALTER TABLE image_upload_record ADD COLUMN IF NOT EXISTS subject integer NOT NULL DEFAULT 0");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("ALTER TABLE image_upload_record DROP COLUMN IF EXISTS grade");
            migrationBuilder.Sql("ALTER TABLE image_upload_record DROP COLUMN IF EXISTS subject");
        }
    }
}
