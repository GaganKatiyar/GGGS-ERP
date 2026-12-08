using System.Net.Http.Json;
using System.Security.Claims;
using System.Text.Encodings.Web;
using Gggs.BuildingBlocks.Application;
using Gggs.BuildingBlocks.Application.Hosting;
using Gggs.BuildingBlocks.Caching;
using Gggs.BuildingBlocks.Domain.Abstractions;
using Gggs.BuildingBlocks.Files;
using Gggs.BuildingBlocks.Messaging;
using Gggs.BuildingBlocks.Installation;
using Gggs.BuildingBlocks.Secrets;
using Gggs.BuildingBlocks.Security;
using Gggs.BuildingBlocks.Web.Modules;
using Gggs.Composition;
using Gggs.Data;
using Gggs.Modules.Ai.Application;
using Gggs.Modules.Documents.Application;
using Gggs.Modules.Identity.Application.Authentication;
using Gggs.Modules.Identity.Domain.Roles;
using Gggs.Modules.Identity.Domain.Users;
using Gggs.Modules.Identity.Endpoints;
using Gggs.Modules.Identity.Infrastructure;
using Gggs.Modules.Identity.Sessions;
using Gggs.Modules.Insight.Contracts;
using Gggs.Modules.MasterData.Infrastructure;
using Gggs.Modules.Notification.Application;
using Gggs.Modules.Platform.Domain.Subscriptions;
using Gggs.Modules.Platform.Infrastructure;
using Gggs.Modules.Workflow.Contracts;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Gggs.Api.IntegrationTests;

/// <summary>
/// Hosts the whole Nuts and Bolts API in-process against a real SQL Server, built by the real migrations.
/// <para>
/// Nothing about authentication is faked by default: the browser clients sign in through
/// <c>/bff/login</c> with real password hashing, a real session cookie and real permission
/// resolution from role grants, in one installation whose customer is registered in this run's copy
/// of the platform register.
/// </para>
/// <para>
/// One opt-in shortcut remains for endpoint authorization tests: a request carrying the
/// <see cref="TestAuthHandler"/> headers is authenticated as a caller holding exactly the
/// permissions it names. Only the identity is faked; the permission policy, the handler and the
/// licence check are the production ones.
/// </para>
/// </summary>
public sealed class PeopleOsApiFactory : WebApplicationFactory<Program>, IAsyncLifetime
{
    private const string LocalSqlServer =
        "Server=localhost;Integrated Security=True;TrustServerCertificate=True;Encrypt=False;Connect Timeout=3";

    /// <summary>The installation's customer code, as its settings name it in the register.</summary>
    public const string CustomerCode = "testco";
    public const string SeededUserEmail = "priya@testco.example";
    public const string SeededPassword = "correct horse battery staple";
    public const string AdminEmail = "admin@testco.example";
    public const string AdminPassword = "administrator passphrase 1";

    /// <summary>The OAuth client non-browser callers use, as configured in the API's appsettings.</summary>
    public const string ApiClientId = "peopleos-api";

    /// <summary>The header every state-changing browser request sends, as the SPA does.</summary>
    public const string CsrfHeader = "X-CSRF";

    /// <summary>The installation's customer id in the register.</summary>
    public static Guid CustomerId { get; } = Guid.Parse("11111111-1111-1111-1111-111111111111");

    /// <summary>The administrator these tests act as.</summary>
    public static Guid AdminUserId { get; private set; }

    public string DatabaseName { get; } =
        $"peopleos_api_{DateTime.UtcNow:yyyyMMddHHmmss}_{Random.Shared.Next(1000, 9999)}";

    public string ConnectionString { get; private set; } = string.Empty;

    /// <summary>
    /// This run's copy of the platform console's database (the GGGSPlatform database), the register holding the
    /// customer, its plan and its subscription. Built from the contract script <c>gggs-database-schema.sql</c>.
    /// </summary>
    public string PlatformDatabaseName => $"{DatabaseName}_nab";

    public string PlatformConnectionString { get; private set; } = string.Empty;

    /// <summary>Uploaded documents for this run; removed with the database.</summary>
    public string FileRoot { get; } = Path.Combine(Path.GetTempPath(), $"peopleos-files-{Guid.NewGuid():N}");

    private ServiceProvider? _worker;

