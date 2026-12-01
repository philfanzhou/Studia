using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Ruoyu.Study.Student.Database.Migrations
{
    /// <inheritdoc />
    public partial class AddImageUploadTables : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "image_upload_record",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    student_id = table.Column<string>(type: "character varying(36)", maxLength: 36, nullable: false),
                    status = table.Column<int>(type: "integer", nullable: false),
                    image_paths = table.Column<string>(type: "text", nullable: false),
                    comments = table.Column<string>(type: "text", nullable: true),
                    created_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    updated_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_image_upload_record", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "image_fingerprint",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    hash = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    student_id = table.Column<string>(type: "character varying(36)", maxLength: 36, nullable: false),
                    upload_record_id = table.Column<Guid>(type: "uuid", nullable: false),
                    image_index = table.Column<int>(type: "integer", nullable: false),
                    oss_path = table.Column<string>(type: "text", nullable: false),
                    created_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_image_fingerprint", x => x.id);
                    table.ForeignKey(
                        name: "FK_image_fingerprint_image_upload_record_upload_record_id",
                        column: x => x.upload_record_id,
                        principalTable: "image_upload_record",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_image_fingerprint_hash_student_id",
                table: "image_fingerprint",
                columns: new[] { "hash", "student_id" });

            migrationBuilder.CreateIndex(
                name: "IX_image_fingerprint_upload_record_id",
                table: "image_fingerprint",
                column: "upload_record_id");

            migrationBuilder.CreateIndex(
                name: "IX_image_upload_record_student_id",
                table: "image_upload_record",
                column: "student_id");

            migrationBuilder.CreateIndex(
                name: "IX_image_upload_record_student_id_status",
                table: "image_upload_record",
                columns: new[] { "student_id", "status" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "image_fingerprint");

            migrationBuilder.DropTable(
                name: "image_upload_record");
        }
    }
}
