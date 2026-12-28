using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Ruoyu.Study.Student.Database.Migrations;

[DbContext(typeof(StudentDbContext))]
[Migration("20261228000000_AddTutoringReviewLink")]
public sealed class AddTutoringReviewLink : Migration
{
    // PostgreSQL expands e.* when the view is created, so a new column needs a new definition.
    private const string View = """
        CREATE OR REPLACE VIEW tutoring_visible_execution AS
            SELECT e.* FROM tutoring_execution e
            JOIN tutoring_conversation c ON c.student_id=e.student_id AND c.id=e.conversation_id
            WHERE c.deleted_at IS NULL;
        """;

    internal const string Sql = """
        ALTER TABLE tutoring_execution ADD COLUMN IF NOT EXISTS review_of uuid;
        DO $$ BEGIN
            IF NOT EXISTS (SELECT FROM pg_constraint WHERE conrelid='tutoring_execution'::regclass
                           AND conname='fk_tutoring_review') THEN
                ALTER TABLE tutoring_execution ADD CONSTRAINT fk_tutoring_review
                    FOREIGN KEY (student_id,review_of) REFERENCES tutoring_execution(student_id,id);
            END IF;
        END $$;
        """ + "\n" + View;

    protected override void Up(MigrationBuilder migrationBuilder) => migrationBuilder.Sql(Sql);

    protected override void Down(MigrationBuilder migrationBuilder) => migrationBuilder.Sql("""
        DO $$ BEGIN
            IF EXISTS (SELECT FROM tutoring_execution WHERE review_of IS NOT NULL) THEN
                RAISE EXCEPTION 'Cannot discard saved reviews';
            END IF;
        END $$;
        DROP VIEW tutoring_visible_execution;
        ALTER TABLE tutoring_execution DROP CONSTRAINT fk_tutoring_review, DROP COLUMN review_of;
        """ + "\n" + View);
}
