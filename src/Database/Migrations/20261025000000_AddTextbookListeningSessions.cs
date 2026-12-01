using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Ruoyu.Study.Student.Database.Migrations;

[DbContext(typeof(StudentDbContext))]
[Migration("20261025000000_AddTextbookListeningSessions")]
public sealed class AddTextbookListeningSessions : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder) => migrationBuilder.Sql(TextbookListeningSchema.Sql);
    protected override void Down(MigrationBuilder migrationBuilder) => migrationBuilder.Sql(TextbookListeningSchema.Down);
}