    public async ValueTask InitializeAsync()
    {
        string master = Environment.GetEnvironmentVariable("GGGS_TEST_SQL") ?? LocalSqlServer;

        var builder = new SqlConnectionStringBuilder(master) { InitialCatalog = "master" };
        await using (var connection = new SqlConnection(builder.ConnectionString))
        {
            await connection.OpenAsync();
            await using SqlCommand command = connection.CreateCommand();
            command.CommandText = $"CREATE DATABASE [{DatabaseName}]; CREATE DATABASE [{PlatformDatabaseName}];";
            command.CommandTimeout = 300;
            await command.ExecuteNonQueryAsync();
        }

        builder.InitialCatalog = PlatformDatabaseName;
        PlatformConnectionString = builder.ConnectionString;
        await CreatePlatformSchemaAsync();

        builder.InitialCatalog = DatabaseName;
        ConnectionString = builder.ConnectionString;

        // Migrated and seeded through a standalone context before the host starts, because the host
        // registers the OAuth client at startup and that needs the tables. In deployment migrations
        // are a pre-deployment step for the same reason.
        await MigrateAndRegisterAsync();

        await SeedUserAsync(SeededUserEmail, SeededPassword);
        await SeedAdministratorAsync();

        // The installation starts with every module's lookup lists, as setup gives them.
        using (IServiceScope scope = Services.CreateScope())
        {
            await scope.ServiceProvider.GetRequiredService<MasterDataSeeder>().SeedDefaultsAsync();
            await scope.ServiceProvider.GetRequiredService<NotificationTemplateSeeder>().SeedDefaultsAsync();
            await scope.ServiceProvider.GetRequiredService<DocumentCatalogSeeder>().SeedDefaultsAsync();
            await scope.ServiceProvider.GetRequiredService<Gggs.Modules.Leave.Application.LeaveCatalogSeeder>().SeedDefaultsAsync();
            await scope.ServiceProvider.GetRequiredService<Gggs.Modules.Project.Application.ProjectCatalogSeeder>().SeedDefaultsAsync();
            await scope.ServiceProvider.GetRequiredService<Gggs.Modules.Skills.Application.SkillCatalogSeeder>().SeedDefaultsAsync();
            await scope.ServiceProvider.GetRequiredService<Gggs.Modules.Compliance.Application.ComplianceSeeder>().SeedDefaultsAsync();
            await scope.ServiceProvider.GetRequiredService<Gggs.Modules.Payroll.Application.PayrollSeeder>().SeedDefaultsAsync();
            await scope.ServiceProvider.GetRequiredService<Gggs.Modules.Benefits.Application.BenefitSeeder>().SeedDefaultsAsync();
            await scope.ServiceProvider.GetRequiredService<Gggs.Modules.Onboarding.Application.OnboardingSeeder>().SeedDefaultsAsync();
            await scope.ServiceProvider.GetRequiredService<Gggs.Modules.Learning.Application.LearningSeeder>().SeedDefaultsAsync();
            await scope.ServiceProvider.GetRequiredService<Gggs.Modules.Assets.Application.AssetSeeder>().SeedDefaultsAsync();
            await scope.ServiceProvider.GetRequiredService<Gggs.Modules.Expense.Application.ExpenseSeeder>().SeedDefaultsAsync();
            await scope.ServiceProvider.GetRequiredService<Gggs.Modules.Helpdesk.Application.HelpdeskSeeder>().SeedDefaultsAsync();
            await scope.ServiceProvider.GetRequiredService<Gggs.Modules.Rewards.Application.RewardSeeder>().SeedDefaultsAsync();
        }
    }

    /// <summary>
    /// Creates the GGGSPlatform database's tables from the contract script (generated from the platform repository's
    /// migrations), one batch at a time.
    /// </summary>
    private async Task CreatePlatformSchemaAsync()
    {
        string script = await File.ReadAllTextAsync(Path.Combine(AppContext.BaseDirectory, "gggs-database-schema.sql"));
        await using var connection = new SqlConnection(PlatformConnectionString);
        await connection.OpenAsync();
        foreach (string batch in System.Text.RegularExpressions.Regex.Split(script, @"^\s*GO\s*$", System.Text.RegularExpressions.RegexOptions.Multiline))
        {
            if (string.IsNullOrWhiteSpace(batch))
            {
                continue;
            }

            await using SqlCommand command = connection.CreateCommand();
            command.CommandText = batch;
            command.CommandTimeout = 120;
            await command.ExecuteNonQueryAsync();
        }
    }

    public override async ValueTask DisposeAsync()
    {
        if (_worker is not null)
        {
            await _worker.DisposeAsync();
        }

        await base.DisposeAsync();

        try
        {
            if (Directory.Exists(FileRoot))
            {
                Directory.Delete(FileRoot, recursive: true);
            }
        }
        catch (IOException)
        {
            // A leftover temp folder is noise, not a failure.
        }

        try
        {
            SqlConnection.ClearAllPools();
            var builder = new SqlConnectionStringBuilder(ConnectionString) { InitialCatalog = "master" };
            await using var connection = new SqlConnection(builder.ConnectionString);
            await connection.OpenAsync();
            await using SqlCommand command = connection.CreateCommand();
            command.CommandText =
                $"ALTER DATABASE [{DatabaseName}] SET SINGLE_USER WITH ROLLBACK IMMEDIATE; DROP DATABASE [{DatabaseName}]; " +
                $"ALTER DATABASE [{PlatformDatabaseName}] SET SINGLE_USER WITH ROLLBACK IMMEDIATE; DROP DATABASE [{PlatformDatabaseName}];";
            command.CommandTimeout = 300;
            await command.ExecuteNonQueryAsync();
        }
        catch (SqlException)
        {
            // A leftover test database is noise, not a failure.
        }
    }

