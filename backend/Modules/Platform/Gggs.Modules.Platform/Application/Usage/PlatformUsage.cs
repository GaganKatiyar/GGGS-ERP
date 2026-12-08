using System.Reflection;
using System.Text.Json;
using Gggs.BuildingBlocks.Jobs;
using Gggs.BuildingBlocks.Installation;
using Gggs.Modules.Platform.Contracts;
using Gggs.Modules.Platform.Infrastructure;
using Hangfire;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Gggs.Modules.Platform.Application.Usage;

/*
 * The installation's side of the handshake with the platform console (the GGGSPlatform database). The console
 * never connects to this database: it asks with ProvisioningRequest rows for this customer, and this
 * worker reports back into the GGGSPlatform database's `hr` schema under the customer's id. See
 * docs/gggs-database-contract.md.
 */

/// <summary>
/// Each module counts its own rows, and only the counts - plus the administrators' names, which the
/// console shows - are written to the GGGSPlatform database.
/// </summary>
internal sealed class PlatformUsageJob(
    IEnumerable<IUsageProbe> probes,
    IOrganisationAdministrators administrators,
    PlatformUsageRecorder recorder,
    IOrganisation organisation,
    IOrganisationClock clock,
    TimeProvider timeProvider)
{
    public const string RecurringJobName = "platform-usage";

    public async Task RunAsync()
    {
        DateTime now = timeProvider.GetUtcNow().UtcDateTime;
        DateTime todayStartUtc = await clock.ToUtcAsync(await clock.TodayAsync(CancellationToken.None), TimeOnly.MinValue, CancellationToken.None);

        var reading = new UsageReading();
        foreach (IUsageProbe probe in probes)
        {
            await probe.ReadAsync(reading, todayStartUtc, CancellationToken.None);
        }

        Guid customerId = (await organisation.GetAsync(CancellationToken.None)).CustomerId;
        await recorder.SaveAsync(customerId, reading, now, CancellationToken.None);
        await recorder.SaveAdministratorsAsync(customerId, await administrators.ListAsync(CancellationToken.None), now, CancellationToken.None);
    }
}

/// <summary>Writes the organisation's figures and administrators into the GGGSPlatform database.</summary>
public sealed class PlatformUsageRecorder(PlatformCatalogDbContext catalog)
{
    public async Task SaveAsync(Guid customerId, UsageReading reading, DateTime now, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(reading);
        UsageRow? usage = await catalog.Usages.FirstOrDefaultAsync(row => row.CustomerId == customerId, cancellationToken);
        if (usage is null)
        {
            usage = new UsageRow { Id = Guid.CreateVersion7(), CustomerId = customerId };
            catalog.Usages.Add(usage);
        }

        usage.MeasuredDate = now;
        usage.Employees = Math.Max(0, reading.Employees ?? 0);
        usage.Users = Math.Max(0, reading.Users ?? 0);
        usage.SignedInToday = Math.Max(0, reading.SignedInToday ?? 0);
        usage.LastSignIn = reading.LastSignIn;
        usage.EmailsSentToday = Math.Max(0, reading.EmailsSentToday ?? 0);
        usage.EmailsFailedToday = Math.Max(0, reading.EmailsFailedToday ?? 0);
        usage.EmailsLoggedToday = Math.Max(0, reading.EmailsLoggedToday ?? 0);
        usage.EmailChannel = Trim(reading.EmailChannel, 200);
        usage.SignIn = Trim(reading.SignIn, 200);
        await catalog.SaveChangesAsync(cancellationToken);
    }

    public async Task SaveAdministratorsAsync(Guid customerId, IReadOnlyList<OrganisationAdministratorInfo> admins, DateTime now, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(admins);
        catalog.Administrators.RemoveRange(await catalog.Administrators.Where(row => row.CustomerId == customerId).ToListAsync(cancellationToken));
        catalog.Administrators.AddRange(admins.Select(admin => new AdministratorRow
        {
            CustomerId = customerId,
            UserId = admin.UserId,
            Email = admin.Email,
            DisplayName = admin.DisplayName,
            Status = admin.Status,
            LastLoginDate = admin.LastLoginDate,
            InvitationExpiresDate = admin.InvitationExpiresDate,
            MeasuredDate = now,
        }));
        await catalog.SaveChangesAsync(cancellationToken);
    }

    private static string? Trim(string? value, int length) => string.IsNullOrWhiteSpace(value) ? null : value.Trim() is { Length: var n } text && n > length ? text[..length] : value.Trim();
}

