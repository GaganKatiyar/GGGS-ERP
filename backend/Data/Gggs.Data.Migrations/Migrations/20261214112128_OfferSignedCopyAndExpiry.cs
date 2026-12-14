using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Gggs.Data.Migrations.Migrations
{
    /// <inheritdoc />
    public partial class OfferSignedCopyAndExpiry : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "LinkTokenSealed",
                schema: "rec",
                table: "Offer",
                type: "nvarchar(1000)",
                maxLength: 1000,
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "ReminderSentDate",
                schema: "rec",
                table: "Offer",
                type: "datetime2(3)",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "SignedCopyDate",
                schema: "rec",
                table: "Offer",
                type: "datetime2(3)",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "SignedCopyFileName",
                schema: "rec",
                table: "Offer",
                type: "nvarchar(200)",
                maxLength: 200,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "SignedCopyStorageKey",
                schema: "rec",
                table: "Offer",
                type: "nvarchar(500)",
                maxLength: 500,
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_Offer_Status_Expires",
                schema: "rec",
                table: "Offer",
                columns: new[] { "Status", "ExpiresOn" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_Offer_Status_Expires",
                schema: "rec",
                table: "Offer");

            migrationBuilder.DropColumn(
                name: "LinkTokenSealed",
                schema: "rec",
                table: "Offer");

            migrationBuilder.DropColumn(
                name: "ReminderSentDate",
                schema: "rec",
                table: "Offer");

            migrationBuilder.DropColumn(
                name: "SignedCopyDate",
                schema: "rec",
                table: "Offer");

            migrationBuilder.DropColumn(
                name: "SignedCopyFileName",
                schema: "rec",
                table: "Offer");

            migrationBuilder.DropColumn(
                name: "SignedCopyStorageKey",
                schema: "rec",
                table: "Offer");
        }
    }
}