    /// <summary>
    /// Delivers every pending integration event to its consumers, as the worker would - repeated
    /// until nothing is left, so events raised by consumers are delivered too. Tests that never
    /// deliver leave a backlog for the next one, so the cap is a runaway guard, not a batch count.
    /// </summary>
    /// <summary>The model behind the assistants in this test run.</summary>
    public ScriptedLlmClient Llm { get; } = new();

    /// <summary>The organisation's identity provider, for single sign-on tests.</summary>
    public FakeOidcProvider Oidc { get; } = new();

    /// <summary>What the test connector sent, for automation tests.</summary>
    public RecordingIntegration Recorder { get; } = new();

    public async Task DeliverEventsAsync()
    {
        OutboxDispatcher<AppDbContext> dispatcher = Worker.GetRequiredService<OutboxDispatcher<AppDbContext>>();
        for (int pass = 0; pass < 500 && await dispatcher.DispatchPendingAsync(TestContext.Current.CancellationToken) > 0; pass++)
        {
        }
    }

    /// <summary>Runs work as the worker does: as the system identity, with background services available.</summary>
    public async Task RunAsWorkerAsync(Func<IServiceProvider, Task> work)
    {
        ArgumentNullException.ThrowIfNull(work);

        await using AsyncServiceScope scope = Worker.CreateAsyncScope();
        await work(scope.ServiceProvider);
    }

    /// <summary>
    /// The worker host's composition - every module's services and background consumers - against
    /// this run's database. Hosted services are registered but never started; tests drive delivery.
    /// </summary>
    private ServiceProvider Worker => _worker ??= BuildWorker();

    private ServiceProvider BuildWorker()
    {
        IConfiguration configuration = Services.GetRequiredService<IConfiguration>();
        IHostEnvironment environment = Services.GetRequiredService<IHostEnvironment>();

        var services = new ServiceCollection();
        services.AddLogging(logging => logging.SetMinimumLevel(LogLevel.Warning));
        services.AddSingleton(configuration);
        services.AddSingleton(environment);
        services.AddSingleton(Services.GetRequiredService<GggsPlatformOptions>());
        services.AddSingleton(TimeProvider.System);
        services.AddDistributedMemoryCache();
        services.AddGggsInstallation(configuration);
        services.AddGggsCaching(configuration, "worker-test");
        services.AddGggsSecretStore(configuration, DeploymentProfile.OnPremise);
        services.AddGggsSensitiveData();
        services.AddGggsFileStorage(configuration, DeploymentProfile.OnPremise);
        services.AddScoped<ICurrentUser>(_ => new SystemCurrentUser(SystemUsers.System));
        services.AddGggsAppDbContext(configuration, ModuleCatalog.ModelAssemblies);
        services.AddGggsMessaging<AppDbContext>(configuration);

        var moduleContext = new ModuleContext(configuration, environment);
        foreach (IModule module in ModuleCatalog.All)
        {
            module.AddServices(services, moduleContext);
            module.AddBackgroundServices(services, moduleContext);
        }

        services.AddWorkflowSubject(PlatformServicesApi.TestSubjectDefinition);
        services.AddSingleton(Recorder);
        services.AddScoped<IIntegrationAdapter, RecordingAdapter>();
        services.AddScoped<IIntegrationAdapter, RecordingEmailAdapter>();
        services.AddScoped<IIntegrationAdapter, RecordingSmsAdapter>();
        services.AddScoped<IIntegrationAdapter, RecordingAccountAdapter>();
        services.AddSingleton<OutboxDispatcher<AppDbContext>>();
        return services.BuildServiceProvider();
    }

    /// <summary>
    /// A browser: https (the session cookie is <c>__Host-</c> and Secure), cookies kept between
    /// requests, and the CSRF header on every request as the SPA sends it.
    /// </summary>
    public HttpClient CreateWebClient()
    {
        HttpClient client = CreateClient(new WebApplicationFactoryClientOptions
        {
            BaseAddress = new Uri("https://localhost/"),
            HandleCookies = true,
        });

        client.DefaultRequestHeaders.Add(CsrfHeader, "1");
        return client;
    }

