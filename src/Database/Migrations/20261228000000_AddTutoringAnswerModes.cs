using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Ruoyu.Study.Student.Database.Migrations;

[DbContext(typeof(StudentDbContext))]
[Migration("20261228000000_AddTutoringAnswerModes")]
public sealed class AddTutoringAnswerModes : Migration
{
    // PostgreSQL expands e.* when the view is created, so new columns need a new definition.
    private const string View = """
        CREATE OR REPLACE VIEW tutoring_visible_execution AS
            SELECT e.* FROM tutoring_execution e
            JOIN tutoring_conversation c ON c.student_id=e.student_id AND c.id=e.conversation_id
            WHERE c.deleted_at IS NULL;
        """;

    // A retry must keep the mode of the attempt it replaces. The constraint also stops an older release,
    // which always writes the default, from repeating a deep question or a review as an ordinary one.
    // NOT VALID leaves imported history unchecked.
    internal const string Sql = """
        ALTER TABLE tutoring_execution
            ADD COLUMN IF NOT EXISTS answer_mode text NOT NULL DEFAULT 'standard',
            ADD COLUMN IF NOT EXISTS review_of uuid;
        DO $$ BEGIN
            IF NOT EXISTS (SELECT FROM pg_constraint WHERE conrelid='tutoring_execution'::regclass
                           AND conname='ck_tutoring_answer_mode') THEN
                ALTER TABLE tutoring_execution
                    ADD CONSTRAINT ck_tutoring_answer_mode CHECK (answer_mode IN ('standard','deep','review')
                        AND (answer_mode='review')=(review_of IS NOT NULL)),
                    ADD CONSTRAINT uq_tutoring_answer_mode UNIQUE (student_id,id,answer_mode),
                    ADD CONSTRAINT fk_tutoring_review FOREIGN KEY (student_id,review_of)
                        REFERENCES tutoring_execution(student_id,id),
                    ADD CONSTRAINT fk_tutoring_retry_mode FOREIGN KEY (student_id,retry_of,answer_mode)
                        REFERENCES tutoring_execution(student_id,id,answer_mode) NOT VALID;
            END IF;
        END $$;
        """ + "\n" + View;

    protected override void Up(MigrationBuilder migrationBuilder) => migrationBuilder.Sql(Sql);

    protected override void Down(MigrationBuilder migrationBuilder) => migrationBuilder.Sql("""
        DO $$ BEGIN
            IF EXISTS (SELECT FROM tutoring_execution WHERE answer_mode<>'standard') THEN
                RAISE EXCEPTION 'Cannot discard saved answer modes or reviews';
            END IF;
        END $$;
        DROP VIEW tutoring_visible_execution;
        ALTER TABLE tutoring_execution
            DROP CONSTRAINT fk_tutoring_retry_mode, DROP CONSTRAINT fk_tutoring_review,
            DROP CONSTRAINT uq_tutoring_answer_mode, DROP CONSTRAINT ck_tutoring_answer_mode,
            DROP COLUMN answer_mode, DROP COLUMN review_of;
        """ + "\n" + View);
}
