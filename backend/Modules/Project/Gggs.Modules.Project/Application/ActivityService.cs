using Gggs.BuildingBlocks.Domain.Exceptions;
using Gggs.BuildingBlocks.Security;
using Gggs.Data;
using Gggs.Modules.Project.Domain;
using Gggs.Modules.Project.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace Gggs.Modules.Project.Application;

public sealed record ActivityTaskGroup(string Category, IReadOnlyList<string> Tasks);

public sealed record ActivityTeamOption(Guid EmployeeId, string Name, string? RoleName, int AllocationPercent);

/// <summary>One person's planned work on a milestone.</summary>
public sealed record MilestoneActivityItem(
    Guid Id,
    Guid EmployeeId,
    string? EmployeeName,
    string? RoleName,
    decimal PlannedHours,
    DateOnly StartDate,
    DateOnly EndDate,
    ActivityStatus Status,
    IReadOnlyList<string> Tasks);

/// <summary>A milestone's period and the activities planned in it.</summary>
public sealed record MilestoneActivities(Guid MilestoneId, DateOnly PeriodFrom, DateOnly PeriodTo, IReadOnlyList<MilestoneActivityItem> Activities);

/// <summary>The plan's activities for every milestone of a project, the team to plan from and the task catalog.</summary>
public sealed record ProjectActivities(IReadOnlyList<MilestoneActivities> Milestones, IReadOnlyList<ActivityTeamOption> Team, IReadOnlyList<ActivityTaskGroup> Catalog);

public sealed record ActivityBody(Guid EmployeeId, decimal PlannedHours, ActivityStatus? Status, IReadOnlyList<string>? Tasks);

public sealed record ActivitiesBody(IReadOnlyList<ActivityBody> Activities);

/// <summary>
/// The project plan's activities: who works on each milestone (a billing month or a delivery milestone), their planned
/// hours and the tasks they work on.
/// </summary>
internal sealed class ActivityService(AppDbContext dbContext, ProjectAccess access, ProjectService projects)
{
    public static IReadOnlyList<ActivityTaskGroup> Catalog { get; } = [.. ActivityCatalog.Default.Select(group => new ActivityTaskGroup(group.Category, group.Tasks))];

    public async Task<ProjectActivities> ForProjectAsync(Guid projectId, CancellationToken cancellationToken)
    {
        await access.EnsureAsync(projectId, Permissions.Project.MilestoneView, cancellationToken);
        ProjectEntityInfo project = await ProjectAsync(projectId, cancellationToken);
        List<ProjectMilestone> milestones = await dbContext.ProjectMilestones.AsNoTracking()
            .Where(milestone => milestone.ProjectId == projectId && milestone.Status != MilestoneStatus.Cancelled).ToListAsync(cancellationToken);
        List<MilestoneActivity> activities = await dbContext.MilestoneActivities.AsNoTracking().Where(activity => activity.ProjectId == projectId).ToListAsync(cancellationToken);

        Dictionary<Guid, (DateOnly From, DateOnly To)> periods = milestones.ToDictionary(milestone => milestone.Id, milestone => PeriodOf(milestones, milestone, project.StartDate));

        List<ActivityTeamOption> team = await TeamAsync(projectId, cancellationToken);
        Dictionary<Guid, ActivityTeamOption> byEmployee = team.GroupBy(option => option.EmployeeId).ToDictionary(group => group.Key, group => group.First());
        Dictionary<Guid, string> names = await projects.NamesAsync(activities.Select(activity => (Guid?)activity.EmployeeId), cancellationToken);

        return new ProjectActivities(
            [.. milestones.OrderBy(milestone => milestone.PlannedDate).Select(milestone =>
            {
                (DateOnly from, DateOnly to) = periods[milestone.Id];
                return new MilestoneActivities(milestone.Id, from, to, [.. activities.Where(activity => activity.MilestoneId == milestone.Id)
                    .OrderBy(activity => names.GetValueOrDefault(activity.EmployeeId), StringComparer.CurrentCulture)
                    .Select(activity => Item(activity, names, byEmployee))]);
            })],
            team,
            Catalog);
    }

