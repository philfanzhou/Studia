using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Ruoyu.Study.Student.Database.Migrations;

[DbContext(typeof(StudentDbContext))]
[Migration("20261130000000_AddSharedOriginal")]
public sealed class AddSharedOriginal : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder) => migrationBuilder.Sql(SharedOriginalSchema.Sql);
    protected override void Down(MigrationBuilder migrationBuilder) => migrationBuilder.Sql("""
        LOCK TABLE shared_original IN ACCESS EXCLUSIVE MODE;
        DO $$ BEGIN IF EXISTS(SELECT 1 FROM shared_original) THEN
          RAISE EXCEPTION 'Rollback must retain shared-original metadata and readers.';
        END IF; END $$;
        DROP TABLE original_hold, shared_original;
        """);
}
