using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Ruoyu.Study.Student.Database.Migrations;

[DbContext(typeof(StudentDbContext))]
[Migration("20261213000000_AddAnalysisArchive")]
public sealed class AddAnalysisArchive : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder) => migrationBuilder.Sql(AnalysisArchiveSchema.Sql);

    protected override void Down(MigrationBuilder migrationBuilder) => migrationBuilder.Sql("""
        DO $$ BEGIN
            IF EXISTS (SELECT FROM analysis_archive.report) THEN
                RAISE EXCEPTION 'Cannot remove a populated analysis archive';
            END IF;
        END $$;
        DROP TABLE analysis_archive.attachment, analysis_archive.revision, analysis_archive.report;
        DROP SCHEMA analysis_archive;
        """);
}
