using Gggs.BuildingBlocks.Jobs;

namespace Gggs.Modules.Project.Application;

/// <summary>Fans the hourly check-in reminders and escalations out to every tenant.</summary>
[PlatformJob("Project check-ins: hourly reminders before the due time, missed check-ins flagged, reviews waiting too long.")]
internal sealed class CheckInSweep(ITenantFanOutScheduler fanOut)
{
    public const string RecurringJobName = "project-check-ins";

    public Task RunAsync() => fanOut.FanOutAsync<CheckInJob>((job, tenantId) => job.RunAsync(tenantId));
}

internal sealed class CheckInJob(CheckInService checkIns, ILogger<CheckInJob> logger)
{
    public async Task RunAsync(Guid tenantId)
    {
        int sent = await checkIns.SweepAsync(CancellationToken.None);
        if (sent > 0)
        {
            logger.LogInformation("Project check-ins for tenant {TenantId}: {Count} notification(s) sent.", tenantId, sent);
        }
    }
}
