using Gggs.Data;
using Gggs.Modules.Sales.Domain;
using Microsoft.EntityFrameworkCore;

namespace Gggs.Modules.Sales.Infrastructure;

/// <summary>The Sales module's tables, in the <c>sales</c> schema.</summary>
internal sealed class SalesModel : IModuleModel
{
    public const string Schema = "sales";

    public void Configure(ModelBuilder modelBuilder)
    {
        ArgumentNullException.ThrowIfNull(modelBuilder);

        modelBuilder.Entity<SalesBooking>(entity =>
        {
            entity.ToTable("Booking", Schema);
            entity.Property(booking => booking.Reference).HasMaxLength(40).IsRequired();
            entity.Property(booking => booking.TypeCode).HasMaxLength(64).IsRequired();
            entity.Property(booking => booking.Status).HasConversion<byte>();
            entity.Property(booking => booking.Model).HasConversion<byte>();
            entity.Property(booking => booking.BillingPeriod).HasConversion<byte?>();
            entity.Property(booking => booking.CustomerName).HasMaxLength(200).IsRequired();
            entity.Property(booking => booking.ProjectTitle).HasMaxLength(200).IsRequired();
            entity.Property(booking => booking.PoNumber).HasMaxLength(100);
            entity.Property(booking => booking.DeliveryLocationCode).HasMaxLength(64);
            entity.Property(booking => booking.OfferingCodes).HasMaxLength(2000).IsRequired();
            entity.Property(booking => booking.Currency).HasMaxLength(3).IsRequired();
            entity.Property(booking => booking.BookedValue).HasPrecision(18, 2);
            entity.Property(booking => booking.BudgetedHours).HasPrecision(12, 2);
            entity.Property(booking => booking.ValueUsd).HasPrecision(18, 2);
            entity.Property(booking => booking.ValueInr).HasPrecision(18, 2);
            entity.Property(booking => booking.NotesToDelivery).HasMaxLength(4000);
            entity.Property(booking => booking.NotesToAccounts).HasMaxLength(4000);
            entity.Property(booking => booking.DecisionComment).HasMaxLength(2000);
            entity.Property(booking => booking.CustomerJson);
            entity.Property(booking => booking.ContactsJson).IsRequired();
            entity.Property(booking => booking.MilestonesJson).IsRequired();
            entity.Property(booking => booking.RatesJson).IsRequired();
            entity.Property(booking => booking.CustomValuesJson).IsRequired();
            entity.HasIndex(booking => new { booking.TenantId, booking.Reference })
                .HasDatabaseName("UX_Booking_TenantId_Reference")
                .IsUnique()
                .HasFilter("[IsDeleted] = 0");
            entity.HasIndex(booking => new { booking.TenantId, booking.FiscalYear, booking.Status }).HasDatabaseName("IX_Booking_TenantId_Year_Status");
            entity.HasIndex(booking => new { booking.TenantId, booking.OwnerEmployeeId }).HasDatabaseName("IX_Booking_TenantId_Owner");
            entity.HasIndex(booking => new { booking.TenantId, booking.ProjectId }).HasDatabaseName("IX_Booking_TenantId_Project");
            entity.Ignore(booking => booking.Category);
            entity.Ignore(booking => booking.Customer);
            entity.Ignore(booking => booking.Contacts);
            entity.Ignore(booking => booking.Milestones);
            entity.Ignore(booking => booking.Rates);
            entity.Ignore(booking => booking.CustomValues);
            entity.Ignore(booking => booking.Setup);
            entity.Ignore(booking => booking.Offerings);
            entity.Ignore(booking => booking.IsLocked);
            entity.Ignore(booking => booking.DomainEvents);
        });

        modelBuilder.Entity<BookingAttachment>(entity =>
        {
            entity.ToTable("BookingAttachment", Schema);
            entity.Property(file => file.Purpose).HasConversion<byte>();
            entity.Property(file => file.DocumentTypeCode).HasMaxLength(64);
            entity.Property(file => file.FileName).HasMaxLength(260).IsRequired();
            entity.Property(file => file.ContentType).HasMaxLength(100).IsRequired();
            entity.Property(file => file.StorageKey).HasMaxLength(400).IsRequired();
            entity.HasOne<SalesBooking>().WithMany().HasForeignKey(file => file.BookingId).OnDelete(DeleteBehavior.Restrict);
            entity.HasIndex(file => new { file.TenantId, file.BookingId }).HasDatabaseName("IX_BookingAttachment_TenantId_Booking");
            entity.Ignore(file => file.DomainEvents);
        });

        modelBuilder.Entity<FormField>(entity =>
        {
            entity.ToTable("FormField", Schema);
            entity.Property(field => field.Form).HasMaxLength(40).IsRequired();
            entity.Property(field => field.Key).HasMaxLength(80).IsRequired();
            entity.Property(field => field.Section).HasMaxLength(60).IsRequired();
            entity.Property(field => field.Label).HasMaxLength(120).IsRequired();
            entity.Property(field => field.Kind).HasConversion<byte>();
            entity.Property(field => field.Type).HasConversion<byte>();
            entity.Property(field => field.Help).HasMaxLength(300);
            entity.Property(field => field.ListCode).HasMaxLength(32);
            entity.Property(field => field.OptionsJson).IsRequired();
            entity.HasIndex(field => new { field.TenantId, field.Form, field.Key })
                .HasDatabaseName("UX_FormField_TenantId_Form_Key")
                .IsUnique()
                .HasFilter("[IsDeleted] = 0");
            entity.Ignore(field => field.Options);
            entity.Ignore(field => field.DomainEvents);
        });
    }
}

internal static class SalesData
{
    extension(AppDbContext db)
    {
        public DbSet<SalesBooking> SalesBookings => db.Set<SalesBooking>();

        public DbSet<BookingAttachment> BookingAttachments => db.Set<BookingAttachment>();

        public DbSet<FormField> FormFields => db.Set<FormField>();
    }
}
