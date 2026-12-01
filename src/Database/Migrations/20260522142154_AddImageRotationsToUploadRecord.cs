using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Ruoyu.Study.Student.Database.Migrations
{
    /// <inheritdoc />
    [DbContext(typeof(StudentDbContext))]
    [Migration("20260522142154_AddImageRotationsToUploadRecord")]
    public partial class AddImageRotationsToUploadRecord : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // Guarded native SQL equivalent of the original AddColumn call
            // (same name, type and default). Never executed anywhere before
            // discovery was restored; see AddSubjectGradeToUploadRecord for
            // the stamped-legacy rationale.
            migrationBuilder.Sql("ALTER TABLE image_upload_record ADD COLUMN IF NOT EXISTS image_rotations text NOT NULL DEFAULT '[]'");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("ALTER TABLE image_upload_record DROP COLUMN IF EXISTS image_rotations");
        }
    }
}