    /// <summary>The same browser, for tests written against the old gateway's name for it.</summary>
    public HttpClient CreateBrowser() => CreateWebClient();

    /// <summary>A client that keeps no cookies and adds no headers: each request is exactly as written.</summary>
    public HttpClient CreateRawClient() => CreateClient(new WebApplicationFactoryClientOptions
    {
        BaseAddress = new Uri("https://localhost/"),
        HandleCookies = false,
    });

    /// <summary>A client with no credentials at all.</summary>
    public HttpClient CreateAnonymousClient() => CreateRawClient();

    /// <summary>A browser already signed in as the seeded administrator.</summary>
    public async Task<HttpClient> CreateAdminClientAsync()
        => await CreateSignedInClientAsync(AdminEmail, AdminPassword);

    /// <summary>A browser signed in through <c>/bff/login</c>.</summary>
    public async Task<HttpClient> CreateSignedInClientAsync(string email, string password)
    {
        HttpClient client = CreateWebClient();

        HttpResponseMessage response = await client.PostAsJsonAsync(
            "/bff/login",
            new { Email = email, Password = password });

        BffLoginResponse? body = await response.Content.ReadFromJsonAsync<BffLoginResponse>();

        if (!response.IsSuccessStatusCode || body?.Succeeded != true)
        {
            throw new InvalidOperationException($"{email} could not sign in: {response.StatusCode} {body?.ErrorCode}.");
        }

        return client;
    }

    /// <summary>A caller holding exactly <paramref name="permissions"/>.</summary>
    public HttpClient CreateClientFor(params string[] permissions)
    {
        HttpClient client = CreateRawClient();
        client.DefaultRequestHeaders.Add(TestAuthHandler.UserHeader, "1");
        client.DefaultRequestHeaders.Add(TestAuthHandler.PermissionsHeader, string.Join(',', permissions));
        return client;
    }

    /// <summary>The application's database context.</summary>
    public AppDbContext CreateContext()
    {
        IServiceScope scope = Services.CreateScope();
        return scope.ServiceProvider.GetRequiredService<AppDbContext>();
    }

    /// <summary>Creates an active user with a real hashed password.</summary>
    public async Task<string> SeedUserAsync(string email, string password)
    {
        using IServiceScope scope = Services.CreateScope();

        AppDbContext context = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        IPasswordHasher hasher = scope.ServiceProvider.GetRequiredService<IPasswordHasher>();

        if (await context.Set<User>().AnyAsync(user => user.NormalizedEmail == User.NormalizeEmailForLookup(email)))
        {
            return email;
        }

        User user = User.Invite(email, "Test User", UserType.TenantUser, employeeId: null, DateTime.UtcNow);
        user.CompleteInvitation(hasher.Hash(password), DateTime.UtcNow);

        context.Set<User>().Add(user);
        await context.SaveChangesAsync();

        return email;
    }

    /// <summary>
    /// A signed-in browser for a new user linked to <paramref name="employeeId"/>, holding exactly
    /// the given permissions at the given scopes - for testing data scope with the real provider.
    /// </summary>
    public async Task<HttpClient> CreateScopedUserClientAsync(string email, Guid? employeeId, params (string Permission, DataScope Scope)[] grants)
    {
        const string password = "a scoped test passphrase";

        using (IServiceScope scope = Services.CreateScope())
        {
            AppDbContext context = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            IPasswordHasher hasher = scope.ServiceProvider.GetRequiredService<IPasswordHasher>();

            Role role = Role.Create($"Scoped {Guid.NewGuid():N}", "Test role");
            foreach ((string permission, DataScope dataScope) in grants)
            {
                role.Grant(permission, dataScope);
            }

            User user = User.Invite(email, email, UserType.TenantUser, employeeId, DateTime.UtcNow);
            user.CompleteInvitation(hasher.Hash(password), DateTime.UtcNow);

            context.Set<Role>().Add(role);
            context.Set<User>().Add(user);
            context.Set<UserRole>().Add(UserRole.Grant(user.Id, role.Id, DateOnly.FromDateTime(DateTime.UtcNow)));
            await context.SaveChangesAsync();
        }

        return await CreateSignedInClientAsync(email, password);
    }

