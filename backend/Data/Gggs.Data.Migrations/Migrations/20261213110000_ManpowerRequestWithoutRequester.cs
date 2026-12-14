using System;
using Gggs.Data;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Gggs.Data.Migrations.Migrations
{
    /// <summary>
    /// A manpower request may have no requester employee: the Tenant Admin, who has no employee record,
    /// can raise one.
    /// </summary>
    [DbContext(typeof(AppDbContext))]
    [Migration("20261213110000_ManpowerRequestWithoutRequester")]
    public partial class ManpowerRequestWithoutRequester : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AlterColumn<Guid>(
                name: "RequesterEmployeeId",
                schema: "wfp",
                table: "ManpowerRequest",
                type: "uniqueidentifier",
                nullable: true,
                oldClrType: typeof(Guid),
                oldType: "uniqueidentifier");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                IF EXISTS (SELECT 1 FROM [wfp].[ManpowerRequest] WHERE [RequesterEmployeeId] IS NULL)
                    THROW 50001, 'A manpower request has no requester employee.', 1;
                """);

            migrationBuilder.AlterColumn<Guid>(
                name: "RequesterEmployeeId",
                schema: "wfp",
                table: "ManpowerRequest",
                type: "uniqueidentifier",
                nullable: false,
                oldClrType: typeof(Guid),
                oldType: "uniqueidentifier",
                oldNullable: true);
        }
    }
}
