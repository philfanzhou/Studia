using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Ruoyu.Study.Student.Database.Migrations;

[DbContext(typeof(StudentDbContext))]
[Migration("20260930100000_AddUploadRecordRemovalTombstone")]
public sealed class AddUploadRecordRemovalTombstone : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "upload_record_removal_tombstone",
            columns: table => new
            {
                record_id = table.Column<Guid>(type: "uuid", nullable: false),
                removed_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                removed_image_count = table.Column<int>(type: "integer", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_upload_record_removal_tombstone", x => x.record_id);
            });
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(name: "upload_record_removal_tombstone");
    }
}
