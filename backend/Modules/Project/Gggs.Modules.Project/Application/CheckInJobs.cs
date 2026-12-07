using Gggs.BuildingBlocks.Jobs;

namespace Gggs.Modules.Project.Application;

internal sealed class CheckInJob(CheckInService checkIns, ILogger<CheckInJob> logger)
{
    public const string RecurringJobName = "project-check-ins";

    public async Task RunAsync()
    {
        int sent = await checkIns.SweepAsync(CancellationToken.None);
        if (sent > 0)
        {
            logger.LogInformation("Project check-ins: {Count} notification(s) sent.", sent);
        }
    }
}
