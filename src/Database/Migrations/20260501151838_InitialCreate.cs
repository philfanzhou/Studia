using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Ruoyu.Study.Student.Database.Migrations
{
    /// <inheritdoc />
    public partial class InitialCreate : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "student_profile",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    name = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    grade = table.Column<int>(type: "integer", nullable: false),
                    created_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    updated_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_student_profile", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "student_open_subjects",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    student_id = table.Column<Guid>(type: "uuid", nullable: false),
                    subject = table.Column<int>(type: "integer", nullable: false),
                    open_start_date = table.Column<DateOnly>(type: "date", nullable: false),
                    open_end_date = table.Column<DateOnly>(type: "date", nullable: true),
                    created_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    updated_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_student_open_subjects", x => x.id);
                    table.ForeignKey(
                        name: "FK_student_open_subjects_student_profile_student_id",
                        column: x => x.student_id,
                        principalTable: "student_profile",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "student_user_mapping",
                columns: table => new
                {
                    student_id = table.Column<Guid>(type: "uuid", nullable: false),
                    user_id = table.Column<string>(type: "character varying(36)", maxLength: 36, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_student_user_mapping", x => new { x.student_id, x.user_id });
                    table.ForeignKey(
                        name: "FK_student_user_mapping_student_profile_student_id",
                        column: x => x.student_id,
                        principalTable: "student_profile",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_student_open_subjects_student_id_open_start_date_open_end_d~",
                table: "student_open_subjects",
                columns: new[] { "student_id", "open_start_date", "open_end_date" });

            migrationBuilder.CreateIndex(
                name: "IX_student_open_subjects_student_id_subject",
                table: "student_open_subjects",
                columns: new[] { "student_id", "subject" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_student_profile_name",
                table: "student_profile",
                column: "name");

            migrationBuilder.CreateIndex(
                name: "IX_student_user_mapping_user_id",
                table: "student_user_mapping",
                column: "user_id");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "student_open_subjects");

            migrationBuilder.DropTable(
                name: "student_user_mapping");

            migrationBuilder.DropTable(
                name: "student_profile");
        }
    }
}
