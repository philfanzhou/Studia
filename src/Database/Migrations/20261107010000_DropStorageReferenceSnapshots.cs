using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Ruoyu.Study.Common.Database;

namespace Ruoyu.Study.Student.Database.Migrations;

/// <summary>
/// Drops the StorageReferences v1 snapshot table (ADR-0030 step 4). Snapshots expire and are not
/// business data; Down recreates the empty table.
/// </summary>
[DbContext(typeof(StudentDbContext))]
[Migration("20261107010000_DropStorageReferenceSnapshots")]
public sealed class DropStorageReferenceSnapshots : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder) => migrationBuilder.Sql(RetiredStorageReferenceSchema.DropSql);
    protected override void Down(MigrationBuilder migrationBuilder) => migrationBuilder.Sql(RetiredStorageReferenceSchema.Sql);
}
