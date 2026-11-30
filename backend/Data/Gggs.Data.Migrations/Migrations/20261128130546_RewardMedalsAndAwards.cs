using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Gggs.Data.Migrations.Migrations
{
    /// <inheritdoc />
    public partial class RewardMedalsAndAwards : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<byte>(
                name: "Emblem",
                schema: "rwd",
                table: "RecognitionType",
                type: "tinyint",
                nullable: false,
                defaultValue: (byte)1);

            migrationBuilder.AddColumn<byte>(
                name: "Metal",
                schema: "rwd",
                table: "RecognitionType",
                type: "tinyint",
                nullable: false,
                defaultValue: (byte)1);

            migrationBuilder.AddColumn<byte>(
                name: "Period",
                schema: "rwd",
                table: "RecognitionType",
                type: "tinyint",
                nullable: false,
                defaultValue: (byte)1);

            migrationBuilder.AddColumn<byte>(
                name: "Tier",
                schema: "rwd",
                table: "RecognitionType",
                type: "tinyint",
                nullable: false,
                defaultValue: (byte)2);

            migrationBuilder.AddColumn<byte>(
                name: "Trophy",
                schema: "rwd",
                table: "RecognitionType",
                type: "tinyint",
                nullable: false,
                defaultValue: (byte)1);

            migrationBuilder.AddColumn<DateTime>(
                name: "UnboxedAt",
                schema: "rwd",
                table: "Recognition",
                type: "datetime2(3)",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_Recognition_TenantId_Recipient_Sealed",
                schema: "rwd",
                table: "Recognition",
                columns: new[] { "TenantId", "RecipientEmployeeId" },
                filter: "[UnboxedAt] IS NULL AND [IsDeleted] = 0");

            // Recognition given before the Wall of Fame counts as opened, so nobody meets a pile of old medals to unbox.
            migrationBuilder.Sql("UPDATE [rwd].[Recognition] SET [UnboxedAt] = [CreatedDate] WHERE [UnboxedAt] IS NULL;");

            // The starter types get their medal or trophy, and organisations that already exist get the
            // medals and awards added with the Wall of Fame. Keep in step with RewardDefaults.Types.
            // Tier: 1 Bronze, 2 Silver, 3 Gold, 4 Platinum. Emblem: 1 Star, 2 Bolt, 3 Heart.
            // Trophy: 1 Cup, 2 Star, 3 Crystal, 4 Laurel. Metal: 1 Gold, 2 Silver, 3 Platinum, 4 Rose,
            // 5 Blue glass, 6 Rose glass. Period: 1 Any time, 2 Quarterly, 3 Annual. Kind: 1 Peer, 2 Manager, 3 Award.
            migrationBuilder.Sql("""
                DECLARE @types TABLE ([Code] nvarchar(30), [Name] nvarchar(100), [Description] nvarchar(500), [Kind] tinyint, [Points] int, [Approval] bit, [Cash] decimal(18, 2), [Tier] tinyint, [Emblem] tinyint, [Trophy] tinyint, [Metal] tinyint, [Period] tinyint);
                INSERT INTO @types VALUES
                    (N'THANKS', N'Thank you', N'A quick thanks to a colleague who helped.', 1, 50, 0, NULL, 1, 3, 1, 1, 1),
                    (N'TEAM_PLAYER', N'Team player', N'Went out of their way for the team.', 1, 100, 0, NULL, 2, 3, 1, 1, 1),
                    (N'GO_GETTER', N'Go-getter', N'Took the lead on something nobody asked them to.', 1, 150, 0, NULL, 2, 2, 1, 1, 1),
                    (N'CUSTOMER_HERO', N'Customer hero', N'Delighted a customer or client.', 2, 300, 0, NULL, 3, 1, 1, 1, 1),
                    (N'MENTOR', N'Mentor', N'Grew someone else through coaching or sharing what they know.', 2, 300, 0, NULL, 3, 2, 1, 1, 1),
                    (N'SPOT_AWARD', N'Spot award', N'Outstanding work deserving an on-the-spot award.', 2, 1000, 1, 2000, 4, 1, 1, 1, 1),
                    (N'STAR_QUARTER', N'Star of the quarter', N'The quarter''s standout contributor.', 3, 5000, 1, 10000, 3, 1, 2, 2, 2),
                    (N'EMPLOYEE_YEAR', N'Employee of the Year', N'The year''s most outstanding contributor, presented at Annual Day.', 3, 5000, 0, NULL, 3, 1, 1, 1, 3),
                    (N'INNOVATOR_YEAR', N'Innovator of the Year', N'An idea that changed how we work.', 3, 3000, 0, NULL, 3, 1, 3, 5, 3),
                    (N'RISING_STAR', N'Rising Star', N'Made a mark in their first years with us.', 3, 3000, 0, NULL, 3, 1, 2, 1, 3),
                    (N'LEADERSHIP', N'Leadership Excellence', N'Led people and work through the year with care.', 3, 3000, 0, NULL, 3, 1, 4, 3, 3),
                    (N'TEAM_SPIRIT', N'Team Spirit Award', N'The person who held the team together.', 3, 2000, 0, NULL, 3, 1, 1, 4, 3),
                    (N'CUSTOMER_CHAMPION', N'Customer Champion', N'Put customers first, all year.', 3, 2000, 0, NULL, 3, 1, 3, 6, 3);

                UPDATE t SET t.[Tier] = d.[Tier], t.[Emblem] = d.[Emblem], t.[Trophy] = d.[Trophy], t.[Metal] = d.[Metal], t.[Period] = CASE WHEN t.[Kind] = 3 THEN d.[Period] ELSE 1 END
                FROM [rwd].[RecognitionType] t
                JOIN @types d ON d.[Code] = t.[Code];

                INSERT INTO [rwd].[RecognitionType] ([Id], [TenantId], [Code], [Name], [Description], [Kind], [Points], [RequiresApproval], [CashAmount], [IsActive], [IsDeleted], [CreatedBy], [CreatedDate], [Tier], [Emblem], [Trophy], [Metal], [Period])
                SELECT NEWID(), o.[TenantId], d.[Code], d.[Name], d.[Description], d.[Kind], d.[Points], d.[Approval], d.[Cash], 1, 0, '00000000-0000-0000-0000-000000000000', SYSUTCDATETIME(), d.[Tier], d.[Emblem], d.[Trophy], d.[Metal], d.[Period]
                FROM (SELECT DISTINCT [TenantId] FROM [rwd].[RecognitionType]) o
                CROSS JOIN @types d
                WHERE NOT EXISTS (SELECT 1 FROM [rwd].[RecognitionType] x WHERE x.[TenantId] = o.[TenantId] AND x.[Code] = d.[Code]);
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // The types added here go again, unless someone has already been given one.
            migrationBuilder.Sql("""
                DELETE t FROM [rwd].[RecognitionType] t
                WHERE t.[Code] IN (N'GO_GETTER', N'MENTOR', N'EMPLOYEE_YEAR', N'INNOVATOR_YEAR', N'RISING_STAR', N'LEADERSHIP', N'TEAM_SPIRIT', N'CUSTOMER_CHAMPION')
                  AND NOT EXISTS (SELECT 1 FROM [rwd].[Recognition] r WHERE r.[TypeId] = t.[Id]);
                """);

            migrationBuilder.DropIndex(
                name: "IX_Recognition_TenantId_Recipient_Sealed",
                schema: "rwd",
                table: "Recognition");

            migrationBuilder.DropColumn(
                name: "Emblem",
                schema: "rwd",
                table: "RecognitionType");

            migrationBuilder.DropColumn(
                name: "Metal",
                schema: "rwd",
                table: "RecognitionType");

            migrationBuilder.DropColumn(
                name: "Period",
                schema: "rwd",
                table: "RecognitionType");

            migrationBuilder.DropColumn(
                name: "Tier",
                schema: "rwd",
                table: "RecognitionType");

            migrationBuilder.DropColumn(
                name: "Trophy",
                schema: "rwd",
                table: "RecognitionType");

            migrationBuilder.DropColumn(
                name: "UnboxedAt",
                schema: "rwd",
                table: "Recognition");
        }
    }
}
