using Gggs.Data;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Gggs.Data.Migrations.Migrations
{
    /// <summary>
    /// Project categories: drops the retired COE Training, Damco Accelerator and Task Based values (none in use),
    /// renames the codes DAMCO_APPLICATION and DAMCO_PRODUCT to GGGS_APPLICATION and GGGS_PRODUCT (a project or
    /// booking set up on the old code moves with it), and renumbers the order. Data only.
    /// </summary>
    [DbContext(typeof(AppDbContext))]
    [Migration("20261212073000_TidyProjectCategories")]
    public partial class TidyProjectCategories : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                IF EXISTS (SELECT 1 FROM [prj].[Project] WHERE [Category] IN (N'COE_TRAINING', N'DAMCO_ACCELERATOR', N'TASK_BASED'))
                    OR EXISTS (SELECT 1 FROM [sales].[Booking] WHERE [SetupJson] LIKE N'%"COE_TRAINING"%' OR [SetupJson] LIKE N'%"DAMCO_ACCELERATOR"%' OR [SetupJson] LIKE N'%"TASK_BASED"%')
                    THROW 50001, 'A project or booking still uses the COE Training, Damco Accelerator or Task Based category. Move it to another category first.', 1;

                DELETE FROM [mdm].[LookupValue]
                WHERE [ListCode] = N'project-category' AND [Code] IN (N'COE_TRAINING', N'DAMCO_ACCELERATOR', N'TASK_BASED');

                UPDATE [mdm].[LookupValue] SET [Code] = N'GGGS_APPLICATION' WHERE [ListCode] = N'project-category' AND [Code] = N'DAMCO_APPLICATION';
                UPDATE [mdm].[LookupValue] SET [Code] = N'GGGS_PRODUCT' WHERE [ListCode] = N'project-category' AND [Code] = N'DAMCO_PRODUCT';
                UPDATE [prj].[Project] SET [Category] = N'GGGS_APPLICATION' WHERE [Category] = N'DAMCO_APPLICATION';
                UPDATE [prj].[Project] SET [Category] = N'GGGS_PRODUCT' WHERE [Category] = N'DAMCO_PRODUCT';
                UPDATE [sales].[Booking] SET [SetupJson] = REPLACE(REPLACE([SetupJson], N'"DAMCO_APPLICATION"', N'"GGGS_APPLICATION"'), N'"DAMCO_PRODUCT"', N'"GGGS_PRODUCT"')
                WHERE [SetupJson] LIKE N'%"DAMCO_APPLICATION"%' OR [SetupJson] LIKE N'%"DAMCO_PRODUCT"%';

                UPDATE [mdm].[LookupValue] SET [SortOrder] = CASE [Code]
                    WHEN N'BENCH' THEN 10 WHEN N'CLIENT_POC' THEN 20 WHEN N'GGGS_APPLICATION' THEN 30
                    WHEN N'GGGS_PRODUCT' THEN 40 WHEN N'DELIVERY' THEN 50 ELSE [SortOrder] END
                WHERE [ListCode] = N'project-category';
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                UPDATE [mdm].[LookupValue] SET [Code] = N'DAMCO_APPLICATION' WHERE [ListCode] = N'project-category' AND [Code] = N'GGGS_APPLICATION';
                UPDATE [mdm].[LookupValue] SET [Code] = N'DAMCO_PRODUCT' WHERE [ListCode] = N'project-category' AND [Code] = N'GGGS_PRODUCT';
                UPDATE [prj].[Project] SET [Category] = N'DAMCO_APPLICATION' WHERE [Category] = N'GGGS_APPLICATION';
                UPDATE [prj].[Project] SET [Category] = N'DAMCO_PRODUCT' WHERE [Category] = N'GGGS_PRODUCT';
                """);
        }
    }
}
