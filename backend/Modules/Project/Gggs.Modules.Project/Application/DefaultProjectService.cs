using Gggs.BuildingBlocks.Installation;
using Gggs.BuildingBlocks.Persistence;
using Gggs.Data;
using Gggs.Modules.Employee.Contracts;
using Gggs.Modules.Organization.Contracts;
using Gggs.Modules.Project.Contracts;
using Gggs.Modules.Project.Domain;
using Gggs.Modules.Project.Infrastructure;
using Microsoft.EntityFrameworkCore;
using ProjectEntity = Gggs.Modules.Project.Domain.Project;

namespace Gggs.Modules.Project.Application;

/// <summary>
/// A row of Project settings: the organisation or a department, and the default project its people book
/// to. Functions are not listed: they always book to their department's.
/// </summary>
public sealed record DefaultProjectRow(
    Guid? DepartmentId,
    string Name,
    string? DepartmentCode,
    bool HasDefaultProject,
    Guid? ProjectId,
    string? ProjectCode,
    string? ProjectName,
    bool IsInherited,
    Guid? ManagerEmployeeId,
    string? ManagerName);

/// <summary>What <see cref="DefaultProjectService.EnsureAllAsync"/> changed.</summary>
public sealed record DefaultProjectSync(int Created, int Reopened, int Closed);

/// <summary>Creates default projects, and works out which one each person books to on a given day.</summary>
public sealed class DefaultProjectService(AppDbContext dbContext, IOrgStructure org, IEmployeeDirectory employees, IOrganisationClock clock, TimeProvider timeProvider)
{
    /// <summary>The default projects the employee could book to in the window: more than one only if they changed department in it.</summary>
    public async Task<IReadOnlyCollection<Guid>> ForEmployeeAsync(Guid employeeId, DateOnly firstDay, DateOnly lastDay, CancellationToken cancellationToken = default)
    {
        List<OpenDefault> open = await OpenDefaultsAsync(cancellationToken);
        if (open.Count == 0)
        {
            return [];
        }

        IReadOnlyList<Guid> departments = await employees.DepartmentsDuringAsync(employeeId, firstDay, lastDay, cancellationToken);
        Dictionary<Guid, Guid?> parents = (await org.DepartmentsAsync(cancellationToken)).ToDictionary(department => department.Id, department => department.ParentDepartmentId);
        Dictionary<Guid, Guid> byDepartment = open.Where(row => row.DepartmentId is not null).ToDictionary(row => row.DepartmentId!.Value, row => row.ProjectId);
        Guid? organization = open.FirstOrDefault(row => row.DepartmentId is null)?.ProjectId;

        if (departments.Count == 0)
        {
            return organization is { } fallback ? [fallback] : [];
        }

        return [.. departments.Select(department => DefaultProjects.Resolve(department, parents, byDepartment, organization)).OfType<Guid>().Distinct()];
    }

    /// <summary>
    /// The default project the employee has now, as a place on a project; someone yet to join has the one
    /// they will start with, and someone who has left has none. Worked out, so it is never an allocation.
    /// </summary>
    public async Task<IReadOnlyList<ProjectMembership>> MembershipsAsync(Guid employeeId, CancellationToken cancellationToken = default)
    {
        if (!await employees.IsActiveAsync(employeeId, cancellationToken) || await employees.GetAsync(employeeId, cancellationToken) is not { } person)
        {
            return [];
        }

        DateOnly today = await clock.TodayAsync(cancellationToken);
        DateOnly joined = person.JoiningDate ?? today;
        DateOnly day = joined > today ? joined : today;
        IReadOnlyCollection<Guid> ids = await ForEmployeeAsync(employeeId, day, day, cancellationToken);
        List<ProjectEntity> projects = await dbContext.Projects.AsNoTracking().Where(project => ids.Contains(project.Id)).ToListAsync(cancellationToken);

        return [.. projects.Select(project => new ProjectMembership(
            project.Id, project.Id, project.Code, project.Name, project.Status.ToString(), employeeId, "Default project", 0, joined, null,
            Billable: false, IsActive: true, IsDefault: true))];
    }

