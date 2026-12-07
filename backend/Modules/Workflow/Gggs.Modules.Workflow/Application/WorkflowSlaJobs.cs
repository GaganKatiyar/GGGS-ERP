using Gggs.BuildingBlocks.Jobs;
using Hangfire;

namespace Gggs.Modules.Workflow.Application;

/// <summary>Escalates one organisation's overdue tasks. The organisation is restored by the job activator before this runs.</summary>
internal sealed class WorkflowSlaJob(WorkflowEngine engine, ILogger<WorkflowSlaJob> logger)
{
    public const string RecurringJobName = "workflow-sla-sweep";

    public async Task RunAsync()
    {
        int escalated = await engine.EscalateOverdueAsync(CancellationToken.None);
        if (escalated > 0)
        {
            logger.LogInformation("Escalated {Count} overdue approval task(s).", escalated);
        }
    }
}

/// <summary>Puts the sweep on the worker's recurring schedule at startup. Idempotent.</summary>
internal sealed class WorkflowJobRegistration(IRecurringJobManager recurringJobs, IBackgroundJobClient backgroundJobs) : IHostedService
{
    public Task StartAsync(CancellationToken cancellationToken)
    {
        recurringJobs.AddOrUpdate<WorkflowSlaJob>(WorkflowSlaJob.RecurringJobName, job => job.RunAsync(), "*/10 * * * *");

        // Adds only approvals never set up, so queuing it at every start is harmless.
        backgroundJobs.Enqueue<WorkflowDefaultsJob>(job => job.RunAsync());
        return Task.CompletedTask;
    }

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}
