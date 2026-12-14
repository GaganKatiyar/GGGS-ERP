using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Gggs.Data.Migrations.Migrations
{
    /// <inheritdoc />
    public partial class OfferLetterAndCandidateLink : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTime>(
                name: "LetterDate",
                schema: "rec",
                table: "Offer",
                type: "datetime2(3)",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "LetterFileName",
                schema: "rec",
                table: "Offer",
                type: "nvarchar(200)",
                maxLength: 200,
                nullable: true);

            migrationBuilder.AddColumn<byte>(
                name: "LetterSource",
                schema: "rec",
                table: "Offer",
                type: "tinyint",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "LetterStorageKey",
                schema: "rec",
                table: "Offer",
                type: "nvarchar(500)",
                maxLength: 500,
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "LinkExpiresDate",
                schema: "rec",
                table: "Offer",
                type: "datetime2(3)",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "LinkTokenHash",
                schema: "rec",
                table: "Offer",
                type: "nvarchar(64)",
                maxLength: 64,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ResponseIp",
                schema: "rec",
                table: "Offer",
                type: "nvarchar(64)",
                maxLength: 64,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ResponseName",
                schema: "rec",
                table: "Offer",
                type: "nvarchar(200)",
                maxLength: 200,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "SentToEmail",
                schema: "rec",
                table: "Offer",
                type: "nvarchar(256)",
                maxLength: 256,
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "ViewedDate",
                schema: "rec",
                table: "Offer",
                type: "datetime2(3)",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "UX_Offer_LinkToken",
                schema: "rec",
                table: "Offer",
                column: "LinkTokenHash",
                unique: true,
                filter: "[LinkTokenHash] IS NOT NULL");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "UX_Offer_LinkToken",
                schema: "rec",
                table: "Offer");

            migrationBuilder.DropColumn(
                name: "LetterDate",
                schema: "rec",
                table: "Offer");

            migrationBuilder.DropColumn(
                name: "LetterFileName",
                schema: "rec",
                table: "Offer");

            migrationBuilder.DropColumn(
                name: "LetterSource",
                schema: "rec",
                table: "Offer");

            migrationBuilder.DropColumn(
                name: "LetterStorageKey",
                schema: "rec",
                table: "Offer");

            migrationBuilder.DropColumn(
                name: "LinkExpiresDate",
                schema: "rec",
                table: "Offer");

            migrationBuilder.DropColumn(
                name: "LinkTokenHash",
                schema: "rec",
                table: "Offer");

            migrationBuilder.DropColumn(
                name: "ResponseIp",
                schema: "rec",
                table: "Offer");

            migrationBuilder.DropColumn(
                name: "ResponseName",
                schema: "rec",
                table: "Offer");

            migrationBuilder.DropColumn(
                name: "SentToEmail",
                schema: "rec",
                table: "Offer");

            migrationBuilder.DropColumn(
                name: "ViewedDate",
                schema: "rec",
                table: "Offer");
        }
    }
}
