using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Ruoyu.Study.Student.Database.Migrations;

[DbContext(typeof(StudentDbContext))]
[Migration("20261027000000_AddListeningCalendar")]
public sealed class AddListeningCalendar : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder) => migrationBuilder.Sql(ListeningCalendarSchema.Sql);
    protected override void Down(MigrationBuilder migrationBuilder) => migrationBuilder.Sql("DROP VIEW IF EXISTS textbook_listening_valid_pass; DROP TABLE IF EXISTS textbook_listening_pass; DROP TABLE IF EXISTS listening_calendar_epoch;");
}
