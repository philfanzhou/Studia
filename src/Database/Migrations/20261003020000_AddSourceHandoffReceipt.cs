using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
namespace Ruoyu.Study.Student.Database.Migrations;

[DbContext(typeof(StudentDbContext))]
[Migration("20261003020000_AddSourceHandoffReceipt")]
public sealed class AddSourceHandoffReceipt : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder) => migrationBuilder.Sql(SourceHandoffSchema.Sql);
    protected override void Down(MigrationBuilder migrationBuilder) => migrationBuilder.Sql(SourceHandoffSchema.Down + UploadSourceSnapshotSchema.Sql);
}
