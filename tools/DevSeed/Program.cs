using Gggs.BuildingBlocks.Application;
using Gggs.BuildingBlocks.Application.Hosting;
using Gggs.BuildingBlocks.Caching;
using Gggs.BuildingBlocks.Files;
using Gggs.BuildingBlocks.Messaging;
using Gggs.BuildingBlocks.Installation;
using Gggs.BuildingBlocks.Security;
using Gggs.BuildingBlocks.Web.Modules;
using Gggs.Composition;
using Gggs.Data;
using Gggs.Modules.Identity.Application.Authentication;
using Gggs.Modules.Identity.Domain.Users;
using Gggs.Modules.Platform.Application.Setup;
using Gggs.Modules.Platform.Domain.Subscriptions;
using Gggs.Modules.Platform.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

// Fills one installation's database (one customer, ADR-0014) with a working administrator and the
// development data, so a developer can sign in through the Angular app with nothing running but the API.
//
//   dotnet run --project tools/DevSeed -- [adminEmail] [adminPassword] [--customer <code>]
//   dotnet run --project tools/DevSeed -- --demo [--reset]
//
// The customer code is this installation's in the platform register (Gggs:Installation:CustomerCode):
// gggs by default, demo001 with --demo. A customer missing from the register is added to it, on the
// Enterprise plan, so the seed runs on a fresh GGGSPlatform database too.
//
// --demo builds the customer demonstration organisation (Demo Technologies Pvt. Ltd.) with a larger
// workforce, attendance, persona accounts and the DEMO ENVIRONMENT banner, in its own database
// (GGGS_APP_DB). Its passwords come from the operator's git-ignored .local/demo/credentials.json
// (created on first run). --reset first empties that database (only a demo one) and then builds it
// again. See demo-assets/README.md.
//
// Setup is the real one - every module's IInstallationSeeder, as Gggs.Worker --init runs them - rather
// than rows written by hand. The one shortcut: the administrator is given a password directly instead
// of being sent an invitation, because no mail is configured locally.

bool demo = args.Contains("--demo", StringComparer.OrdinalIgnoreCase);
bool reset = args.Contains("--reset", StringComparer.OrdinalIgnoreCase);
int customerAt = Array.FindIndex(args, arg => arg.Equals("--customer", StringComparison.OrdinalIgnoreCase));
string? customerArgument = customerAt >= 0 && customerAt + 1 < args.Length ? args[customerAt + 1] : null;
string[] positional = [.. args.Where((arg, index) => !arg.StartsWith("--", StringComparison.Ordinal) && (customerAt < 0 || index != customerAt + 1))];

if (reset && !demo)
{
    Console.Error.WriteLine("--reset is only for the demo organisation: use --demo --reset.");
    return 1;
}

Gggs.DevSeed.DemoCredentials? demoCredentials = null;
if (demo)
{
    Gggs.DevSeed.DemoProfile.Current = Gggs.DevSeed.DemoProfile.CustomerDemo;
    demoCredentials = Gggs.DevSeed.DemoCredentials.LoadOrCreate(Gggs.DevSeed.DemoCredentials.DefaultPath, customerArgument ?? "demo001");
}

string customerCode = (customerArgument ?? demoCredentials?.TenantCode ?? "gggs").Trim().ToLowerInvariant();
string adminEmail = positional.Length > 0 ? positional[0] : demoCredentials?.Operator.Email ?? $"admin@{customerCode}.example";
string adminPassword = positional.Length > 1 ? positional[1] : demoCredentials?.Operator.Password ?? "Passw0rd!2026";

if (demo && !customerCode.StartsWith("demo", StringComparison.Ordinal))
{
    Console.Error.WriteLine($"--demo builds a demonstration organisation; its code must start with 'demo' (got '{customerCode}').");
    return 1;
}

// Seeding migrates the database and may add the customer to the register, so it runs as the owner login
// on both (infra/sql/peopleos-logins.sql, GGGS-ERP-PLATFORM scripts/gggs-logins.sql).
string connectionString = Environment.GetEnvironmentVariable("GGGS_APP_DB")
    ?? "Server=localhost;Database=peopleos;User ID=gggs_admin;Password=user149;TrustServerCertificate=True;Encrypt=False";

string platformConnectionString = Environment.GetEnvironmentVariable("GGGS_PLATFORM_DB")
    ?? "Server=localhost;Database=GGGSPlatform_Dev;User ID=gggs_admin;Password=user149;TrustServerCertificate=True;Encrypt=False";

