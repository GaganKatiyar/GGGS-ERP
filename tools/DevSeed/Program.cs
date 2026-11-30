using Gggs.BuildingBlocks.Application;
using Gggs.BuildingBlocks.Application.Hosting;
using Gggs.BuildingBlocks.Caching;
using Gggs.BuildingBlocks.Files;
using Gggs.BuildingBlocks.Messaging;
using Gggs.BuildingBlocks.MultiTenancy;
using Gggs.BuildingBlocks.Security;
using Gggs.BuildingBlocks.Web.Modules;
using Gggs.Composition;
using Gggs.Data;
using Gggs.Modules.Identity.Application.Authentication;
using Gggs.Modules.Identity.Application.Provisioning;
using Gggs.Modules.Identity.Domain.Users;
using Gggs.Modules.Platform.Application.Provisioning;
using Gggs.Modules.Platform.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

// Creates the PeopleOS database (if needed) and one demo tenant with a working administrator, so a
// developer can sign in through the Angular app with nothing running but the API.
//
//   dotnet run --project tools/DevSeed -- [tenantCode] [adminEmail] [adminPassword]
//   dotnet run --project tools/DevSeed -- --demo [--reset]
//
// --demo builds the customer demonstration organisation (code demo001, Demo Technologies Pvt. Ltd.) with
// a larger workforce, attendance, persona accounts and the DEMO ENVIRONMENT banner. Its passwords come
// from the operator's git-ignored .local/demo/credentials.json (created on first run). --reset first
// empties that organisation (only a demo one) and then builds it again. See demo-assets/README.md.
//
// It composes the same modules as the hosts and provisions through the real services - plan
// catalog, tenant provisioning, role seeding - rather than writing rows by hand, so what it creates
// is exactly what a real tenant gets. The one shortcut: the administrator is given a password
// directly instead of being sent an invitation, because no mail is configured locally.

bool demo = args.Contains("--demo", StringComparer.OrdinalIgnoreCase);
bool reset = args.Contains("--reset", StringComparer.OrdinalIgnoreCase);
string[] positional = [.. args.Where(arg => !arg.StartsWith("--", StringComparison.Ordinal))];

if (reset && !demo)
{
    Console.Error.WriteLine("--reset is only for the demo organisation: use --demo --reset.");
    return 1;
}

Gggs.DevSeed.DemoCredentials? demoCredentials = null;
if (demo)
{
    Gggs.DevSeed.DemoProfile.Current = Gggs.DevSeed.DemoProfile.CustomerDemo;
    demoCredentials = Gggs.DevSeed.DemoCredentials.LoadOrCreate(Gggs.DevSeed.DemoCredentials.DefaultPath, positional.Length > 0 ? positional[0] : "demo001");
}

string tenantCode = positional.Length > 0 ? positional[0] : demoCredentials?.TenantCode ?? "gggs";
string adminEmail = positional.Length > 1 ? positional[1] : demoCredentials?.Operator.Email ?? $"admin@{tenantCode}.example";
string adminPassword = positional.Length > 2 ? positional[2] : demoCredentials?.Operator.Password ?? "Passw0rd!2026";

if (demo && !tenantCode.StartsWith("demo", StringComparison.OrdinalIgnoreCase))
{
    Console.Error.WriteLine($"--demo builds a demonstration organisation; its code must start with 'demo' (got '{tenantCode}').");
    return 1;
}

// Seeding creates organisations in the platform database and reads across organisations here, so it
// runs as the owner login on both (infra/sql/peopleos-logins.sql, GGGS-ERP-PLATFORM scripts/nabplatform-logins.sql).
string connectionString = Environment.GetEnvironmentVariable("GGGS_APP_DB")
    ?? "Server=localhost;Database=peopleos;User ID=gggs_admin;Password=user149;TrustServerCertificate=True;Encrypt=False";

