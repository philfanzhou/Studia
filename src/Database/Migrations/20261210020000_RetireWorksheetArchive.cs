using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Ruoyu.Study.Student.Database.Migrations;

[DbContext(typeof(StudentDbContext))]
[Migration("20261210020000_RetireWorksheetArchive")]
public sealed class RetireWorksheetArchive : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder) => migrationBuilder.Sql("""
        DO $$ BEGIN
            IF EXISTS (SELECT FROM student_exam) OR EXISTS (SELECT FROM worksheet_page) THEN
                RAISE EXCEPTION 'Worksheet cutover requires an empty exam and worksheet registry';
            END IF;
        END $$;
        DROP TABLE student_exam_page, student_exam, worksheet_page;
        ALTER TABLE original_hold DROP COLUMN worksheet_job;
        """);

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql(ExamArchiveSchema.Sql);
        migrationBuilder.Sql(WorksheetPageSchema.Sql);
    }
}