Console.WriteLine($"Customer: {customerCode}");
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

        // The platform console's register (repository GGGS-ERP-PLATFORM): the customer, its plan and subscription.
        [$"ConnectionStrings:{PlatformCatalogDbContext.ConnectionStringName}"] = platformConnectionString,
        ["Gggs:Installation:CustomerCode"] = customerCode,

        // The same folder the API serves files from in development (run DevSeed from the repository root).
        ["Gggs:Storage:FileSystem:RootPath"] = Environment.GetEnvironmentVariable("GGGS_FILES_ROOT") ?? Path.GetFullPath(Path.Combine(".local", "files")),
    })
    .Build();

var services = new ServiceCollection();
services.AddSingleton(configuration);
services.AddLogging(logging => logging.AddSimpleConsole(options => options.SingleLine = true).SetMinimumLevel(LogLevel.Warning));
services.AddSingleton(TimeProvider.System);
services.AddSingleton(new GggsPlatformOptions { ServiceName = "dev-seed" });
services.AddGggsInstallation(configuration);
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
// runs, project financials) see every record - as an administrator holding every grant would.
services.AddScoped<IPermissionProvider, SeedPermissions>();

await using ServiceProvider provider = services.BuildServiceProvider(validateScopes: true);

await RunAsync(provider, "migrate", async scope =>
{
    await scope.GetRequiredService<AppDbContext>().Database.MigrateAsync();
    Console.WriteLine("Database migrated.");
});

// The customer belongs to the platform console. On a register nobody has added it to yet, add it -
// on the Enterprise plan, so every module is licensed - so this seed can run on its own.
await RunAsync(provider, "register", async scope =>
{
    PlatformCatalogDbContext catalog = scope.GetRequiredService<PlatformCatalogDbContext>();
    if (await catalog.Customers.AnyAsync(customer => customer.Code == customerCode))
    {
        return;
    }

    Plan plan = await catalog.Plans.OrderByDescending(candidate => candidate.Edition).FirstOrDefaultAsync()
        ?? Plan.Create("ENTERPRISE", "Nuts and Bolts Enterprise", PlanEdition.Enterprise, null, isPubliclyAvailable: true, Features.All);
    if (catalog.Entry(plan).State == EntityState.Detached)
    {
        catalog.Plans.Add(plan);
        await catalog.SaveChangesAsync();
    }

    Guid customerId = Guid.CreateVersion7();
    DateTime now = DateTime.UtcNow;
    await catalog.Database.ExecuteSqlInterpolatedAsync($"""
        INSERT INTO platform.Tenant (Id, Code, Name, Status, IsolationTier, DataRegion, CountryCode, DefaultTimeZone, DefaultCurrency, DefaultLocale, ActivatedDate, CreatedBy, CreatedDate)
        VALUES ({customerId}, {customerCode}, {Gggs.DevSeed.DemoProfile.Current.TenantName}, {(byte)CustomerStatus.Active}, 1, 'centralindia', 'IN', 'Asia/Kolkata', 'INR', 'en-IN', {now}, {Guid.Empty}, {now})
        """);
    catalog.Subscriptions.Add(Subscription.Start(customerId, plan.Id, DateOnly.FromDateTime(now), null, null, null));
    await catalog.SaveChangesAsync();
    Console.WriteLine($"Customer '{customerCode}' added to the register on {plan.Code} ({customerId}).");
});

if (reset)
{
    await RunAsync(provider, "reset", scope => Gggs.DevSeed.DemoReset.RunAsync(scope, customerCode));
}

// What Gggs.Worker --init does: every module's defaults, the role templates and the first administrator.
await RunAsync(provider, "setup", async scope =>
{
    InstallationSetupResult setup = await scope.GetRequiredService<InstallationSetup>().RunAsync(adminEmail);
    string? failed = setup.Steps.Where(step => step.Error is not null).Select(step => $"{step.Seeder}: {step.Error}").FirstOrDefault();
    if (failed is not null)
    {
        throw new InvalidOperationException(failed);
    }

    Console.WriteLine($"Setup: {setup.Steps.Count} step(s) done.");
});

