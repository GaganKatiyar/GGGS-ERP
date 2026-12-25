using Gggs.BuildingBlocks.Messaging;

namespace Gggs.Modules.Project.Contracts;

/// <summary>A project as other modules see it.</summary>
public sealed record ProjectSummary(
    Guid Id,
    string Code,
    string Name,
    Guid? ClientId,
    string Status,
    string Stage,
    Guid? ProjectManagerEmployeeId,
    DateOnly StartDate,
    DateOnly EndDate,
    bool IsDefault = false);

/// <summary>
/// One person's place on one project: the role, the share of their time and the dates. A default project
/// (<paramref name="IsDefault"/>) is theirs through their department: no team row, and no share of their time.
/// </summary>
public sealed record ProjectMembership(
    Guid MemberId,
    Guid ProjectId,
    string ProjectCode,
    string ProjectName,
    string ProjectStatus,
    Guid EmployeeId,
    string RoleName,
    int AllocationPercent,
    DateOnly StartDate,
    DateOnly? EndDate,
    bool Billable,
    bool IsActive,
    bool IsDefault = false);

/// <summary>What a project's SLA breaches cost in a month, as a share of its monthly fee.</summary>
public sealed record ServiceCreditMonth(Guid ProjectId, DateOnly Month, decimal Percent, int Breaches);

/// <summary>Project lookups for resources, check-ins and Employee 360 (ADR-12).</summary>
public interface IProjectDirectory
{
    /// <summary>Service credits owed on these projects, month by month. Excluded breaches are left out, and each month's cap applied.</summary>
    Task<IReadOnlyList<ServiceCreditMonth>> ServiceCreditsAsync(IEnumerable<Guid> projectIds, CancellationToken cancellationToken = default);

    Task<IReadOnlyDictionary<Guid, ProjectSummary>> GetManyAsync(IEnumerable<Guid> projectIds, CancellationToken cancellationToken = default);

    /// <summary>Every project the employee has been on, current first.</summary>
    Task<IReadOnlyList<ProjectMembership>> MembershipsAsync(Guid employeeId, CancellationToken cancellationToken = default);

    /// <summary>
    /// Allocations overlapping the window, active or released; <paramref name="employeeIds"/> null means
    /// everyone. The project team is the allocation of record (spec §60): one row per person per role.
    /// </summary>
    Task<IReadOnlyList<ProjectAllocation>> AllocationsAsync(IEnumerable<Guid>? employeeIds, DateOnly firstDay, DateOnly lastDay, CancellationToken cancellationToken = default);

    /// <summary>The project each task belongs to.</summary>
    Task<IReadOnlyDictionary<Guid, Guid>> TaskProjectsAsync(IEnumerable<Guid> taskIds, CancellationToken cancellationToken = default);

    /// <summary>
    /// What project financials need: billing type, budgets, progress, milestones and the whole team
    /// with their rates. <paramref name="projectIds"/> null means every project that is not cancelled.
    /// </summary>
    Task<IReadOnlyList<ProjectFinancialFacts>> FinancialFactsAsync(IEnumerable<Guid>? projectIds, CancellationToken cancellationToken = default);
}

/// <summary>A milestone as billing sees it: achieved or not, and whether it is invoiced on achievement.</summary>
public sealed record MilestoneFact(
    Guid Id,
    string Name,
    DateOnly PlannedDate,
    DateOnly? ActualDate,
    string Status,
    bool IsBillable,
    bool RequiresAcceptance = false,
    DateOnly? AcceptedOn = null,
    string? AcceptedBy = null,
    string? AcceptanceEvidence = null);

/// <summary>A project's commercial facts (spec §74-77).</summary>
public sealed record ProjectFinancialFacts(
    Guid Id,
    string Code,
    string Name,
    string Status,
    string BillingType,
    string Currency,
    decimal? Budget,
    decimal? RevenueTarget,
    decimal? CostBudget,
    Guid? ClientId,
    Guid? ContractId,
    Guid? ProjectManagerEmployeeId,
    Guid? DepartmentId,
    DateOnly StartDate,
    DateOnly EndDate,
    decimal ProgressPercent,
    IReadOnlyList<MilestoneFact> Milestones,
    IReadOnlyList<ProjectAllocation> Team,
    int DoneTasks = 0,
    int DoneStoryPoints = 0,
    string? HealthStatus = null);