string platformConnectionString = Environment.GetEnvironmentVariable("GGGS_PLATFORM_DB")
    ?? "Server=localhost;Database=NaBPlatform;User ID=gggs_admin;Password=user149;TrustServerCertificate=True;Encrypt=False";

Console.WriteLine($"Database: {WithoutPassword(connectionString)}");
Console.WriteLine($"Platform database: {WithoutPassword(platformConnectionString)}");

static string WithoutPassword(string value)
{
    var builder = new Microsoft.Data.SqlClient.SqlConnectionStringBuilder(value);
    builder.Remove("Password");
    return builder.ConnectionString;
}

IConfiguration configuration = new ConfigurationBuilder()
    .AddInMemoryCollection(new Dictionary<string, string?>
    {
        [$"ConnectionStrings:{DataExtensions.ConnectionStringName}"] = connectionString,

        // The platform console's database (repository GGGS-ERP-PLATFORM): organisations, plans, subscriptions.
        [$"ConnectionStrings:{Gggs.Modules.Platform.Infrastructure.PlatformCatalogDbContext.ConnectionStringName}"] = platformConnectionString,

        // The same folder the API serves files from in development (run DevSeed from the repository root).
        ["Gggs:Storage:FileSystem:RootPath"] = Environment.GetEnvironmentVariable("GGGS_FILES_ROOT") ?? Path.GetFullPath(Path.Combine(".local", "files")),
    })
    .Build();

var services = new ServiceCollection();
services.AddSingleton(configuration);
services.AddLogging(logging => logging.AddSimpleConsole(options => options.SingleLine = true).SetMinimumLevel(LogLevel.Warning));
services.AddSingleton(TimeProvider.System);
services.AddSingleton(new GggsPlatformOptions { ServiceName = "dev-seed" });
services.AddGggsMultiTenancy();
services.AddGggsCaching(configuration, "dev-seed");
services.AddGggsSensitiveData();

// Letters (relieving, show-cause, retrenchment) are stored as documents; the demo steps generate them.
services.AddGggsFileStorage(configuration, DeploymentProfile.OnPremise);
services.AddScoped<ICurrentUser, SeedActor>();
services.AddGggsAppDbContext(configuration, ModuleCatalog.ModelAssemblies);
services.AddGggsMessaging<AppDbContext>(configuration);

var moduleContext = new ModuleContext(configuration, new SeedEnvironment());
foreach (IModule module in ModuleCatalog.All)
{
    module.AddServices(services, moduleContext);
}

// The seed acts as a tool that can do everything, so module services that scope by permission (payroll
// runs, project financials) see every record - as a tenant administrator holding every grant would.
services.AddScoped<IPermissionProvider, SeedPermissions>();

await using ServiceProvider provider = services.BuildServiceProvider(validateScopes: true);

await RunAsync(provider, "migrate", async (scope, tenant) =>
{
    using IDisposable platform = tenant.BeginPlatformScope("dev-seed");
    await scope.GetRequiredService<AppDbContext>().Database.MigrateAsync();
    Console.WriteLine("Database migrated.");
});

// Plans belong to the platform console, which applies its catalogue at start. On a NaBPlatform nobody
// has started the console against yet, put the same catalogue in so this seed can run on its own.
await RunAsync(provider, "plans", async (scope, _) =>
{
    var catalog = scope.GetRequiredService<Gggs.Modules.Platform.Infrastructure.PlatformCatalogDbContext>();
    if (await catalog.Plans.AnyAsync())
    {
        return;
    }

    foreach (PlanDefinition definition in PlanCatalog.Definitions)
    {
        catalog.Plans.Add(Gggs.Modules.Platform.Domain.Subscriptions.Plan.Create(
            definition.Code, definition.Name, definition.Edition, definition.MaxEmployees, isPubliclyAvailable: true, definition.Features));
    }

    await catalog.SaveChangesAsync();
    Console.WriteLine("Plans added to NaBPlatform.");
});

Guid tenantId = Guid.Empty;