await RunAsync(provider, "admin password", async scope =>
{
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

await RunAsync(provider, "master data", scope => Gggs.DevSeed.DemoData.SeedMasterDataAsync(scope));
await RunAsync(provider, "platform catalogs", scope => Gggs.DevSeed.DemoData.SeedPlatformCatalogsAsync(scope));
await RunAsync(provider, "administrator role", scope => Gggs.DevSeed.DemoData.TopUpAdministratorRoleAsync(scope));

// Hiring checks lookups and structure exactly as the API would.
await RunAsync(provider, "demo company", scope => Gggs.DevSeed.DemoData.SeedDemoCompanyAsync(scope));

if (demo)
{
    await RunAsync(provider, "demo workforce", scope => Gggs.DevSeed.DemoWorkforce.SeedAsync(scope));
}

await RunAsync(provider, "leave", scope => Gggs.DevSeed.DemoData.SeedLeaveAsync(scope));
await RunAsync(provider, "delivery", scope => Gggs.DevSeed.DeliveryDemo.SeedAsync(scope));
await RunAsync(provider, "resourcing", scope => Gggs.DevSeed.ResourceDemo.SeedAsync(scope));

// In the demo the operator account stays unlinked: Priya Menon's sign-in is the Demo Administrator persona.
if (!demo)
{
    await RunAsync(provider, "administrator employee", scope => Gggs.DevSeed.DemoData.LinkAdministratorToEmployeeAsync(scope, adminEmail));
}

await RunAsync(provider, "money", scope => Gggs.DevSeed.MoneyDemo.SeedAsync(scope, adminEmail));
await RunAsync(provider, "hiring", scope => Gggs.DevSeed.HiringDemo.SeedAsync(scope));
await RunAsync(provider, "talent", scope => Gggs.DevSeed.TalentDemo.SeedAsync(scope));
await RunAsync(provider, "experience", scope => Gggs.DevSeed.ExperienceDemo.SeedAsync(scope));
await RunAsync(provider, "insight", scope => Gggs.DevSeed.InsightDemo.SeedAsync(scope, adminEmail));
await RunAsync(provider, "security", scope => Gggs.DevSeed.SecurityDemo.SeedAsync(scope));
await RunAsync(provider, "exits", scope => Gggs.DevSeed.ExitsDemo.SeedAsync(scope));
await RunAsync(provider, "loans", scope => Gggs.DevSeed.LoansDemo.SeedAsync(scope));

// Billing from the plan: customers, projects, the hours entered and billing in every state.
await RunAsync(provider, "billing", scope => Gggs.DevSeed.BillingDemo.SeedAsync(scope));
await RunAsync(provider, "plan activities", scope => Gggs.DevSeed.BillingDemo.SeedPlanAsync(scope));

// CRM: prospects, leads, a pipeline across every stage, presales, a proposal, campaigns and tickets.
await RunAsync(provider, "crm", scope => Gggs.DevSeed.CrmDemo.SeedAsync(scope));

if (demo)
{
    await RunAsync(provider, "demo workflows", scope => Gggs.DevSeed.DemoWorkforce.SeedApprovalWorkflowsAsync(scope));
    await RunAsync(provider, "demo sales", scope => Gggs.DevSeed.SalesDemo.SeedAsync(scope));
    await RunAsync(provider, "demo attendance", scope => Gggs.DevSeed.DemoWorkforce.SeedAttendanceAsync(scope));
    await RunAsync(provider, "demo personas", scope => Gggs.DevSeed.DemoWorkforce.SeedPersonasAsync(scope, demoCredentials!));
    await RunAsync(provider, "demo presentation", scope => Gggs.DevSeed.DemoWorkforce.SeedPresentationAsync(scope));

    Console.WriteLine();
    Console.WriteLine($"Done. Demo organisation '{customerCode}' is ready. Sign-in details are in {Gggs.DevSeed.DemoCredentials.DefaultPath}.");
    return 0;
}

Console.WriteLine();
Console.WriteLine("Done. Sign in with:");
Console.WriteLine($"  Work email: {adminEmail}");
Console.WriteLine($"  Password:   {adminPassword}");
return 0;

// Each step in its own scope, as each request or message would be: a fresh DbContext, so one step's
// tracked changes can never leak into the next.
static async Task RunAsync(IServiceProvider provider, string step, Func<IServiceProvider, Task> work)
{
    await using AsyncServiceScope scope = provider.CreateAsyncScope();

    try
    {
        await work(scope.ServiceProvider);
    }
    catch (Exception exception)
    {
        Console.Error.WriteLine($"Step '{step}' failed: {exception.Message}");
        throw;
    }
}

/// <summary>Every organisation permission at organisation-wide scope: the seed is not a user and is not limited like one.</summary>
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
