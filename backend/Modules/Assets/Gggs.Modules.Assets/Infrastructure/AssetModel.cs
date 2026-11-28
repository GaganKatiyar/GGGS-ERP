using Gggs.Data;
using Gggs.Modules.Assets.Domain;
using Microsoft.EntityFrameworkCore;

namespace Gggs.Modules.Assets.Infrastructure;

/// <summary>The Assets module's tables, in the <c>ast</c> schema.</summary>
internal sealed class AssetModel : IModuleModel
{
    public const string Schema = "ast";

    public void Configure(ModelBuilder modelBuilder)
    {
        ArgumentNullException.ThrowIfNull(modelBuilder);

        modelBuilder.Entity<AssetCategory>(entity =>
        {
            entity.ToTable("Category", Schema);
            entity.Property(row => row.Code).HasMaxLength(30);
            entity.Property(row => row.Name).HasMaxLength(100);
            entity.Property(row => row.Module).HasConversion<byte>();
            entity.Property(row => row.Tracking).HasConversion<byte>();
            entity.Property(row => row.TagPrefix).HasMaxLength(12);
            entity.Property(row => row.AssignableTo).HasConversion<int>();
            entity.HasIndex(row => new { row.TenantId, row.Code }).HasDatabaseName("UX_Category_TenantId_Code").IsUnique().HasFilter("[IsDeleted] = 0");
            entity.Ignore(row => row.EffectiveTagPrefix);
            entity.Ignore(row => row.DomainEvents);
        });

        modelBuilder.Entity<InventoryPlace>(entity =>
        {
            entity.ToTable("Place", Schema);
            entity.Property(row => row.Name).HasMaxLength(100);
            entity.Property(row => row.Notes).HasMaxLength(500);
            entity.Property(row => row.Kind).HasConversion<byte>();
            entity.HasOne<InventoryPlace>().WithMany().HasForeignKey(row => row.ParentId).OnDelete(DeleteBehavior.Restrict);
            entity.HasIndex(row => new { row.TenantId, row.ParentId }).HasDatabaseName("IX_Place_TenantId_Parent");
            entity.Ignore(row => row.TakesAssignments);
            entity.Ignore(row => row.DomainEvents);
        });

        modelBuilder.Entity<StockItem>(entity =>
        {
            entity.ToTable("StockItem", Schema);
            entity.Property(row => row.Name).HasMaxLength(200);
            entity.Property(row => row.Unit).HasMaxLength(30);
            entity.Property(row => row.Quantity).HasPrecision(18, 2);
            entity.Property(row => row.ReorderLevel).HasPrecision(18, 2);
            entity.HasOne<AssetCategory>().WithMany().HasForeignKey(row => row.CategoryId).OnDelete(DeleteBehavior.Restrict);
            entity.HasOne<InventoryPlace>().WithMany().HasForeignKey(row => row.StorePlaceId).OnDelete(DeleteBehavior.Restrict);
            entity.HasIndex(row => new { row.TenantId, row.StorePlaceId, row.Name }).HasDatabaseName("UX_StockItem_TenantId_Store_Name").IsUnique().HasFilter("[IsDeleted] = 0");
            entity.Ignore(row => row.IsLow);
            entity.Ignore(row => row.DomainEvents);
        });

        modelBuilder.Entity<StockMovement>(entity =>
        {
            entity.ToTable("StockMovement", Schema);
            entity.Property(row => row.Kind).HasConversion<byte>();
            entity.Property(row => row.Target).HasConversion<byte>();
            entity.Property(row => row.Quantity).HasPrecision(18, 2);
            entity.Property(row => row.UnitCost).HasPrecision(18, 2);
            entity.Property(row => row.Purpose).HasMaxLength(100);
            entity.Property(row => row.Vendor).HasMaxLength(200);
            entity.Property(row => row.InvoiceNumber).HasMaxLength(50);
            entity.Property(row => row.Note).HasMaxLength(500);
            entity.HasOne<StockItem>().WithMany().HasForeignKey(row => row.StockItemId).OnDelete(DeleteBehavior.Restrict);
            entity.HasIndex(row => new { row.TenantId, row.StockItemId }).HasDatabaseName("IX_StockMovement_TenantId_Item");
            entity.Ignore(row => row.DomainEvents);
        });

        modelBuilder.Entity<Asset>(entity =>
        {
            entity.ToTable("Asset", Schema);
            entity.Property(row => row.Tag).HasMaxLength(30);
            entity.Property(row => row.Name).HasMaxLength(200);
            entity.Property(row => row.Make).HasMaxLength(100);
            entity.Property(row => row.Model).HasMaxLength(100);
            entity.Property(row => row.SerialNumber).HasMaxLength(100);
            entity.Property(row => row.PurchaseCost).HasPrecision(18, 2);
            entity.Property(row => row.Vendor).HasMaxLength(200);
            entity.Property(row => row.Notes).HasMaxLength(2000);
            entity.Property(row => row.Status).HasConversion<byte>();
            entity.Property(row => row.Condition).HasConversion<byte>();
            entity.Property(row => row.HolderKind).HasConversion<byte>();
            entity.Property(row => row.ClientSite).HasMaxLength(200);
            entity.Property(row => row.Accessories).HasMaxLength(300);
            entity.Property(row => row.RepairVendor).HasMaxLength(200);
            entity.HasOne<AssetCategory>().WithMany().HasForeignKey(row => row.CategoryId).OnDelete(DeleteBehavior.Restrict);
            entity.HasOne<InventoryPlace>().WithMany().HasForeignKey(row => row.PlaceId).OnDelete(DeleteBehavior.Restrict);
            entity.HasOne<InventoryPlace>().WithMany().HasForeignKey(row => row.StorePlaceId).OnDelete(DeleteBehavior.Restrict);
            entity.HasIndex(row => new { row.TenantId, row.PlaceId }).HasDatabaseName("IX_Asset_TenantId_Place");
            entity.HasIndex(row => new { row.TenantId, row.ClientId }).HasDatabaseName("IX_Asset_TenantId_Client");
            entity.HasIndex(row => new { row.TenantId, row.Tag }).HasDatabaseName("UX_Asset_TenantId_Tag").IsUnique().HasFilter("[IsDeleted] = 0");
            entity.HasIndex(row => new { row.TenantId, row.AssignedEmployeeId }).HasDatabaseName("IX_Asset_TenantId_AssignedEmployee");
            entity.HasIndex(row => new { row.TenantId, row.Status }).HasDatabaseName("IX_Asset_TenantId_Status");
            entity.Ignore(row => row.DomainEvents);
        });

        modelBuilder.Entity<AssetEvent>(entity =>
        {
            entity.ToTable("AssetEvent", Schema);
            entity.Property(row => row.Kind).HasConversion<byte>();
            entity.Property(row => row.Cost).HasPrecision(18, 2);
            entity.Property(row => row.Note).HasMaxLength(1000);
            entity.HasOne<Asset>().WithMany().HasForeignKey(row => row.AssetId).OnDelete(DeleteBehavior.Restrict);
            entity.HasIndex(row => new { row.TenantId, row.AssetId }).HasDatabaseName("IX_AssetEvent_TenantId_Asset");
            entity.Ignore(row => row.DomainEvents);
        });

        modelBuilder.Entity<AssetRequest>(entity =>
        {
            entity.ToTable("Request", Schema);
            entity.Property(row => row.Reason).HasMaxLength(1000);
            entity.Property(row => row.Response).HasMaxLength(1000);
            entity.Property(row => row.Status).HasConversion<byte>();
            entity.HasOne<AssetCategory>().WithMany().HasForeignKey(row => row.CategoryId).OnDelete(DeleteBehavior.Restrict);
            entity.HasIndex(row => new { row.TenantId, row.EmployeeId }).HasDatabaseName("IX_Request_TenantId_Employee");
            entity.Ignore(row => row.DomainEvents);
        });
    }
}

internal static class AssetData
{
    extension(AppDbContext db)
    {
        public DbSet<AssetCategory> AssetCategories => db.Set<AssetCategory>();

        public DbSet<Asset> Assets => db.Set<Asset>();

        public DbSet<AssetEvent> AssetEvents => db.Set<AssetEvent>();

        public DbSet<AssetRequest> AssetRequests => db.Set<AssetRequest>();

        public DbSet<InventoryPlace> InventoryPlaces => db.Set<InventoryPlace>();

        public DbSet<StockItem> StockItems => db.Set<StockItem>();

        public DbSet<StockMovement> StockMovements => db.Set<StockMovement>();
    }
}