public sealed record ProjectAllocation(
    Guid MemberId,
    Guid ProjectId,
    string ProjectCode,
    string ProjectName,
    string ProjectStatus,
    Guid EmployeeId,
    Guid ProjectRoleId,
    string RoleName,
    int AllocationPercent,
    DateOnly StartDate,
    DateOnly? EndDate,
    bool Billable,
    decimal? BillingRate,
    decimal? CostRate,
    bool IsActive,
    string? BillingUnit = null);

/// <summary>One person's planned effort on a project for one day: their allocated share of a working day.</summary>
public sealed record PlannedHours(Guid EmployeeId, Guid ProjectId, DateOnly Date, bool Billable, decimal Hours);

/// <summary>
/// Effort as the allocations plan it - there are no timesheets, so cost, revenue and utilization are worked
/// out from who is on which project, for what share of their time, on which days.
/// </summary>
public static class PlannedEffort
{
    /// <summary>A working day's hours where nothing says otherwise.</summary>
    public const decimal StandardHoursPerDay = 8;

    /// <summary>
    /// Each allocation's hours, day by day, over the window: <paramref name="hoursPerDay"/> times the allocation
    /// share, on the days <paramref name="isWorkingDay"/> allows (Monday to Friday when it is not given).
    /// </summary>
    public static IEnumerable<PlannedHours> Daily(
        IEnumerable<ProjectAllocation> allocations,
        DateOnly from,
        DateOnly to,
        Func<Guid, DateOnly, bool>? isWorkingDay = null,
        Func<Guid, decimal>? hoursPerDay = null)
    {
        ArgumentNullException.ThrowIfNull(allocations);
        foreach (ProjectAllocation allocation in allocations)
        {
            DateOnly first = allocation.StartDate > from ? allocation.StartDate : from;
            DateOnly last = allocation.EndDate is { } end && end < to ? end : to;
            decimal day = (hoursPerDay?.Invoke(allocation.EmployeeId) ?? StandardHoursPerDay) * allocation.AllocationPercent / 100m;
            for (DateOnly date = first; date <= last; date = date.AddDays(1))
            {
                bool working = isWorkingDay?.Invoke(allocation.EmployeeId, date) ?? date.DayOfWeek is not (DayOfWeek.Saturday or DayOfWeek.Sunday);
                if (working && day > 0)
                {
                    yield return new PlannedHours(allocation.EmployeeId, allocation.ProjectId, date, allocation.Billable, day);
                }
            }
        }
    }
}

/// <summary>Putting someone on a project, as resource management does when it fills a request.</summary>
public sealed record StaffingRequest(
    Guid ProjectId,
    Guid EmployeeId,
    Guid? ProjectRoleId,
    DateOnly StartDate,
    DateOnly? EndDate,
    int AllocationPercent,
    bool Billable,
    decimal? BillingRate,
    decimal? CostRate,
    string? Notes);

/// <summary>
/// Allocation commands for resource management (spec §60, §68-69). The caller has already decided the
/// change is allowed; these write into the caller's unit of work and save nothing themselves.
/// </summary>
public interface IProjectStaffing
{
    Task<Guid> AllocateAsync(StaffingRequest request, CancellationToken cancellationToken = default);

    Task UpdateAllocationAsync(Guid memberId, int allocationPercent, DateOnly startDate, DateOnly? endDate, bool billable, CancellationToken cancellationToken = default);

    Task ReleaseAsync(Guid memberId, DateOnly lastDay, CancellationToken cancellationToken = default);
}

/// <summary>An unfinished task someone is assigned, for a leaver's handover.</summary>
public sealed record OpenProjectTask(Guid TaskId, Guid ProjectId, string Code, string Title, DateOnly? DueDate);

