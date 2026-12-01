using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Ruoyu.Study.Student.Database.Migrations;

[DbContext(typeof(StudentDbContext))]
[Migration("20261119000000_AddLearningHandoff")]
public sealed class AddLearningHandoff : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder) => migrationBuilder.Sql(LearningHandoffSchema.Sql);

    protected override void Down(MigrationBuilder migrationBuilder) => migrationBuilder.Sql("""
        DO $guard$ BEGIN
          IF EXISTS (SELECT FROM learning_destination) OR EXISTS (SELECT FROM learning_delete_outbox) THEN
            RAISE EXCEPTION 'Preserve the configured learning store and its routing history.';
          END IF;
        END $guard$;
        DROP TRIGGER learning_profile_created ON student_profile;
        DROP TRIGGER learning_profile_deleting ON student_profile;
        DROP FUNCTION learning_profile_created(), learning_profile_deleting();
        DROP TABLE learning_delete_outbox, learning_student_route, learning_destination;
        """);
}
