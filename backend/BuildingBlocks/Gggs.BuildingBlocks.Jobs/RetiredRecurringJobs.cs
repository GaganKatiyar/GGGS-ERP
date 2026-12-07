using Hangfire;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Gggs.BuildingBlocks.Jobs;

/// <summary>
/// Removes recurring jobs whose code is gone, when the job server starts.
/// <para>
/// A recurring job lives in the job store, not in the code: when a module or job class is deleted its
/// schedule stays behind and fails on every run, because the type can no longer be loaded. Each id
/// here is one such schedule; removing an id that is not there does nothing, so the list can stay.
/// </para>
/// </summary>
internal sealed class RetiredRecurringJobs(IRecurringJobManager recurringJobs, ILogger<RetiredRecurringJobs> logger) : IHostedService
{
    /// <summary>Schedules whose code was removed, by recurring-job id.</summary>
    public static readonly IReadOnlyList<string> Ids =
    [
        // The Timesheets module was removed (project check-ins replaced it).
        "timesheet-reminders",
    ];

    public Task StartAsync(CancellationToken cancellationToken)
    {
        foreach (string id in Ids)
        {
            recurringJobs.RemoveIfExists(id);
        }

        logger.LogDebug("Retired recurring jobs removed: {Ids}.", string.Join(", ", Ids));
        return Task.CompletedTask;
    }

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}
