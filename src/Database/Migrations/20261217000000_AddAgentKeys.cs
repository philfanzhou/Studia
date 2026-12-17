using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Ruoyu.Study.Student.Database.Migrations;

[DbContext(typeof(StudentDbContext))]
[Migration("20261217000000_AddAgentKeys")]
public sealed class AddAgentKeys : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder) => migrationBuilder.Sql(AgentKeyStore.Schema);
    protected override void Down(MigrationBuilder migrationBuilder) => migrationBuilder.Sql("""
        DO $$ BEGIN
            IF EXISTS (SELECT FROM agent_key) THEN
                RAISE EXCEPTION 'Cannot drop populated agent keys';
            END IF;
        END $$;
        DROP TABLE agent_key_student, agent_key;
        """);
}
