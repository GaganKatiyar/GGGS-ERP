using Gggs.BuildingBlocks.Application;
using Gggs.BuildingBlocks.Application.Hosting;
using Gggs.BuildingBlocks.Caching;
using Gggs.BuildingBlocks.Files;
using Gggs.BuildingBlocks.Jobs;
using Gggs.BuildingBlocks.Messaging;
using Gggs.BuildingBlocks.Installation;
using Gggs.BuildingBlocks.Observability;
using Gggs.BuildingBlocks.Secrets;
using Gggs.BuildingBlocks.Security;
using Gggs.BuildingBlocks.Web.Modules;
using Gggs.Composition;
using Gggs.Data;
using Gggs.Modules.Platform.Application.Setup;

/*
 * Nuts and Bolts - the background host (ADR-12).
 *
 * A separate process from the API on purpose: background work scales on backlog, the API on request
 * traffic, and running both in one process would let a burst of either starve the other.
 *
 * Two jobs live here. The outbox dispatcher delivers every module's integration events to the
 * consumers registered for them, in-process and against the same database. Hangfire runs scheduled
 * and queued work.
 *
 * It composes the same modules from the same catalog as the API, so a consumer enforces exactly the
 * rules an endpoint does. What it does not share is a signed-in user: writes here are attributed to
 * the system identity, which is what the audit columns record.
 *
 * One installation serves one customer. `Gggs.Worker --init <administrator email>` sets a new
 * installation up - every module's defaults, and an invitation to its first administrator - and
 * exits; run it once after the first migration. It is safe to run again.
 */

const string ServiceName = "worker";

HostApplicationBuilder builder = Host.CreateApplicationBuilder(args);

// Run by the Service Control Manager on a server (infra/iis/New-CustomerSite.ps1); does nothing when
// started from a console.
builder.Services.AddWindowsService(options => options.ServiceName = "PeopleOS Worker");

GggsPlatformOptions platform = builder.AddGggsPlatformOptions(ServiceName);

builder.AddGggsLogging(ServiceName);
builder.AddGggsTelemetry(ServiceName);

builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddGggsInstallation(builder.Configuration);
builder.Services.AddGggsCaching(builder.Configuration, ServiceName);
builder.Services.AddGggsSecretStore(builder.Configuration, platform.DeploymentProfile);
builder.Services.AddGggsSensitiveData(builder.Configuration[SensitiveDataExtensions.KeysPathSetting]);
builder.Services.AddGggsFileStorage(builder.Configuration, platform.DeploymentProfile);

// No request, so no signed-in user. Writes are attributed to the system identity - honest about the
// fact that no person made the change.
builder.Services.AddScoped<ICurrentUser>(_ => new SystemCurrentUser(SystemUsers.System));

builder.Services.AddGggsAppDbContext(builder.Configuration, ModuleCatalog.ModelAssemblies);
builder.Services.AddGggsMessaging<AppDbContext>(builder.Configuration);

var moduleContext = new ModuleContext(builder.Configuration, builder.Environment);
foreach (IModule module in ModuleCatalog.All)
{
    module.AddServices(builder.Services, moduleContext);
    module.AddBackgroundServices(builder.Services, moduleContext);
}

builder.Services.AddGggsOutboxDispatcher<AppDbContext>();

builder.Services.AddGggsJobs(builder.Configuration, DataExtensions.ConnectionStringName);
builder.Services.AddGggsJobServer();

IHost host = builder.Build();

int init = Array.IndexOf(args, "--init");
if (init >= 0)
{
    string? administratorEmail = init + 1 < args.Length && !args[init + 1].StartsWith("--", StringComparison.Ordinal) ? args[init + 1] : null;
    InstallationSetupResult result = await host.Services.GetRequiredService<InstallationSetup>().RunAsync(administratorEmail);
    foreach ((string seeder, string? error) in result.Steps)
    {
        Console.WriteLine(error is null ? $"  ok      {seeder}" : $"  FAILED  {seeder}: {error}");
    }

    Console.WriteLine(result.Succeeded ? "Setup finished." : "Setup finished with failures; fix them and run --init again.");
    return result.Succeeded ? 0 : 1;
}

await host.RunAsync();
return 0;
