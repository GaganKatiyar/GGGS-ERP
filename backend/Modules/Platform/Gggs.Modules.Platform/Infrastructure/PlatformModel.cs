using Gggs.Data;
using Gggs.Modules.Platform.Domain.Audit;
using Gggs.Modules.Platform.Domain.Settings;
using Microsoft.EntityFrameworkCore;

namespace Gggs.Modules.Platform.Infrastructure;

/// <summary>
/// The Platform module's tables in the HR database, in the <c>platform</c> schema: the organisation's
/// settings, its audit log, and the last licence read from the register.
/// <para>
/// The customer, plan and subscription are not here: they live in the platform console's database
/// (the GGGSPlatform database), which the HR application reads through <see cref="PlatformCatalogDbContext"/>.
/// </para>
/// </summary>
internal sealed class PlatformModel : IModuleModel
{
    public const string Schema = "platform";

    public void Configure(ModelBuilder modelBuilder)
    {
        ArgumentNullException.ThrowIfNull(modelBuilder);

        modelBuilder.Entity<OrganisationSetting>(entity =>
        {
            entity.ToTable("OrganisationSetting", Schema);
            entity.Property(setting => setting.Module).HasMaxLength(50).IsRequired();
            entity.Property(setting => setting.Key).HasMaxLength(100).IsRequired();
            entity.Property(setting => setting.ValueJson).IsRequired();

            entity.HasIndex(setting => new { setting.Module, setting.Key })
                .HasDatabaseName("UX_OrganisationSetting_Module_Key")
                .IsUnique()
                .HasFilter("[IsDeleted] = 0");
        });

        modelBuilder.Entity<AuditLog>(entity =>
        {
            entity.ToTable("AuditLog", Schema, table => table.HasComment(
                "Append-only. Fed exclusively by AuditEntryConsumer; nothing else writes here."));
            entity.Property(log => log.Service).HasMaxLength(50).IsRequired();
            entity.Property(log => log.Action).HasMaxLength(30).IsRequired();
            entity.Property(log => log.EntityType).HasMaxLength(200).IsRequired();
            entity.Property(log => log.EntityId).HasMaxLength(100).IsRequired();
            entity.Property(log => log.CorrelationId).HasMaxLength(100);

            // The log viewer's two access paths: "everything about this record" and "everything
            // in this window".
            entity.HasIndex(log => new { log.EntityType, log.EntityId, log.OccurredDate })
                .HasDatabaseName("IX_AuditLog_EntityType_EntityId_OccurredDate");
            entity.HasIndex(log => log.OccurredDate)
                .HasDatabaseName("IX_AuditLog_OccurredDate");

            entity.Ignore(log => log.DomainEvents);
        });

        modelBuilder.Entity<LicenceCopy>(entity =>
        {
            entity.ToTable("LicenceCopy", Schema, table => table.HasComment(
                "One row: the organisation's profile and licence as last read from the register, used while the register cannot be reached."));
            entity.Property(copy => copy.Id).ValueGeneratedNever();
            entity.Property(copy => copy.CustomerCode).HasMaxLength(32).IsRequired();
            entity.Property(copy => copy.Json).IsRequired();
        });
    }
}

/// <summary>The Platform module's tables, as typed sets on the shared context.</summary>
internal static class PlatformData
{
    extension(AppDbContext db)
    {
        public DbSet<OrganisationSetting> OrganisationSettings => db.Set<OrganisationSetting>();

        public DbSet<AuditLog> AuditLogs => db.Set<AuditLog>();

        public DbSet<LicenceCopy> LicenceCopies => db.Set<LicenceCopy>();
    }
}