await RunAsync(provider, "tenant", async (scope, tenant) =>
{
    using IDisposable platform = tenant.BeginPlatformScope("dev-seed");

    TenantInfo? existing = await scope.GetRequiredService<ITenantRegistry>().GetByCodeAsync(tenantCode);
    if (existing is not null)
    {
        tenantId = existing.Id;
        Console.WriteLine($"Tenant '{tenantCode}' already exists ({tenantId}), status {existing.Status}.");
        return;
    }

    ProvisionTenantResult result = await scope.GetRequiredService<TenantProvisioningService>().ProvisionAsync(new ProvisionTenantRequest
    {
        Code = tenantCode,
        Name = Gggs.DevSeed.DemoProfile.Current.TenantName,
        CountryCode = "IN",
        DataRegion = "centralindia",
        DefaultTimeZone = "Asia/Kolkata",
        DefaultCurrency = "INR",
        DefaultLocale = "en-IN",
        PlanCode = PlanCatalog.Enterprise,
        AdministratorEmail = adminEmail,
    });

    tenantId = result.TenantId;
    Console.WriteLine($"Tenant '{tenantCode}' provisioned on {PlanCatalog.Enterprise} ({tenantId}).");
});

if (reset)
{
    await RunAsync(provider, "reset", async (scope, tenant) =>
    {
        tenant.SetTenant(tenantId);
        await Gggs.DevSeed.DemoReset.RunAsync(scope, tenantId, tenantCode);
    });
}

// What the worker does on TenantProvisioned: seed the role templates and the first administrator.
// Run inline here so the seed does not depend on the worker being up; the event it staged is still
// delivered later, and seeding is idempotent, so that delivery is a no-op.
await RunAsync(provider, "roles", async (scope, tenant) =>
{
    tenant.SetTenant(tenantId);
    TenantSeedingResult seeded = await scope.GetRequiredService<TenantSeedingService>().SeedAsync(adminEmail);
    Console.WriteLine($"Roles: {seeded.RolesCreated} created, {seeded.RolesAlreadyPresent} already present.");
});

await RunAsync(provider, "admin password", async (scope, tenant) =>
{
    tenant.SetTenant(tenantId);

    IUserRepository users = scope.GetRequiredService<IUserRepository>();
    User admin = await users.FindByEmailAsync(User.NormalizeEmailForLookup(adminEmail))
        ?? throw new InvalidOperationException($"The administrator '{adminEmail}' was not created.");

    if (admin.Status != UserStatus.Invited)
    {
        Console.WriteLine($"Administrator '{adminEmail}' is already {admin.Status}; password left unchanged.");
        return;
    }

    string hash = scope.GetRequiredService<IPasswordHasher>().Hash(adminPassword);
    admin.CompleteInvitation(hash, DateTime.UtcNow);
    await scope.GetRequiredService<IUnitOfWork>().SaveChangesAsync();
    Console.WriteLine($"Administrator '{adminEmail}' activated.");
});

await RunAsync(provider, "master data", async (scope, tenant) =>
{
    tenant.SetTenant(tenantId);
    await Gggs.DevSeed.DemoData.SeedMasterDataAsync(scope);
});

await RunAsync(provider, "platform catalogs", async (scope, tenant) =>
{
    tenant.SetTenant(tenantId);
    await Gggs.DevSeed.DemoData.SeedPlatformCatalogsAsync(scope);
});

await RunAsync(provider, "administrator role", async (scope, tenant) =>
{
    tenant.SetTenant(tenantId);
    await Gggs.DevSeed.DemoData.TopUpAdministratorRoleAsync(scope);
});

await RunAsync(provider, "activate", async (scope, tenant) =>
{
    using IDisposable platform = tenant.BeginPlatformScope("dev-seed");

    TenantInfo? current = await scope.GetRequiredService<ITenantRegistry>().GetAsync(tenantId);
    if (current?.IsOperational == true)
    {
        return;
    }

    await scope.GetRequiredService<TenantProvisioningService>().ActivateAsync(tenantId);
    Console.WriteLine($"Tenant '{tenantCode}' activated.");
});

