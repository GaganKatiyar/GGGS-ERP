using Gggs.BuildingBlocks.Installation;
using Gggs.Modules.Platform.Domain.Subscriptions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata;

namespace Gggs.Modules.Platform.Infrastructure;

/// <summary>
/// The GGGSPlatform database (GGGSPlatform_Dev, GGGSPlatform_Stage, GGGSPlatform_Prod), the platform console's: the register of customers and their licences, as
/// this installation sees it.
/// <para>
/// The platform console (repository GGGS-ERP-PLATFORM) owns this database and its schema. An
/// installation reads only its own customer's row, plan and subscription (by the customer code in its
/// settings), carries out the console's requests for that customer, and reports its usage and job
/// health back into the <c>hr</c> schema. Nothing here has migrations in this repository: the shape is
/// the contract in docs/gggs-database-contract.md, kept identical in both repos.
/// </para>
/// <para>
/// The register still keeps every customer, so its tables keep their customer column, named
/// <c>TenantId</c> there. It is mapped to <c>CustomerId</c> here.
/// </para>
/// </summary>
public sealed class PlatformCatalogDbContext(DbContextOptions<PlatformCatalogDbContext> options) : DbContext(options)
{
    public const string ConnectionStringName = "PlatformDb";

    private const string Schema = "platform";

    private const string HrSchema = "hr";

    private const string CustomerColumn = "TenantId";

    public DbSet<CustomerRow> Customers => Set<CustomerRow>();

    public DbSet<Plan> Plans => Set<Plan>();

    public DbSet<Subscription> Subscriptions => Set<Subscription>();

    public DbSet<ProvisioningRequestRow> ProvisioningRequests => Set<ProvisioningRequestRow>();

    public DbSet<UsageRow> Usages => Set<UsageRow>();

    public DbSet<AdministratorRow> Administrators => Set<AdministratorRow>();

    public DbSet<JobHealthRow> JobHealth => Set<JobHealthRow>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        ArgumentNullException.ThrowIfNull(modelBuilder);

        modelBuilder.Entity<CustomerRow>(entity =>
        {
            entity.ToTable("Tenant", Schema);
            entity.Property(customer => customer.Code).HasMaxLength(32);
            entity.Property(customer => customer.Name).HasMaxLength(200);
            entity.Property(customer => customer.Status).HasConversion<byte>();
            entity.Property(customer => customer.CountryCode).HasMaxLength(2).IsFixedLength();
            entity.Property(customer => customer.DefaultCurrency).HasMaxLength(3).IsFixedLength();
        });

        modelBuilder.Entity<Plan>(entity =>
        {
            entity.ToTable("Plan", Schema);
            entity.Property(plan => plan.Edition).HasConversion<byte>();
            entity.PrimitiveCollection(plan => plan.FeatureCodes).HasColumnName("FeatureCodes").UsePropertyAccessMode(PropertyAccessMode.Field);
            entity.Ignore(plan => plan.DomainEvents);
        });

        modelBuilder.Entity<Subscription>(entity =>
        {
            entity.ToTable("Subscription", Schema);
            entity.Property(subscription => subscription.CustomerId).HasColumnName(CustomerColumn);
            entity.Property(subscription => subscription.Status).HasConversion<byte>();
            entity.HasOne<Plan>().WithMany().HasForeignKey(subscription => subscription.PlanId);
            entity.OwnsMany(subscription => subscription.FeatureOverrides, overrides => overrides.ToJson("FeatureOverrides"));
            entity.Navigation(subscription => subscription.FeatureOverrides).UsePropertyAccessMode(PropertyAccessMode.Field);
            entity.Ignore(subscription => subscription.DomainEvents);
        });

        modelBuilder.Entity<ProvisioningRequestRow>(entity =>
        {
            entity.ToTable("ProvisioningRequest", Schema);
            entity.Property(request => request.CustomerId).HasColumnName(CustomerColumn);
            entity.Property(request => request.Kind).HasConversion<byte>();
            entity.Property(request => request.Status).HasConversion<byte>();
        });

        modelBuilder.Entity<UsageRow>(entity =>
        {
            entity.ToTable("TenantUsage", HrSchema);
            entity.Property(usage => usage.CustomerId).HasColumnName(CustomerColumn);
        });

