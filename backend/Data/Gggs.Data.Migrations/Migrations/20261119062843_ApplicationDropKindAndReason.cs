using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Gggs.Data.Migrations.Migrations
{
    /// <inheritdoc />
    public partial class ApplicationDropKindAndReason : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<byte>(
                name: "DropKind",
                schema: "rec",
                table: "Application",
                type: "tinyint",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "DropReason",
                schema: "rec",
                table: "Application",
                type: "nvarchar(40)",
                maxLength: 40,
                nullable: true);

            // Existing dropped applications: withdrawn = backed out; an offer decline was saved as a
            // rejection reading "Declined the offer…" and is now a withdrawal of its own kind; the rest
            // were rejected by us. Applications closed when a position filled get that reason.
            migrationBuilder.Sql("""
                UPDATE [rec].[Application]
                SET [DropKind] = CASE
                        WHEN [Stage] = 8 THEN 2
                        WHEN [RejectionReason] LIKE N'Declined the offer%' THEN 3
                        ELSE 1 END,
                    [DropReason] = CASE WHEN [RejectionReason] = N'The position has been filled.' THEN N'PositionClosed' END,
                    [Stage] = CASE WHEN [Stage] = 7 AND [RejectionReason] LIKE N'Declined the offer%' THEN 8 ELSE [Stage] END
                WHERE [Stage] IN (7, 8);
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "DropKind",
                schema: "rec",
                table: "Application");

            migrationBuilder.DropColumn(
                name: "DropReason",
                schema: "rec",
                table: "Application");
        }
    }
}
