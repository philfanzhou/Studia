using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Ruoyu.Study.Student.Database.Migrations;

[DbContext(typeof(StudentDbContext))]
[Migration("20261213010000_LinkExerciseHomework")]
public sealed class LinkExerciseHomework : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder) =>
        migrationBuilder.Sql(AnalysisArchiveSchema.ExerciseHomework);

    protected override void Down(MigrationBuilder migrationBuilder) => migrationBuilder.Sql("""
        DO $$ BEGIN
            IF EXISTS (SELECT FROM analysis_archive.exercise_homework) THEN
                RAISE EXCEPTION 'Cannot remove existing homework links';
            END IF;
        END $$;
        DROP TABLE analysis_archive.exercise_homework;
        """);
}
