using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Ruoyu.Study.Student.Database.Migrations;

[DbContext(typeof(StudentDbContext))]
[Migration("20261210010000_AddWorksheetPages")]
public sealed class AddWorksheetPages : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder) => migrationBuilder.Sql(WorksheetPageSchema.Sql);
    protected override void Down(MigrationBuilder migrationBuilder) => migrationBuilder.Sql("""
        ALTER TABLE student_exam DROP CONSTRAINT student_exam_60_pages;
        ALTER TABLE student_exam ADD CHECK (page_count BETWEEN 1 AND 30);
        ALTER TABLE original_hold DROP COLUMN worksheet_job;
        DROP TABLE worksheet_page;
        """);
}