// After activation: hiring checks lookups and structure exactly as the API would.
await RunAsync(provider, "demo company", async (scope, tenant) =>
{
    tenant.SetTenant(tenantId);
    await Gggs.DevSeed.DemoData.SeedDemoCompanyAsync(scope);
});

if (demo)
{
    await RunAsync(provider, "demo workforce", async (scope, tenant) =>
    {
        tenant.SetTenant(tenantId);
        await Gggs.DevSeed.DemoWorkforce.SeedAsync(scope);
    });
}

await RunAsync(provider, "leave", async (scope, tenant) =>
{
    tenant.SetTenant(tenantId);
    await Gggs.DevSeed.DemoData.SeedLeaveAsync(scope);
});

await RunAsync(provider, "delivery", async (scope, tenant) =>
{
    tenant.SetTenant(tenantId);
    await Gggs.DevSeed.DeliveryDemo.SeedAsync(scope);
});

await RunAsync(provider, "resourcing", async (scope, tenant) =>
{
    tenant.SetTenant(tenantId);
    await Gggs.DevSeed.ResourceDemo.SeedAsync(scope);
});

// In the demo the operator account stays unlinked: Priya Menon's sign-in is the Demo Administrator persona.
if (!demo)
{
    await RunAsync(provider, "administrator employee", async (scope, tenant) =>
    {
        tenant.SetTenant(tenantId);
        await Gggs.DevSeed.DemoData.LinkAdministratorToEmployeeAsync(scope, adminEmail);
    });
}

await RunAsync(provider, "money", async (scope, tenant) =>
{
    tenant.SetTenant(tenantId);
    await Gggs.DevSeed.MoneyDemo.SeedAsync(scope, adminEmail);
});

await RunAsync(provider, "hiring", async (scope, tenant) =>
{
    tenant.SetTenant(tenantId);
    await Gggs.DevSeed.HiringDemo.SeedAsync(scope);
});

await RunAsync(provider, "talent", async (scope, tenant) =>
{
    tenant.SetTenant(tenantId);
    await Gggs.DevSeed.TalentDemo.SeedAsync(scope);
});

await RunAsync(provider, "experience", async (scope, tenant) =>
{
    tenant.SetTenant(tenantId);
    await Gggs.DevSeed.ExperienceDemo.SeedAsync(scope);
});

await RunAsync(provider, "insight", async (scope, tenant) =>
{
    tenant.SetTenant(tenantId);
    await Gggs.DevSeed.InsightDemo.SeedAsync(scope, adminEmail);
});

await RunAsync(provider, "security", async (scope, tenant) =>
{
    tenant.SetTenant(tenantId);
    await Gggs.DevSeed.SecurityDemo.SeedAsync(scope);
});

await RunAsync(provider, "exits", async (scope, tenant) =>
{
    tenant.SetTenant(tenantId);
    await Gggs.DevSeed.ExitsDemo.SeedAsync(scope);
});

await RunAsync(provider, "loans", async (scope, tenant) =>
{
    tenant.SetTenant(tenantId);
    await Gggs.DevSeed.LoansDemo.SeedAsync(scope);
});

// Billing from the plan: customers, projects, the hours entered and billing in every state.
await RunAsync(provider, "billing", async (scope, tenant) =>
{
    tenant.SetTenant(tenantId);
    await Gggs.DevSeed.BillingDemo.SeedAsync(scope);
});

await RunAsync(provider, "plan activities", async (scope, tenant) =>
{
    tenant.SetTenant(tenantId);
    await Gggs.DevSeed.BillingDemo.SeedPlanAsync(scope);
});

// CRM: prospects, leads, a pipeline across every stage, presales, a proposal, campaigns and tickets.
await RunAsync(provider, "crm", async (scope, tenant) =>
{
    tenant.SetTenant(tenantId);
    await Gggs.DevSeed.CrmDemo.SeedAsync(scope);
});

