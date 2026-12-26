using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Ruoyu.Study.Student.Database.Migrations;

[DbContext(typeof(StudentDbContext))]
[Migration("20261226010000_AddTutoringSoftDeletion")]
public sealed class AddTutoringSoftDeletion : Migration
{
    internal const string Sql = """
        ALTER TABLE tutoring_conversation
            ADD COLUMN IF NOT EXISTS deleted_at timestamptz,
            ADD COLUMN IF NOT EXISTS deleted_by uuid,
            ADD COLUMN IF NOT EXISTS delete_reason varchar(500);

        CREATE TABLE IF NOT EXISTS tutoring_conversation_audit (
            id bigint GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
            student_id uuid NOT NULL, conversation_id uuid NOT NULL,
            action text NOT NULL CHECK (action IN ('delete','restore')),
            actor_id uuid NOT NULL, occurred_at timestamptz NOT NULL, reason varchar(500),
            FOREIGN KEY(student_id,conversation_id)
                REFERENCES tutoring_conversation(student_id,id) ON DELETE CASCADE
        );
        CREATE INDEX IF NOT EXISTS ix_tutoring_conversation_audit
            ON tutoring_conversation_audit(student_id,conversation_id,id);

        CREATE OR REPLACE VIEW tutoring_visible_execution AS
            SELECT e.* FROM tutoring_execution e
            JOIN tutoring_conversation c ON c.student_id=e.student_id AND c.id=e.conversation_id
            WHERE c.deleted_at IS NULL;
        """;

    protected override void Up(MigrationBuilder migrationBuilder) => migrationBuilder.Sql(Sql);

    protected override void Down(MigrationBuilder migrationBuilder) => migrationBuilder.Sql("""
        DO $$ BEGIN
            IF EXISTS (SELECT FROM tutoring_conversation WHERE deleted_at IS NOT NULL)
               OR EXISTS (SELECT FROM tutoring_conversation_audit) THEN
                RAISE EXCEPTION 'Cannot discard hidden conversations or their audit history';
            END IF;
        END $$;
        DROP VIEW tutoring_visible_execution;
        DROP TABLE tutoring_conversation_audit;
        ALTER TABLE tutoring_conversation DROP COLUMN deleted_at, DROP COLUMN deleted_by, DROP COLUMN delete_reason;
        """);
}