/// <summary>
/// Carries out what platform staff asked of this customer's installation in the console, oldest
/// first: inviting or re-inviting an administrator, retrying a failed job.
/// </summary>
internal sealed class PlatformSyncJob(
    PlatformCatalogDbContext catalog,
    IOrganisation organisation,
    IOrganisationAdministrators administrators,
    IJobMonitor jobs,
    PlatformUsageRecorder recorder,
    TimeProvider timeProvider,
    ILogger<PlatformSyncJob> logger)
{
    public const string RecurringJobName = "platform-sync";

    public async Task RunAsync()
    {
        Guid customerId = (await organisation.GetAsync()).CustomerId;
        List<ProvisioningRequestRow> pending = await catalog.ProvisioningRequests
            .Where(request => request.CustomerId == customerId && request.Status == ProvisioningRequestStatus.Pending)
            .OrderBy(request => request.RequestedDate)
            .Take(50)
            .ToListAsync();

        foreach (ProvisioningRequestRow request in pending)
        {
            DateTime now = timeProvider.GetUtcNow().UtcDateTime;
            try
            {
                string result = request.Kind switch
                {
                    ProvisioningRequestKind.SeedOrganisation => throw new InvalidOperationException(
                        "Installations are set up on the server with Gggs.Worker --init, not from the console."),
                    ProvisioningRequestKind.AddAdministrator => await AdministratorsAsync(customerId, () => administrators.AddAsync(request.Email!, request.DisplayName)),
                    ProvisioningRequestKind.ResendAdministratorInvitation => await AdministratorsAsync(customerId, () => administrators.ResendInvitationAsync(request.Email!)),
                    ProvisioningRequestKind.RetryJob => jobs.Retry(request.JobId ?? string.Empty)
                        ? $"Job {request.JobId} queued again."
                        : throw new InvalidOperationException($"Job {request.JobId} is no longer waiting to be retried."),
                    _ => throw new InvalidOperationException($"Unknown request kind {request.Kind}."),
                };
                request.Complete(true, result, now);
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                logger.LogWarning(exception, "Platform request {RequestId} ({Kind}) failed.", request.Id, request.Kind);
                request.Complete(false, exception.Message, now);
            }

            await catalog.SaveChangesAsync();
        }
    }

    private async Task<string> AdministratorsAsync(Guid customerId, Func<Task<string>> work)
    {
        string result = await work();

        // Show the new state in the console straight away rather than at the next hourly report.
        IReadOnlyList<OrganisationAdministratorInfo> admins = await administrators.ListAsync();
        await recorder.SaveAdministratorsAsync(customerId, admins, timeProvider.GetUtcNow().UtcDateTime, CancellationToken.None);
        return result;
    }
}

/// <summary>Every five minutes, tells the platform console how this application's background jobs are doing.</summary>
internal sealed class JobHealthReporter(PlatformCatalogDbContext catalog, IOrganisation organisation, IJobMonitor jobs, TimeProvider timeProvider)
{
    public const string RecurringJobName = "platform-job-health";

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    /// <summary>The release this installation runs, so the console can show which customers an upgrade has reached.</summary>
    private static readonly string? Version = Assembly.GetEntryAssembly()?.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion is { } version
        ? version[..Math.Min(version.Length, 64)]
        : null;

    public async Task RunAsync()
    {
        Guid customerId = (await organisation.GetAsync()).CustomerId;

        // The start-up report and the scheduled one can run at the same moment. When both find no row,
        // the second insert loses on the key: it then updates the row the first one wrote.
        for (int attempt = 1; ; attempt++)
        {
            try
            {
                await WriteAsync(customerId);
                return;
            }
            catch (DbUpdateException) when (attempt == 1)
            {
                catalog.ChangeTracker.Clear();
            }
        }
    }

    private async Task WriteAsync(Guid customerId)
    {
        JobHealthRow? row = await catalog.JobHealth.FirstOrDefaultAsync(health => health.CustomerId == customerId);
        if (row is null)
        {
            row = new JobHealthRow { CustomerId = customerId };
            catalog.JobHealth.Add(row);
        }

        row.MeasuredDate = timeProvider.GetUtcNow().UtcDateTime;
        row.Version = Version;
        row.ServersJson = JsonSerializer.Serialize(jobs.Servers().Select(server => new { server.Name, Heartbeat = server.LastHeartbeat, server.Workers }), Json);
        row.RecurringJson = JsonSerializer.Serialize(jobs.RecurringJobs(), Json);
        row.FailedJson = JsonSerializer.Serialize(
            jobs.FailedJobs(50).Select(job => new { job.Id, job.Job, job.FailedAt, job.Reason }),
            Json);
        await catalog.SaveChangesAsync();
    }
}

internal sealed class PlatformUsageJobRegistration(IRecurringJobManager recurringJobs, IBackgroundJobClient backgroundJobs) : IHostedService
{
    public Task StartAsync(CancellationToken cancellationToken)
    {
        recurringJobs.AddOrUpdate<PlatformUsageJob>(PlatformUsageJob.RecurringJobName, job => job.RunAsync(), "10 * * * *");
        recurringJobs.AddOrUpdate<PlatformSyncJob>(PlatformSyncJob.RecurringJobName, job => job.RunAsync(), Cron.Minutely());
        recurringJobs.AddOrUpdate<JobHealthReporter>(JobHealthReporter.RecurringJobName, job => job.RunAsync(), "*/5 * * * *");

        // Once at start too, so a fresh install has figures and health without waiting.
        backgroundJobs.Enqueue<PlatformUsageJob>(job => job.RunAsync());
        backgroundJobs.Enqueue<JobHealthReporter>(job => job.RunAsync());
        return Task.CompletedTask;
    }

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}
