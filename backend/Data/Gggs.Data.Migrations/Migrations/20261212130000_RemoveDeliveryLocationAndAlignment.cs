using Gggs.Data;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Gggs.Data.Migrations.Migrations
{
    /// <summary>
    /// Removes the delivery location from sales bookings and the product / service alignment from projects:
    /// both columns, both master data lists and the booking form's delivery location field.
    /// Stops if a custom booking field still takes its options from either list.
    /// </summary>
    [DbContext(typeof(AppDbContext))]
    [Migration("20261212130000_RemoveDeliveryLocationAndAlignment")]
    public partial class RemoveDeliveryLocationAndAlignment : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                IF EXISTS (SELECT 1 FROM [sales].[FormField] WHERE [IsDeleted] = 0 AND [ListCode] IN (N'delivery-location', N'product-alignment'))
                    THROW 50001, 'A custom booking field still uses the Delivery locations or Product and service alignment list. Remove that field first.', 1;

                DELETE FROM [sales].[FormField] WHERE [Form] = N'booking' AND [Key] = N'project.location';
                DELETE FROM [mdm].[LookupValue] WHERE [ListCode] IN (N'delivery-location', N'product-alignment');
                """);

            migrationBuilder.DropColumn(name: "DeliveryLocationCode", schema: "sales", table: "Booking");
            migrationBuilder.DropColumn(name: "AlignmentCodes", schema: "prj", table: "Project");
        }

        /// <summary>Brings the columns back empty; the list values are not restored.</summary>
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "AlignmentCodes", schema: "prj", table: "Project", type: "nvarchar(2000)", maxLength: 2000, nullable: true);
            migrationBuilder.AddColumn<string>(
                name: "DeliveryLocationCode", schema: "sales", table: "Booking", type: "nvarchar(64)", maxLength: 64, nullable: true);
        }
    }
}