    /// <summary>Creates a user who was invited but has never set a password.</summary>
    public async Task<string> SeedInvitedUserAsync(string email)
    {
        using IServiceScope scope = Services.CreateScope();

        AppDbContext context = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        context.Set<User>().Add(User.Invite(email, "Invited User", UserType.TenantUser, null, DateTime.UtcNow));
        await context.SaveChangesAsync();

        return email;
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        builder.UseEnvironment("Development");

        builder.ConfigureAppConfiguration((_, configuration) => configuration.AddInMemoryCollection(TestConfiguration()));

        builder.ConfigureServices(services =>
        {
            // A workflow subject only the tests start, so approval tests never collide with a module's own.
            services.AddWorkflowSubject(PlatformServicesApi.TestSubjectDefinition);

            // The assistants talk to a scripted model: tests queue its replies and read what it was sent.
            services.AddSingleton<ILlmClient>(Llm);

            // Automations act through a connector that records instead of calling Slack or Teams.
            services.AddSingleton(Recorder);
            services.AddScoped<IIntegrationAdapter, RecordingAdapter>();
            services.AddScoped<IIntegrationAdapter, RecordingEmailAdapter>();
            services.AddScoped<IIntegrationAdapter, RecordingSmsAdapter>();
            services.AddScoped<IIntegrationAdapter, RecordingAccountAdapter>();

            // Single sign-on talks to a fake provider instead of the network.
            services.AddHttpClient(SsoService.HttpClientName)
                .ConfigurePrimaryHttpMessageHandler(() => Oidc)
                .SetHandlerLifetime(Timeout.InfiniteTimeSpan);

            AddTestIdentity(services);
        });

        builder.ConfigureLogging(logging => logging.SetMinimumLevel(LogLevel.Warning));
    }

    /// <summary>The settings the API and the worker run with in tests: this run's databases, files and secrets.</summary>
    internal Dictionary<string, string?> TestConfiguration() => new()
    {
        [$"ConnectionStrings:{DataExtensions.ConnectionStringName}"] = ConnectionString,
        [$"ConnectionStrings:{PlatformCatalogDbContext.ConnectionStringName}"] = PlatformConnectionString,
        ["ConnectionStrings:Redis"] = string.Empty,
        ["Gggs:Installation:CustomerCode"] = CustomerCode,
        ["Gggs:Installation:PublicUrl"] = "https://localhost",
        ["Gggs:Platform:DeploymentProfile"] = "OnPremise",
        ["Gggs:Secrets:File:FilePath"] = Path.Combine(Path.GetTempPath(), $"{DatabaseName}-secrets.json"),
        ["Gggs:Security:EnforceStepUp"] = "false",
        ["Gggs:Identity:Tokens:Issuer"] = "https://localhost/",
        ["Gggs:Storage:FileSystem:RootPath"] = FileRoot,
        ["Gggs:Notifications:EmailProvider"] = "Log",

        // Every test signs in from the same address; the assistant limit stays low enough to test.
        ["Gggs:RateLimiting:SignInPerMinute"] = "100000",
        ["Gggs:RateLimiting:AssistantPerMinute"] = "6",
    };

    /// <summary>
    /// The opt-in test identity: requests carrying the test headers use it; everything else keeps the
    /// production selection between bearer token and session cookie.
    /// </summary>
    internal static void AddTestIdentity(IServiceCollection services)
    {
        services.AddAuthentication()
            .AddScheme<AuthenticationSchemeOptions, TestAuthHandler>(TestAuthHandler.SchemeName, _ => { });

        services.PostConfigure<PolicySchemeOptions>(GggsAuthenticationSchemes.Any, options =>
        {
            Func<HttpContext, string?>? production = options.ForwardDefaultSelector;
            options.ForwardDefaultSelector = context =>
                TestAuthHandler.IsTestRequest(context.Request) ? TestAuthHandler.SchemeName : production?.Invoke(context);
        });

        services.AddScoped<IPermissionProvider>(serviceProvider =>
            new TestAwarePermissionProvider(
                serviceProvider.GetRequiredService<IHttpContextAccessor>(),
                ActivatorUtilities.CreateInstance<IdentityPermissionProvider>(serviceProvider),
                ActivatorUtilities.CreateInstance<ClaimsPermissionProvider>(serviceProvider)));
    }

