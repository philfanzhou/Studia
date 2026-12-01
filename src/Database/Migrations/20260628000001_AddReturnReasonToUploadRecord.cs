using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Ruoyu.Study.Student.Database.Migrations
{
    /// <inheritdoc />
    public partial class AddReturnReasonToUploadRecord : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // Nullable column for teacher return reason. Only populated when a record is
            // returned via the teacher review-reject flow; NULL otherwise. Separate from
            // comments to avoid confusing the mistake root_cause with the return reason.
            migrationBuilder.AddColumn<string>(
                name: "return_reason",
                table: "image_upload_record",
                type: "text",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "return_reason",
                table: "image_upload_record");
        }
    }
}