    public async Task<IReadOnlyList<DefaultProjectRow>> ListAsync(CancellationToken cancellationToken = default)
    {
        List<OpenDefault> open = await OpenDefaultsAsync(cancellationToken);
        Dictionary<Guid, OpenDefault> byProject = open.ToDictionary(row => row.ProjectId);
        Dictionary<Guid, Guid> byDepartment = open.Where(row => row.DepartmentId is not null).ToDictionary(row => row.DepartmentId!.Value, row => row.ProjectId);
        Guid? organization = open.FirstOrDefault(row => row.DepartmentId is null)?.ProjectId;
        IReadOnlyList<DepartmentNode> departments = await org.DepartmentsAsync(cancellationToken);
        Dictionary<Guid, Guid?> parents = departments.ToDictionary(department => department.Id, department => department.ParentDepartmentId);
        Dictionary<Guid, string> managers = (await employees.GetManyAsync(open.Select(row => row.ManagerEmployeeId).OfType<Guid>(), cancellationToken))
            .ToDictionary(person => person.Id, person => person.DisplayName);

        DefaultProjectRow Row(DepartmentNode? department)
        {
            Guid? departmentId = department?.Id;
            Guid? projectId = DefaultProjects.Resolve(departmentId, parents, byDepartment, organization);
            OpenDefault? project = projectId is { } id ? byProject.GetValueOrDefault(id) : null;
            return new DefaultProjectRow(
                departmentId, department?.Name ?? "Whole organisation", department?.Code, department?.HasDefaultProject ?? true,
                project?.ProjectId, project?.Code, project?.Name, project is not null && project.DepartmentId != departmentId, project?.ManagerEmployeeId,
                project?.ManagerEmployeeId is { } manager ? managers.GetValueOrDefault(manager) : null);
        }

        return [Row(null), .. departments.Where(department => department.IsActive && department.ParentDepartmentId is null).Select(Row)];
    }

    /// <summary>
    /// Brings default projects in line with what each department is set to have. The organisation gets
    /// one if it never had one. An open department set to have one gets it: its closed one reopened, else
    /// a new one. A department set not to have one, and any function, has its open project closed; time
    /// already booked stays on it, and its people book up the tree from then on. Safe to run any number
    /// of times: on every department change, from Project settings and overnight.
    /// </summary>
    public async Task<DefaultProjectSync> EnsureAllAsync(CancellationToken cancellationToken = default)
    {
        var existing = await dbContext.Projects.IgnoreQueryFilters([QueryFilters.SoftDelete])
            .Select(project => new { project.Code, project.Type, project.DepartmentId })
            .ToListAsync(cancellationToken);
        HashSet<string> taken = [.. existing.Select(project => project.Code)];
        List<ProjectEntity> defaults = await dbContext.Projects.Where(project => project.Type == ProjectType.DepartmentDefault).ToListAsync(cancellationToken);
        DateOnly today = await clock.TodayAsync(cancellationToken);
        DateTime now = timeProvider.GetUtcNow().UtcDateTime;
        int created = 0, reopened = 0, closed = 0;

        if (!existing.Any(project => project.Type == ProjectType.DepartmentDefault && project.DepartmentId is null))
        {
            string code = taken.Contains(DefaultProjects.OrganizationCode) ? DefaultProjects.CodeFor(DefaultProjects.OrganizationCode, taken) : DefaultProjects.OrganizationCode;
            taken.Add(code);
            Create(code, DefaultProjects.OrganizationName, null, null, today);
            created++;
        }

        foreach (DepartmentNode department in (await org.DepartmentsAsync(cancellationToken)).Where(department => department.IsActive))
        {
            List<ProjectEntity> own = [.. defaults.Where(project => project.DepartmentId == department.Id).OrderByDescending(project => project.CreatedDate)];
            ProjectEntity? open = own.FirstOrDefault(project => project.IsOpen);
            bool wanted = department.HasDefaultProject && department.ParentDepartmentId is null;

            if (wanted && open is null)
            {
                if (own.FirstOrDefault() is { } previous)
                {
                    SetStatus(previous, ProjectStatus.Active, $"{department.Name} has a default project again", today, now);
                    reopened++;
                }
                else
                {
                    string code = DefaultProjects.CodeFor(department.Code, taken);
                    taken.Add(code);
                    Create(code, DefaultProjects.NameFor(department.Name), department.Id, await org.GetDepartmentHeadAsync(department.Id, cancellationToken), today);
                    created++;
                }
            }
            else if (!wanted && open is not null)
            {
                SetStatus(open, ProjectStatus.Completed, $"{department.Name} no longer has a default project of its own", today, now);
                closed++;
            }
        }

        if (created + reopened + closed > 0)
        {
            await dbContext.SaveChangesAsync(cancellationToken);
        }

        return new DefaultProjectSync(created, reopened, closed);
    }