    private async Task MigrateAndRegisterAsync()
    {
        DbContextOptions<AppDbContext> options = new DbContextOptionsBuilder<AppDbContext>()
            .UseSqlServer(ConnectionString, DataExtensions.ConfigureSqlServer)
            .Options;

        await using var context = new AppDbContext(options, new ModelAssemblies(ModuleCatalog.ModelAssemblies));
        await context.Database.MigrateAsync();

        // The customer lives in the register (the GGGSPlatform database), as every customer does; the installation's
        // own database holds only its data.
        await using var catalog = new PlatformCatalogDbContext(
            new DbContextOptionsBuilder<PlatformCatalogDbContext>().UseSqlServer(PlatformConnectionString).Options);

        Plan plan = Plan.Create("PRO", "Professional", PlanEdition.Professional, 1000, true, [Features.CoreHr, Features.Time, Features.Payroll]);
        catalog.Plans.Add(plan);
        await catalog.SaveChangesAsync();

        // The register's customer row has more columns than an installation reads, so it is written as the console would.
        await catalog.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO platform.Tenant (Id, Code, Name, Status, IsolationTier, DataRegion, CountryCode, DefaultTimeZone, DefaultCurrency, DefaultLocale, ActivatedDate, CreatedBy, CreatedDate)
            VALUES ({CustomerId}, {CustomerCode}, {CustomerCode}, {(byte)CustomerStatus.Active}, 1, 'centralindia', 'IN', 'Asia/Kolkata', 'INR', 'en-IN', {DateTime.UtcNow}, {Guid.Empty}, {DateTime.UtcNow})
            """);

        catalog.Subscriptions.Add(Subscription.Start(CustomerId, plan.Id, DateOnly.FromDateTime(DateTime.UtcNow), null, 100, "INV-TEST"));
        await catalog.SaveChangesAsync();
    }

    /// <summary>
    /// An administrator whose permissions come from a real role, resolved by the real provider -
    /// the same path a real administrator takes.
    /// </summary>
    private async Task SeedAdministratorAsync()
    {
        using IServiceScope scope = Services.CreateScope();

        AppDbContext context = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        IPasswordHasher hasher = scope.ServiceProvider.GetRequiredService<IPasswordHasher>();

        Role role = Role.Create("Tenant Administrator", "Full administrative control", isSystem: true, templateCode: "TENANT_ADMIN");
        role.Grant(Permissions.Admin.UserView, DataScope.Tenant);
        role.Grant(Permissions.Admin.UserInvite, DataScope.Tenant);
        role.Grant(Permissions.Admin.UserManage, DataScope.Tenant);
        role.Grant(Permissions.Admin.UserLock, DataScope.Tenant);
        role.Grant(Permissions.Admin.RoleView, DataScope.Tenant);
        role.Grant(Permissions.Admin.RoleManage, DataScope.Tenant);
        role.Grant(Permissions.Audit.LogView, DataScope.Tenant);

        // Core HR, including the sensitive fields: the suite tests that they are guarded, so the
        // administrator it acts as must be able to reach them.
        foreach (string permission in new[]
        {
            Permissions.MasterData.View, Permissions.MasterData.Manage,
            Permissions.Organization.View, Permissions.Organization.Manage, Permissions.Organization.CompanyManage, Permissions.Organization.DepartmentManage,
            Permissions.Employee.View, Permissions.Employee.Create, Permissions.Employee.Edit, Permissions.Employee.EmploymentManage,
            Permissions.Employee.HistoryView, Permissions.Employee.ExitManage,
            Permissions.Employee.IdentityDocumentView, Permissions.Employee.IdentityDocumentManage,
            Permissions.Employee.BankView, Permissions.Employee.BankManage,
            Permissions.Workflow.DefinitionView, Permissions.Workflow.DefinitionManage, Permissions.Workflow.TaskReassign,
            Permissions.Workflow.InstanceViewAll, Permissions.Workflow.DelegationManage,
            Permissions.Document.View, Permissions.Document.Upload, Permissions.Document.Delete,
            Permissions.Document.TypeManage, Permissions.Document.TemplateManage,
            Permissions.Policy.View, Permissions.Policy.Manage, Permissions.Policy.AcknowledgementView,
            Permissions.Notification.TemplateView, Permissions.Notification.TemplateManage,
            Permissions.Leave.TypeManage, Permissions.Leave.PolicyManage, Permissions.Leave.BalanceView, Permissions.Leave.BalanceAdjust,
            Permissions.Leave.RequestView, Permissions.Leave.RequestCreateOnBehalf, Permissions.Leave.RequestCancel, Permissions.Leave.HolidayManage,
            Permissions.Attendance.View, Permissions.Attendance.Manage, Permissions.Attendance.RegularizationView,
            Permissions.Attendance.ShiftManage, Permissions.Attendance.RosterManage, Permissions.Attendance.DeviceManage,
            Permissions.Client.View, Permissions.Client.Manage, Permissions.Client.ContactManage,
            Permissions.Contract.View, Permissions.Contract.Manage,
            Permissions.Project.View, Permissions.Project.Create, Permissions.Project.Manage, Permissions.Project.TaskView, Permissions.Project.TaskManage,
            Permissions.Project.MilestoneView, Permissions.Project.MilestoneManage, Permissions.Project.SprintView, Permissions.Project.SprintManage,
            Permissions.Project.ChangeRequestView, Permissions.Project.ChangeRequestManage, Permissions.Project.RaidView, Permissions.Project.RaidManage,
            Permissions.Project.SettingsManage,
            Permissions.Skill.View, Permissions.Skill.Manage, Permissions.Skill.EmployeeSkillView, Permissions.Skill.EmployeeSkillManage,
            Permissions.Resource.ProfileView, Permissions.Resource.ProfileManage, Permissions.Resource.RequestView, Permissions.Resource.RequestManage,
            Permissions.Resource.AllocationView, Permissions.Resource.AllocationManage, Permissions.Resource.UtilizationView,
            Permissions.Project.FinancialsView, Permissions.Project.FinancialsManage, Permissions.Project.BillingRaise, Permissions.Project.BillingApprove,
            Permissions.Payroll.ComponentManage, Permissions.Payroll.StructureManage, Permissions.Payroll.SettingsManage,
            Permissions.Payroll.EmployeeSalaryView, Permissions.Payroll.EmployeeSalaryManage, Permissions.Payroll.InputManage,
            Permissions.Payroll.TaxDeclarationView, Permissions.Payroll.TaxDeclarationVerify,
            Permissions.Payroll.RunView, Permissions.Payroll.RunProcess, Permissions.Payroll.RunFinalize, Permissions.Payroll.ReportView,
            Permissions.Compliance.RuleView, Permissions.Compliance.RuleManage, Permissions.Compliance.FilingView, Permissions.Compliance.FilingManage,
            Permissions.Compensation.BandView, Permissions.Compensation.BandManage, Permissions.Compensation.RevisionView, Permissions.Compensation.RevisionManage,
            Permissions.Compensation.VariablePayView, Permissions.Compensation.VariablePayManage, Permissions.Compensation.EquityView, Permissions.Compensation.EquityManage,
            Permissions.Benefit.PlanView, Permissions.Benefit.PlanManage, Permissions.Benefit.EnrollmentView, Permissions.Benefit.EnrollmentManage,
            Permissions.Self.TaxDeclarationManage, Permissions.Self.BenefitManage, Permissions.Self.CompensationView, Permissions.Self.LoanApply,
            Permissions.Workforce.PlanView, Permissions.Workforce.PlanManage, Permissions.Workforce.RequestView, Permissions.Workforce.RequestManage,
            Permissions.Recruitment.RequisitionView, Permissions.Recruitment.RequisitionManage, Permissions.Recruitment.PostingView, Permissions.Recruitment.PostingManage,
            Permissions.Recruitment.ApplicationView, Permissions.Recruitment.ApplicationManage, Permissions.Recruitment.OfferView, Permissions.Recruitment.OfferManage,
            Permissions.Recruitment.SettingsManage, Permissions.Recruitment.AnalyticsView,
            Permissions.Onboarding.TemplateView, Permissions.Onboarding.TemplateManage, Permissions.Onboarding.CaseView, Permissions.Onboarding.CaseManage,
            Permissions.Onboarding.TaskComplete,
            Permissions.Performance.CycleView, Permissions.Performance.CycleManage, Permissions.Performance.GoalManage, Permissions.Performance.ReviewView,
            Permissions.Performance.ReviewManageAsManager, Permissions.Performance.CalibrationManage, Permissions.Performance.PipView, Permissions.Performance.PipManage,
            Permissions.Learning.CourseView, Permissions.Learning.CourseManage, Permissions.Learning.EnrollmentView, Permissions.Learning.EnrollmentManage,
            Permissions.Learning.CertificationView,
            Permissions.Career.PathView, Permissions.Career.PathManage, Permissions.Career.PromotionView, Permissions.Career.PromotionManage,
            Permissions.Career.SuccessionView, Permissions.Career.SuccessionManage, Permissions.Career.TalentReviewManage,
            Permissions.Asset.View, Permissions.Asset.Manage, Permissions.Asset.CategoryManage,
            Permissions.Spend.CategoryManage, Permissions.Spend.ClaimView, Permissions.Spend.ClaimPay, Permissions.Spend.TravelView, Permissions.Spend.TravelAdvanceManage,
            Permissions.Loan.View, Permissions.Loan.Manage, Permissions.Loan.TypeManage,
            Permissions.Reward.CatalogView, Permissions.Reward.CatalogManage, Permissions.Reward.ProgramManage, Permissions.Reward.RecognitionView,
            Permissions.Reward.RedemptionManage,
            Permissions.Engagement.SurveyView, Permissions.Engagement.SurveyManage, Permissions.Engagement.ResultsView,
            Permissions.Helpdesk.TicketView, Permissions.Helpdesk.TicketManage, Permissions.Helpdesk.CategoryManage, Permissions.Helpdesk.KnowledgeManage,
            Permissions.Separation.CaseView, Permissions.Separation.CaseManage, Permissions.Separation.ClearanceManage,
            Permissions.Separation.SettlementManage, Permissions.Separation.AlumniView, Permissions.Separation.PolicyManage, Permissions.Separation.OffboardingManage, Permissions.Separation.TerminationManage, Permissions.Separation.AnalyticsView,
            Permissions.Report.View, Permissions.Report.Export, Permissions.Report.ScheduleManage, Permissions.Report.ExecutiveView,
            Permissions.DataHub.ImportRun, Permissions.DataHub.IntegrationView, Permissions.DataHub.IntegrationManage,
            Permissions.Ai.AssistantUse, Permissions.Ai.UsageView, Permissions.Admin.IdentityProviderManage,
            Permissions.Sales.BookingCreate, Permissions.Sales.BookingViewAll, Permissions.Sales.BookingApprove, Permissions.Sales.BookingDelete, Permissions.Admin.CustomFieldManage,
            Permissions.Crm.ProspectView, Permissions.Crm.ProspectManage, Permissions.Crm.LeadView, Permissions.Crm.LeadManage, Permissions.Crm.LeadAssign, Permissions.Crm.DealView, Permissions.Crm.DealManage,
            Permissions.Crm.PresalesView, Permissions.Crm.PresalesManage, Permissions.Crm.ProposalView, Permissions.Crm.ProposalManage, Permissions.Crm.CampaignView, Permissions.Crm.CampaignManage,
            Permissions.Crm.SettingsManage,
        })
        {
            role.Grant(permission, DataScope.Tenant);
        }

        User admin = User.Invite(AdminEmail, "Test Administrator", UserType.TenantUser, null, DateTime.UtcNow);
        admin.CompleteInvitation(hasher.Hash(AdminPassword), DateTime.UtcNow);
        AdminUserId = admin.Id;

        context.Set<Role>().Add(role);
        context.Set<User>().Add(admin);
        context.Set<UserRole>().Add(UserRole.Grant(admin.Id, role.Id, DateOnly.FromDateTime(DateTime.UtcNow)));

        await context.SaveChangesAsync();
    }
}

/// <summary>
/// Permissions for a test-scheme caller come from the headers it sent; everyone else's come from the
/// real provider, from role grants in the database.
/// </summary>
internal sealed class TestAwarePermissionProvider(
    IHttpContextAccessor httpContextAccessor,
    IdentityPermissionProvider real,
    ClaimsPermissionProvider fromClaims) : IPermissionProvider
{
    private bool IsTestCaller
        => httpContextAccessor.HttpContext?.User.Identity?.AuthenticationType == TestAuthHandler.SchemeName;

    public Task<PermissionSet> GetCurrentAsync(CancellationToken cancellationToken = default)
        => IsTestCaller ? fromClaims.GetCurrentAsync(cancellationToken) : real.GetCurrentAsync(cancellationToken);

    public Task<PermissionSet> GetForUserAsync(Guid userId, CancellationToken cancellationToken = default)
        => IsTestCaller ? fromClaims.GetForUserAsync(userId, cancellationToken) : real.GetForUserAsync(userId, cancellationToken);

    public Task InvalidateAsync(Guid userId, CancellationToken cancellationToken = default)
        => real.InvalidateAsync(userId, cancellationToken);
}

/// <summary>
/// Turns request headers into a signed-in caller holding exactly the permissions named.
/// </summary>
public sealed class TestAuthHandler(
    IOptionsMonitor<AuthenticationSchemeOptions> options,
    ILoggerFactory logger,
    UrlEncoder encoder) : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
{
    public const string SchemeName = "Test";
    public const string UserHeader = "X-Test-User";
    public const string PermissionsHeader = "X-Test-Permissions";

    public static bool IsTestRequest(HttpRequest request) => request.Headers.ContainsKey(UserHeader);

    protected override Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        if (!IsTestRequest(Request))
        {
            return Task.FromResult(AuthenticateResult.NoResult());
        }

        List<Claim> claims =
        [
            new(ClaimTypes.NameIdentifier, "aaaaaaaa-0000-0000-0000-00000000000a"),
            new(GggsClaims.PermissionVersion, "1"),

            // Recent enough that step-up never blocks; sensitive endpoints are tested separately.
            new("auth_time", DateTimeOffset.UtcNow.ToUnixTimeSeconds().ToString(System.Globalization.CultureInfo.InvariantCulture)),
        ];

        if (Request.Headers.TryGetValue(PermissionsHeader, out Microsoft.Extensions.Primitives.StringValues permissions))
        {
            claims.AddRange(permissions
                .ToString()
                .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Select(permission => new Claim("perm", permission)));
        }

        var principal = new ClaimsPrincipal(new ClaimsIdentity(claims, SchemeName));
        return Task.FromResult(AuthenticateResult.Success(new AuthenticationTicket(principal, SchemeName)));
    }
}

/// <summary>Shares one API host and database across the suite.</summary>
[CollectionDefinition(nameof(ApiCollection))]
public sealed class ApiCollection : ICollectionFixture<PeopleOsApiFactory>;
