using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Ruoyu.Study.Student.Database.Migrations
{
    /// <inheritdoc />
    [DbContext(typeof(StudentDbContext))]
    [Migration("20260608150000_RemoveCheckInTables")]
    public partial class RemoveCheckInTables : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // 先删除 check_in_item（有外键依赖），再删除 check_in
            migrationBuilder.Sql("DROP TABLE IF EXISTS check_in_item;");
            migrationBuilder.Sql("DROP TABLE IF EXISTS check_in;");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // 不再重建 check_in 表，功能已移除
        }
    }
}
