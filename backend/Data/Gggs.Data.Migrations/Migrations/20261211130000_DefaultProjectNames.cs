using Gggs.Data;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Gggs.Data.Migrations.Migrations
{
    /// <summary>
    /// Default projects are named "Organization Support - {department}" (the organisation's: "Organization
    /// Support - General"). Renames those still carrying the old automatic "{department} (default)" name;
    /// a name someone changed by hand is left alone. Data only: the model does not change.
    /// </summary>
    [DbContext(typeof(AppDbContext))]
    [Migration("20261211130000_DefaultProjectNames")]
    public partial class DefaultProjectNames : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                UPDATE p SET p.Name = N'Organization Support - ' + d.Name
                FROM prj.Project p JOIN org.Department d ON d.Id = p.DepartmentId
                WHERE p.Type = 10 AND p.Name = d.Name + N' (default)';

                UPDATE prj.Project SET Name = N'Organization Support - General'
                WHERE Type = 10 AND DepartmentId IS NULL AND Name = N'General (default)';
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                UPDATE p SET p.Name = d.Name + N' (default)'
                FROM prj.Project p JOIN org.Department d ON d.Id = p.DepartmentId
                WHERE p.Type = 10 AND p.Name = N'Organization Support - ' + d.Name;

                UPDATE prj.Project SET Name = N'General (default)'
                WHERE Type = 10 AND DepartmentId IS NULL AND Name = N'Organization Support - General';
                """);
        }
    }
}
