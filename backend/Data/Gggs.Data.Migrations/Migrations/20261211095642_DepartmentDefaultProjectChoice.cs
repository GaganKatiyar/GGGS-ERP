using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Gggs.Data.Migrations.Migrations
{
    /// <inheritdoc />
    public partial class DepartmentDefaultProjectChoice : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "HasDefaultProject",
                schema: "org",
                table: "Department",
                type: "bit",
                nullable: false,
                defaultValue: false);

            // Departments keep their default project; functions now use their department's, so any
            // own project a function had is closed by the next default-project sync.
            migrationBuilder.Sql("UPDATE org.Department SET HasDefaultProject = 1 WHERE ParentDepartmentId IS NULL;");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "HasDefaultProject",
                schema: "org",
                table: "Department");
        }
    }
}