        modelBuilder.Entity<AdministratorRow>(entity =>
        {
            entity.ToTable("TenantAdministrator", HrSchema);
            entity.HasKey(admin => admin.UserId);
            entity.Property(admin => admin.CustomerId).HasColumnName(CustomerColumn);
        });

        modelBuilder.Entity<JobHealthRow>(entity =>
        {
            // One row per installation (contract v2): keyed by the customer.
            entity.ToTable("JobHealth", HrSchema);
            entity.HasKey(health => health.CustomerId);
            entity.Property(health => health.CustomerId).HasColumnName(CustomerColumn).ValueGeneratedNever();
            entity.Property(health => health.Version).HasMaxLength(64);
        });

        foreach (IMutableEntityType entityType in modelBuilder.Model.GetEntityTypes())
        {
            foreach (IMutableProperty property in entityType.GetProperties()
                .Where(property => property.ClrType == typeof(DateTime) || property.ClrType == typeof(DateTime?)))
            {
                property.SetColumnType("datetime2(3)");
            }

            if (!entityType.IsOwned() && entityType.FindProperty("RowVersion") is { } rowVersion)
            {
                rowVersion.IsConcurrencyToken = true;
                rowVersion.ValueGenerated = ValueGenerated.OnAddOrUpdate;
            }
        }
    }
}

/// <summary>A customer in the register: the organisation's profile and its standing.</summary>
public sealed class CustomerRow
{
    public Guid Id { get; set; }

    public string Code { get; set; } = string.Empty;

    public string Name { get; set; } = string.Empty;

    public CustomerStatus Status { get; set; }

    public string CountryCode { get; set; } = string.Empty;

    public string DefaultTimeZone { get; set; } = string.Empty;

    public string DefaultCurrency { get; set; } = string.Empty;

    public string DefaultLocale { get; set; } = string.Empty;
}

public enum ProvisioningRequestKind
{
    AddAdministrator = 1,
    ResendAdministratorInvitation = 2,
    RetryJob = 3,

    /// <summary>
    /// No longer carried out: an installation is set up by <c>Gggs.Worker --init</c>. Kept so older
    /// requests still read.
    /// </summary>
    SeedOrganisation = 4,
}

public enum ProvisioningRequestStatus
{
    Pending = 1,
    Done = 2,
    Failed = 3,
}

/// <summary>Something platform staff asked a customer's installation to do. Its worker carries it out.</summary>
public sealed class ProvisioningRequestRow
{
    public Guid Id { get; set; }

    public Guid? CustomerId { get; set; }

    public ProvisioningRequestKind Kind { get; set; }

    public string? Email { get; set; }

    public string? DisplayName { get; set; }

    public string? JobId { get; set; }

    public ProvisioningRequestStatus Status { get; set; }

    public string? Result { get; set; }

    public DateTime RequestedDate { get; set; }

    public string RequestedBy { get; set; } = string.Empty;

    public DateTime? CompletedDate { get; set; }

    public void Complete(bool succeeded, string result, DateTime now)
    {
        Status = succeeded ? ProvisioningRequestStatus.Done : ProvisioningRequestStatus.Failed;
        Result = result.Length > 500 ? result[..500] : result;
        CompletedDate = now;
    }
}

public sealed class UsageRow
{
    public Guid Id { get; set; }

    public Guid CustomerId { get; set; }

    public DateTime MeasuredDate { get; set; }

    public int Employees { get; set; }

    public int Users { get; set; }

    public int SignedInToday { get; set; }

    public DateTime? LastSignIn { get; set; }

    public int EmailsSentToday { get; set; }

    public int EmailsFailedToday { get; set; }

    public int EmailsLoggedToday { get; set; }

    public string? EmailChannel { get; set; }

    public string? SignIn { get; set; }
}

public sealed class AdministratorRow
{
    public Guid CustomerId { get; set; }

    public Guid UserId { get; set; }

    public string Email { get; set; } = string.Empty;

    public string DisplayName { get; set; } = string.Empty;

    public string Status { get; set; } = string.Empty;

    public DateTime? LastLoginDate { get; set; }

    public DateTime? InvitationExpiresDate { get; set; }

    public DateTime MeasuredDate { get; set; }
}

public sealed class JobHealthRow
{
    public Guid CustomerId { get; set; }

    public DateTime MeasuredDate { get; set; }

    public string? Version { get; set; }

    public string ServersJson { get; set; } = "[]";

    public string RecurringJson { get; set; } = "[]";

    public string FailedJson { get; set; } = "[]";
}