    /// <summary>Replaces who works on a milestone: people left out are taken off, others are added or updated.</summary>
    public async Task<MilestoneActivities> SaveAsync(Guid projectId, Guid milestoneId, ActivitiesBody body, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(body);
        await access.EnsureAsync(projectId, Permissions.Project.MilestoneManage, cancellationToken);
        ProjectEntityInfo project = await ProjectAsync(projectId, cancellationToken);
        List<ProjectMilestone> milestones = await dbContext.ProjectMilestones.AsNoTracking()
            .Where(milestone => milestone.ProjectId == projectId && milestone.Status != MilestoneStatus.Cancelled).ToListAsync(cancellationToken);
        ProjectMilestone milestone = milestones.FirstOrDefault(row => row.Id == milestoneId) ?? throw new NotFoundException(nameof(ProjectMilestone), milestoneId);
        (DateOnly from, DateOnly to) = PeriodOf(milestones, milestone, project.StartDate);

        List<ActivityBody> wanted = [.. (body.Activities ?? []).GroupBy(row => row.EmployeeId).Select(group => group.Last())];
        HashSet<Guid> onTeam = [.. await dbContext.ProjectTeamMembers.AsNoTracking().Where(member => member.ProjectId == projectId).Select(member => member.EmployeeId).ToListAsync(cancellationToken)];
        if (wanted.FirstOrDefault(row => !onTeam.Contains(row.EmployeeId)) is not null)
        {
            throw new DomainRuleException("ACTIVITY_NOT_ON_TEAM", "Plan activities only for people on the project team.");
        }

        HashSet<string> known = [.. ActivityCatalog.Default.SelectMany(group => group.Tasks)];
        if (wanted.SelectMany(row => row.Tasks ?? []).FirstOrDefault(task => !known.Contains(task)) is { } unknown)
        {
            throw new DomainRuleException("ACTIVITY_TASK", $"\"{unknown}\" is not in the activity catalog.");
        }

        List<MilestoneActivity> existing = await dbContext.MilestoneActivities.Where(activity => activity.MilestoneId == milestoneId).ToListAsync(cancellationToken);
        dbContext.MilestoneActivities.RemoveRange(existing.Where(activity => wanted.All(row => row.EmployeeId != activity.EmployeeId)));
        foreach (ActivityBody row in wanted)
        {
            MilestoneActivity? current = existing.FirstOrDefault(activity => activity.EmployeeId == row.EmployeeId);
            ActivityStatus status = row.Status ?? current?.Status ?? ActivityStatus.New;
            if (current is null)
            {
                dbContext.MilestoneActivities.Add(MilestoneActivity.Plan(projectId, milestoneId, row.EmployeeId, row.PlannedHours, from, to, status, row.Tasks ?? []));
            }
            else
            {
                current.Update(row.PlannedHours, from, to, status, row.Tasks ?? []);
            }
        }

        await dbContext.SaveChangesAsync(cancellationToken);
        ProjectActivities all = await ForProjectAsync(projectId, cancellationToken);
        return all.Milestones.First(row => row.MilestoneId == milestoneId);
    }

    /// <summary>
    /// The days a milestone covers: from the day after the milestone before it (for a billing milestone, the billing
    /// milestone before it) or the project's start, up to its own date.
    /// </summary>
    internal static (DateOnly From, DateOnly To) PeriodOf(IReadOnlyList<ProjectMilestone> milestones, ProjectMilestone milestone, DateOnly projectStart)
    {
        ProjectMilestone? before = milestones
            .Where(other => other.Id != milestone.Id && (!milestone.IsBillable || other.IsBillable)
                && (other.PlannedDate < milestone.PlannedDate || (other.PlannedDate == milestone.PlannedDate && other.Id.CompareTo(milestone.Id) < 0)))
            .MaxBy(other => other.PlannedDate);
        DateOnly from = before is null ? projectStart : before.PlannedDate.AddDays(1);
        return (from > milestone.PlannedDate ? milestone.PlannedDate : from, milestone.PlannedDate);
    }

    private static MilestoneActivityItem Item(MilestoneActivity activity, Dictionary<Guid, string> names, Dictionary<Guid, ActivityTeamOption> team)
        => new MilestoneActivityItem(
            activity.Id, activity.EmployeeId, names.GetValueOrDefault(activity.EmployeeId), team.GetValueOrDefault(activity.EmployeeId)?.RoleName, activity.PlannedHours,
            activity.StartDate, activity.EndDate, activity.Status, activity.Tasks);

    private async Task<List<ActivityTeamOption>> TeamAsync(Guid projectId, CancellationToken cancellationToken)
    {
        var members = await dbContext.ProjectTeamMembers.AsNoTracking()
            .Where(member => member.ProjectId == projectId && member.Status == TeamMemberStatus.Active)
            .Join(dbContext.ProjectRoles.AsNoTracking(), member => member.ProjectRoleId, role => role.Id, (member, role) => new { member.EmployeeId, member.AllocationPercent, RoleName = role.Name })
            .ToListAsync(cancellationToken);
        Dictionary<Guid, string> names = await projects.NamesAsync(members.Select(member => (Guid?)member.EmployeeId), cancellationToken);
        return [.. members.GroupBy(member => member.EmployeeId)
            .Select(group => new ActivityTeamOption(group.Key, names.GetValueOrDefault(group.Key) ?? "Someone", group.First().RoleName, group.Sum(member => member.AllocationPercent)))
            .OrderBy(option => option.Name, StringComparer.CurrentCulture)];
    }

    private sealed record ProjectEntityInfo(DateOnly StartDate);

    private async Task<ProjectEntityInfo> ProjectAsync(Guid projectId, CancellationToken cancellationToken)
        => await dbContext.Projects.AsNoTracking().Where(project => project.Id == projectId).Select(project => new ProjectEntityInfo(project.StartDate)).FirstOrDefaultAsync(cancellationToken)
            ?? throw new NotFoundException("Project", projectId);
}
