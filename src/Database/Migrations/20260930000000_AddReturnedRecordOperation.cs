using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Ruoyu.Study.Student.Database.Migrations;

[DbContext(typeof(StudentDbContext))]
[Migration("20260930000000_AddReturnedRecordOperation")]
public sealed class AddReturnedRecordOperation : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "returned_record_operation",
            columns: table => new
            {
                operation_id = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                student_id = table.Column<string>(type: "character varying(36)", maxLength: 36, nullable: false),
                payload_digest = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                upload_record_id = table.Column<Guid>(type: "uuid", nullable: false),
                created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_returned_record_operation", x => x.operation_id);
            });
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(name: "returned_record_operation");
    }
}
