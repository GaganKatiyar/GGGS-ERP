using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Gggs.Data.Migrations.Migrations
{
    /// <inheritdoc />
    public partial class InvoiceDraftEditing : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "Unit",
                schema: "pfin",
                table: "ProjectInvoiceLine",
                type: "nvarchar(40)",
                maxLength: 40,
                nullable: true);

            migrationBuilder.AddColumn<DateOnly>(
                name: "IssuedOn",
                schema: "pfin",
                table: "ProjectInvoice",
                type: "date",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "PaymentInstructions",
                schema: "pfin",
                table: "ProjectInvoice",
                type: "nvarchar(1000)",
                maxLength: 1000,
                nullable: true);

            migrationBuilder.AddColumn<DateOnly>(
                name: "PoDate",
                schema: "pfin",
                table: "ProjectInvoice",
                type: "date",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "PoNumber",
                schema: "pfin",
                table: "ProjectInvoice",
                type: "nvarchar(100)",
                maxLength: 100,
                nullable: true);

            migrationBuilder.AddColumn<byte>(
                name: "TaxMode",
                schema: "pfin",
                table: "ProjectInvoice",
                type: "tinyint",
                nullable: false,
                defaultValue: (byte)0);

            migrationBuilder.AddColumn<string>(
                name: "Title",
                schema: "pfin",
                table: "ProjectInvoice",
                type: "nvarchar(300)",
                maxLength: 300,
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "Unit",
                schema: "pfin",
                table: "ProjectInvoiceLine");

            migrationBuilder.DropColumn(
                name: "IssuedOn",
                schema: "pfin",
                table: "ProjectInvoice");

            migrationBuilder.DropColumn(
                name: "PaymentInstructions",
                schema: "pfin",
                table: "ProjectInvoice");

            migrationBuilder.DropColumn(
                name: "PoDate",
                schema: "pfin",
                table: "ProjectInvoice");

            migrationBuilder.DropColumn(
                name: "PoNumber",
                schema: "pfin",
                table: "ProjectInvoice");

            migrationBuilder.DropColumn(
                name: "TaxMode",
                schema: "pfin",
                table: "ProjectInvoice");

            migrationBuilder.DropColumn(
                name: "Title",
                schema: "pfin",
                table: "ProjectInvoice");
        }
    }
}