/// <summary>
/// Task assignment for a leaver's handover (Separation). Writes into the caller's unit of work and
/// saves nothing itself.
/// </summary>
public interface IProjectTasks
{
    Task<IReadOnlyList<OpenProjectTask>> OpenForAssigneeAsync(Guid employeeId, CancellationToken cancellationToken = default);

    /// <summary>Gives every unfinished task of <paramref name="fromEmployeeId"/> to <paramref name="toEmployeeId"/>; returns how many moved.</summary>
    Task<int> ReassignOpenAsync(Guid fromEmployeeId, Guid toEmployeeId, CancellationToken cancellationToken = default);
}

/// <summary>Project access as the Project module decides it, for modules acting on project data (billing, requests).</summary>
public interface IProjectPermissions
{
    Task<bool> CanAsync(Guid projectId, string permission, CancellationToken cancellationToken = default);

    /// <summary>Projects visible under <paramref name="permission"/>; null for all of them.</summary>
    Task<IReadOnlyCollection<Guid>?> VisibleIdsAsync(string permission, CancellationToken cancellationToken = default);
}

/// <summary>Someone joined a project, their place on it changed, or they were released from it.</summary>
[MessageType("gggs.project.team-changed")]
public sealed record ProjectTeamChangedIntegrationEvent(Guid ProjectId, Guid MemberId, Guid EmployeeId, string Change) : IntegrationEvent;

/// <summary>Who runs a project. Everyone named is told when a booking approval assigns them.</summary>
public sealed record ProjectTeam(
    Guid? ProjectManagerEmployeeId,
    Guid? DeliveryManagerEmployeeId,
    Guid? AccountManagerEmployeeId,
    Guid? ProgramManagerEmployeeId,
    Guid? OnsiteManagerEmployeeId,
    Guid? ProjectLeadEmployeeId);

/// <summary>A customer project created by an approved sales booking. <c>BillingModel</c> is "FixedPrice" or "TimeAndMaterial".</summary>
public sealed record NewCustomerProject(
    string? Code,
    string Name,
    Guid ClientId,
    Guid? BusinessUnitId,
    Guid? DepartmentId,
    DateOnly StartDate,
    DateOnly EndDate,
    string BillingModel,
    string Currency,
    decimal? Budget,
    string? CategoryCode,
    string? ServiceTypeCode,
    IReadOnlyList<string> OfferingCodes,
    IReadOnlyList<string> TechStackCodes,
    IReadOnlyList<string> SubTechStackCodes,
    string? Description,
    ProjectTeam Team);

public sealed record ProvisionedProject(Guid Id, string Code, string Name);

/// <summary>An open project of a customer, for a booking against an existing project.</summary>
public sealed record CustomerProjectOption(Guid Id, string Code, string Name, string BillingModel, string Currency, ProjectTeam Team);

/// <summary>A billing milestone a booking adds to its project (invoiced on or after the due date).</summary>
public sealed record NewBillingMilestone(string Name, DateOnly DueDate);

/// <summary>
/// Projects created and extended from another module (sales booking approval). Runs inside the
/// caller's transaction and applies the same validation as the project form.
/// </summary>
public interface IProjectProvisioning
{
    Task<ProvisionedProject> CreateAsync(NewCustomerProject project, CancellationToken cancellationToken = default);

    /// <summary>Changes the team; null leaves a role as it is.</summary>
    Task SetTeamAsync(Guid projectId, ProjectTeam team, CancellationToken cancellationToken = default);

    /// <summary>Adds billable milestones and returns their ids, in order.</summary>
    Task<IReadOnlyList<Guid>> AddBillingMilestonesAsync(Guid projectId, IReadOnlyList<NewBillingMilestone> milestones, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<CustomerProjectOption>> OpenForClientAsync(Guid clientId, CancellationToken cancellationToken = default);

    Task<string> NextCodeAsync(CancellationToken cancellationToken = default);

    Task<bool> CodeInUseAsync(string code, CancellationToken cancellationToken = default);
}
