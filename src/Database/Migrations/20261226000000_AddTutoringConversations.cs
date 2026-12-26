using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Ruoyu.Study.Student.Database.Migrations;

[DbContext(typeof(StudentDbContext))]
[Migration("20261226000000_AddTutoringConversations")]
public sealed class AddTutoringConversations : Migration
{
    internal const string Sql = """
        CREATE TABLE IF NOT EXISTS tutoring_conversation (
            student_id uuid NOT NULL REFERENCES student_profile(id) ON DELETE CASCADE,
            id uuid NOT NULL,
            title text NOT NULL,
            title_execution_id uuid,
            title_pending_until timestamptz,
            PRIMARY KEY(student_id,id)
        );
        DO $$ BEGIN
            IF EXISTS (SELECT FROM information_schema.columns WHERE table_schema=current_schema()
                       AND table_name='tutoring_execution' AND column_name='title') THEN
                INSERT INTO tutoring_conversation(student_id,id,title)
                SELECT DISTINCT ON (student_id,conversation_id) student_id,conversation_id,title
                FROM tutoring_execution ORDER BY student_id,conversation_id,position
                ON CONFLICT DO NOTHING;
                ALTER TABLE tutoring_execution ADD CONSTRAINT fk_tutoring_conversation
                    FOREIGN KEY(student_id,conversation_id)
                    REFERENCES tutoring_conversation(student_id,id) ON DELETE CASCADE;
                ALTER TABLE tutoring_execution DROP COLUMN title;
            END IF;
        END $$;
        """;

    protected override void Up(MigrationBuilder migrationBuilder) => migrationBuilder.Sql(Sql);

    protected override void Down(MigrationBuilder migrationBuilder) => migrationBuilder.Sql("""
        ALTER TABLE tutoring_execution ADD COLUMN title text;
        UPDATE tutoring_execution e SET title=c.title FROM tutoring_conversation c
        WHERE c.student_id=e.student_id AND c.id=e.conversation_id;
        ALTER TABLE tutoring_execution ALTER COLUMN title SET NOT NULL;
        ALTER TABLE tutoring_execution DROP CONSTRAINT fk_tutoring_conversation;
        DROP TABLE tutoring_conversation;
        """);
}
