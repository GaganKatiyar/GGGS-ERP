using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Gggs.Data.Migrations.Migrations
{
    /// <inheritdoc />
    public partial class RemoveCustomerSalesLeads : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "SalesLead1EmployeeId",
                schema: "crm",
                table: "Client");

            migrationBuilder.DropColumn(
                name: "SalesLead2EmployeeId",
                schema: "crm",
                table: "Client");

            migrationBuilder.DropColumn(
                name: "SalesLead3EmployeeId",
                schema: "crm",
                table: "Client");

            migrationBuilder.DropColumn(
                name: "SuccessManagerEmployeeId",
                schema: "crm",
                table: "Client");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "SalesLead1EmployeeId",
                schema: "crm",
                table: "Client",
                type: "uniqueidentifier",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "SalesLead2EmployeeId",
                schema: "crm",
                table: "Client",
                type: "uniqueidentifier",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "SalesLead3EmployeeId",
                schema: "crm",
                table: "Client",
                type: "uniqueidentifier",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "SuccessManagerEmployeeId",
                schema: "crm",
                table: "Client",
                type: "uniqueidentifier",
                nullable: true);
        }
    }
}