if (demo)
{
    await RunAsync(provider, "demo workflows", async (scope, tenant) =>
    {
        tenant.SetTenant(tenantId);
        await Gggs.DevSeed.DemoWorkforce.SeedApprovalWorkflowsAsync(scope);
    });

    await RunAsync(provider, "demo sales", async (scope, tenant) =>
    {
        tenant.SetTenant(tenantId);
        await Gggs.DevSeed.SalesDemo.SeedAsync(scope);
    });

    await RunAsync(provider, "demo attendance", async (scope, tenant) =>
    {
        tenant.SetTenant(tenantId);
        await Gggs.DevSeed.DemoWorkforce.SeedAttendanceAsync(scope);
    });

    await RunAsync(provider, "demo personas", async (scope, tenant) =>
    {
        tenant.SetTenant(tenantId);
        await Gggs.DevSeed.DemoWorkforce.SeedPersonasAsync(scope, demoCredentials!);
    });

    await RunAsync(provider, "demo presentation", async (scope, tenant) =>
    {
        tenant.SetTenant(tenantId);
        await Gggs.DevSeed.DemoWorkforce.SeedPresentationAsync(scope);
    });

    Console.WriteLine();
    Console.WriteLine($"Done. Demo organisation '{tenantCode}' is ready. Sign-in details are in {Gggs.DevSeed.DemoCredentials.DefaultPath}.");
    return 0;
}

Console.WriteLine();
Console.WriteLine("Done. Sign in with:");
Console.WriteLine($"  Organisation code: {tenantCode}");
Console.WriteLine($"  Work email:        {adminEmail}");
Console.WriteLine($"  Password:          {adminPassword}");
return 0;

// Each step in its own scope, as each request or message would be: a fresh DbContext and a fresh
// tenant context, so one step's tenant can never leak into the next.
static async Task RunAsync(IServiceProvider provider, string step, Func<IServiceProvider, ITenantContextSetter, Task> work)
{
    await using AsyncServiceScope scope = provider.CreateAsyncScope();

    try
    {
        await work(scope.ServiceProvider, scope.ServiceProvider.GetRequiredService<ITenantContextSetter>());
    }
    catch (Exception exception)
    {
        Console.Error.WriteLine($"Step '{step}' failed: {exception.Message}");
        throw;
    }
}

/// <summary>Every tenant permission at tenant scope: the seed is not a user and is not limited like one.</summary>
file sealed class SeedPermissions : IPermissionProvider
{
    private static readonly PermissionSet Everything = new(
        PermissionCatalog.All.Where(definition => !definition.IsPlatformOnly).Select(definition => new PermissionGrant { Code = definition.Code, Scope = DataScope.Tenant }),
        0);

    public Task<PermissionSet> GetCurrentAsync(CancellationToken cancellationToken = default) => Task.FromResult(Everything);

    public Task<PermissionSet> GetForUserAsync(Guid userId, CancellationToken cancellationToken = default) => Task.FromResult(Everything);

    public Task InvalidateAsync(Guid userId, CancellationToken cancellationToken = default) => Task.CompletedTask;
}

/// <summary>
/// No human is behind these writes. Authenticated so the audit interceptor records
/// <see cref="SystemUsers.Migration"/> rather than the generic system user: this really is seed data.
/// </summary>
file sealed class SeedActor : ICurrentUser
{
    public Guid UserId => SystemUsers.Migration;

    public Guid? EmployeeId => null;

    public Guid? SessionId => null;

    public bool IsAuthenticated => true;

    public Guid? ImpersonatorUserId => null;

    public bool IsPlatformStaff => false;

    public string? IpAddress => null;

    public string? UserAgent => null;

    public string? CorrelationId => null;
}

file sealed class SeedEnvironment : IHostEnvironment
{
    public string EnvironmentName { get; set; } = Environments.Development;

    public string ApplicationName { get; set; } = "Gggs.DevSeed";

    public string ContentRootPath { get; set; } = AppContext.BaseDirectory;

    public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
}
