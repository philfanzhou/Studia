using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Ruoyu.Study.Student.Database.Migrations;

/// <summary>
/// Drops the retired Mistake source integration schema (scan fence, removal tombstones, returned operations,
/// source snapshots and handoff receipts). Up refuses to run while a retired table holds a row; Down recreates
/// the empty schema.
/// </summary>
[DbContext(typeof(StudentDbContext))]
[Migration("20261130100000_RetireMistakeSourceIntegration")]
public sealed class RetireMistakeSourceIntegration : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder) => migrationBuilder.Sql(RetiredMistakeSourceSchema.DropSql);
    protected override void Down(MigrationBuilder migrationBuilder) => migrationBuilder.Sql(RetiredMistakeSourceSchema.RestoreSql);
}
