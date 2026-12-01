using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Ruoyu.Study.Student.Database.Migrations;

[DbContext(typeof(StudentDbContext))]
[Migration("20260929000000_AddProcessingScanFence")]
public sealed class AddProcessingScanFence : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<DateTimeOffset>(
            name: "processing_entered_at", table: "image_upload_record",
            type: "timestamp with time zone", nullable: true);

        migrationBuilder.Sql("UPDATE image_upload_record SET processing_entered_at = clock_timestamp() WHERE status = 2");

        migrationBuilder.Sql("""
            CREATE FUNCTION set_processing_entered_at() RETURNS trigger LANGUAGE plpgsql AS $body$
            BEGIN
                IF TG_OP = 'INSERT' THEN
                    IF NEW.status = 2 THEN NEW.processing_entered_at := clock_timestamp(); END IF;
                ELSIF NEW.status = 2 AND OLD.status IS DISTINCT FROM 2 THEN
                    NEW.processing_entered_at := clock_timestamp();
                ELSIF NEW.status IS DISTINCT FROM 2 THEN
                    NEW.processing_entered_at := NULL;
                END IF;
                RETURN NEW;
            END
            $body$;
            CREATE TRIGGER trg_processing_entered_at
                BEFORE INSERT OR UPDATE OF status ON image_upload_record
                FOR EACH ROW EXECUTE FUNCTION set_processing_entered_at();
            """);

        migrationBuilder.CreateIndex(
            name: "IX_image_upload_record_status_created_at_id",
            table: "image_upload_record", columns: new[] { "status", "created_at", "id" });
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropIndex("IX_image_upload_record_status_created_at_id", "image_upload_record");
        migrationBuilder.Sql("DROP TRIGGER trg_processing_entered_at ON image_upload_record; DROP FUNCTION set_processing_entered_at();");
        migrationBuilder.DropColumn("processing_entered_at", "image_upload_record");
    }
}