    private void SetStatus(ProjectEntity project, ProjectStatus status, string reason, DateOnly today, DateTime now)
    {
        ProjectStatus previous = project.SetStatus(status, today);
        dbContext.ProjectStatusHistory.Add(ProjectStatusHistory.Record(project.Id, "Status", previous.ToString(), status.ToString(), reason, null, now));
    }

    private void Create(string code, string name, Guid? departmentId, Guid? managerEmployeeId, DateOnly today)
    {
        var project = ProjectEntity.Create(
            code,
            new ProjectProfile(
                name, ProjectType.DepartmentDefault, null, null, null, null, departmentId, managerEmployeeId, null, null, new DateOnly(today.Year, 1, 1), DefaultProjects.OpenEnded,
                null, WorkPriority.Medium, ProjectBillingType.NonBillable, "INR", null, null, null, "Time that belongs to no other project: meetings, administration, learning and time between projects.",
                null, null, Confidentiality.Internal, DeliveryMethodology.Agile),
            ProjectStage.Execution);
        dbContext.Projects.Add(project);

        DateTime now = timeProvider.GetUtcNow().UtcDateTime;
        int order = 0;
        BoardColumn? todo = null;
        foreach ((string column, ColumnCategory category) in BoardColumn.Defaults)
        {
            BoardColumn added = BoardColumn.Create(project.Id, column, category, order++, null);
            dbContext.BoardColumns.Add(added);
            todo ??= category == ColumnCategory.Todo ? added : null;
        }

        double rank = 0;
        ProjectTask Add(TaskType type, Guid? parentId, string title)
        {
            ProjectTask task = ProjectTask.Create(
                project.Id, project.NextTaskNumber(), project.Code,
                new TaskDetails(type, parentId, null, null, null, title, null, null, WorkPriority.Medium, null, null, null, null, null, 0, Billable: false, OpenToTeam: true),
                todo!, rank += 1000, null, now);
            dbContext.ProjectTasks.Add(task);
            return task;
        }

        foreach (DefaultActivity activity in DefaultProjects.Activities)
        {
            Guid epic = Add(TaskType.Epic, null, activity.Name).Id;
            foreach (string task in activity.Tasks)
            {
                Add(TaskType.Task, epic, task);
            }
        }
    }

    private Task<List<OpenDefault>> OpenDefaultsAsync(CancellationToken cancellationToken)
        => dbContext.Projects.AsNoTracking()
            .Where(project => project.Type == ProjectType.DepartmentDefault && (project.Status == ProjectStatus.Active || project.Status == ProjectStatus.OnHold))
            .Select(project => new OpenDefault(project.Id, project.Code, project.Name, project.DepartmentId, project.ProjectManagerEmployeeId))
            .ToListAsync(cancellationToken);

    private sealed record OpenDefault(Guid ProjectId, string Code, string Name, Guid? DepartmentId, Guid? ManagerEmployeeId);
}
