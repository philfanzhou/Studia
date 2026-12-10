using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Ruoyu.Study.Student.Database.Migrations;

[DbContext(typeof(StudentDbContext))]
[Migration("20261210000000_AddExamArchive")]
public sealed class AddExamArchive : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder) => migrationBuilder.Sql(ExamArchiveSchema.Sql);
    protected override void Down(MigrationBuilder migrationBuilder) => migrationBuilder.Sql("""
        LOCK TABLE student_exam IN ACCESS EXCLUSIVE MODE;
        DO $$ BEGIN IF EXISTS (SELECT 1 FROM student_exam) THEN
          RAISE EXCEPTION 'Cannot drop an occupied exam archive.';
        END IF; END $$;
        DROP TABLE student_exam_page, student_exam;
        """);
}
