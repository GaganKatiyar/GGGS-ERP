using Gggs.Data;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Gggs.Data.Migrations.Migrations
{
    /// <summary>
    /// Booking types: drops the retired Additional resources and Commission values, and renumbers the order.
    /// Stops rather than leave a booking on a type that no longer exists. Data only.
    /// </summary>
    [DbContext(typeof(AppDbContext))]
    [Migration("20261212074500_RemoveTwoBookingTypes")]
    public partial class RemoveTwoBookingTypes : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                IF EXISTS (SELECT 1 FROM [sales].[Booking] WHERE [SetupJson] LIKE N'%"ADDITIONAL_RESOURCES"%' OR [SetupJson] LIKE N'%"COMMISSION"%')
                    THROW 50001, 'A booking still uses the Additional resources or Commission booking type. Move it to another type first.', 1;

                DELETE FROM [mdm].[LookupValue] WHERE [ListCode] = N'booking-type' AND [Code] IN (N'ADDITIONAL_RESOURCES', N'COMMISSION');

                UPDATE [mdm].[LookupValue] SET [SortOrder] = CASE [Code]
                    WHEN N'NEW_ORDER' THEN 10 WHEN N'ADDITIONAL_SCOPE_OR_MODULE' THEN 20 WHEN N'CONTRACT_EXTENSION' THEN 30
                    WHEN N'CHANGE_REQUEST' THEN 40 WHEN N'LICENCE_REVENUE' THEN 50 WHEN N'EXPENSE_REIMBURSEMENT' THEN 60 ELSE [SortOrder] END
                WHERE [ListCode] = N'booking-type';
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
        }
    }
}
