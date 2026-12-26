using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Ruoyu.Study.Student.Database.Migrations;

[DbContext(typeof(StudentDbContext))]
[Migration("20261225000000_AddTutoring")]
public sealed class AddTutoring : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder) => migrationBuilder.Sql(TutoringStore.Schema);
    protected override void Down(MigrationBuilder migrationBuilder) => migrationBuilder.Sql("""
        DO $$ BEGIN
            IF EXISTS (SELECT FROM tutoring_execution) THEN
                RAISE EXCEPTION 'Cannot drop populated tutoring records';
            END IF;
        END $$;
        DROP TABLE tutoring_image, tutoring_execution;
        """);
}
