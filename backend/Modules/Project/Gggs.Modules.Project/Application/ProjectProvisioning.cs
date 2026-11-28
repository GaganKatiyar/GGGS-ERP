using Gggs.BuildingBlocks.Domain.Exceptions;
using Gggs.Data;
using Gggs.Modules.Project.Contracts;
using Gggs.Modules.Project.Domain;
using Gggs.Modules.Project.Infrastructure;
using Microsoft.EntityFrameworkCore;
using ProjectEntity = Gggs.Modules.Project.Domain.Project;

namespace Gggs.Modules.Project.Application;

/// <summary>
/// Customer projects created and extended by an approved sales booking: the same validation as the
/// project form (code, client, units, people, lists), then billable milestones for the booking's billing plan.
/// </summary>
internal sealed class ProjectProvisioning(ProjectService projects, AppDbContext dbContext) : IProjectProvisioning
{
    public async Task<ProvisionedProject> CreateAsync(NewCustomerProject project, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(project);
        bool fixedPrice = project.BillingModel == "FixedPrice";
        ProjectTeam team = project.Team;
        var request = new ProjectRequest(
            project.Code ?? string.Empty,
            project.Name,
            fixedPrice ? ProjectType.FixedPrice : ProjectType.TimeAndMaterial,
            project.CategoryCode,
            project.ClientId,
            ContractId: null,
            project.BusinessUnitId,
            project.DepartmentId,
            team.ProjectManagerEmployeeId,
            team.DeliveryManagerEmployeeId,
            team.AccountManagerEmployeeId,
            project.StartDate,
            project.EndDate,
            PlannedEndDate: null,
            WorkPriority.Medium,
            fixedPrice ? ProjectBillingType.FixedPrice : ProjectBillingType.TimeAndMaterial,
            project.Currency,
            project.Budget,
            RevenueTarget: project.Budget,
            CostBudget: null,
            project.Description,
            LocationId: null,
            WorkModeCode: null,
            Confidentiality.Internal,
            DeliveryMethodology.Agile,
            ProjectStage.Planning,
            TemplateId: null,
            new ProjectClassification(
                project.TechStackCodes, project.SubTechStackCodes, project.OfferingCodes, project.ServiceTypeCode, AlignmentCodes: null,
                team.ProgramManagerEmployeeId, team.OnsiteManagerEmployeeId, team.ProjectLeadEmployeeId));

        ProjectEntity created = await projects.ProvisionAsync(request, cancellationToken);
        return new ProvisionedProject(created.Id, created.Code, created.Name);
    }

    public Task SetTeamAsync(Guid projectId, ProjectTeam team, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(team);
        return projects.SetTeamAsync(
            projectId, team.ProjectManagerEmployeeId, team.DeliveryManagerEmployeeId, team.AccountManagerEmployeeId,
            team.ProgramManagerEmployeeId, team.OnsiteManagerEmployeeId, team.ProjectLeadEmployeeId, cancellationToken);
    }

    public async Task<IReadOnlyList<Guid>> AddBillingMilestonesAsync(Guid projectId, IReadOnlyList<NewBillingMilestone> milestones, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(milestones);
        ProjectEntity project = await dbContext.Projects.AsNoTracking().FirstOrDefaultAsync(row => row.Id == projectId, cancellationToken)
            ?? throw new NotFoundException("Project", projectId);
        List<ProjectMilestone> added = [];
        foreach (NewBillingMilestone milestone in milestones)
        {
            if (string.IsNullOrWhiteSpace(milestone.Name))
            {
                throw new DomainRuleException("PROJECT_MILESTONE_NAME", "Every billing milestone needs a description.");
            }

            var row = ProjectMilestone.Create(projectId, new MilestonePlan(
                milestone.Name.Trim().Length > 200 ? milestone.Name.Trim()[..200] : milestone.Name.Trim(),
                "Billing milestone from the sales booking.",
                milestone.DueDate,
                project.ProjectManagerEmployeeId,
                PhaseId: null,
                MilestoneStatus.Planned,
                PercentComplete: 0,
                IsBillable: true));
            dbContext.ProjectMilestones.Add(row);
            added.Add(row);
        }

        await dbContext.SaveChangesAsync(cancellationToken);
        return [.. added.Select(row => row.Id)];
    }

    public async Task<IReadOnlyList<CustomerProjectOption>> OpenForClientAsync(Guid clientId, CancellationToken cancellationToken = default)
        => await dbContext.Projects.AsNoTracking()
            .Where(project => project.ClientId == clientId && (project.Status == ProjectStatus.Active || project.Status == ProjectStatus.OnHold))
            .OrderBy(project => project.Name)
            .Select(project => new CustomerProjectOption(
                project.Id, project.Code, project.Name,
                project.BillingType == ProjectBillingType.FixedPrice ? "FixedPrice" : "TimeAndMaterial",
                project.Currency,
                new ProjectTeam(project.ProjectManagerEmployeeId, project.DeliveryManagerEmployeeId, project.AccountManagerEmployeeId,
                    project.ProgramManagerEmployeeId, project.OnsiteManagerEmployeeId, project.ProjectLeadEmployeeId)))
            .ToListAsync(cancellationToken);

    public Task<string> NextCodeAsync(CancellationToken cancellationToken = default) => projects.SuggestCodeAsync(cancellationToken);

    public Task<bool> CodeInUseAsync(string code, CancellationToken cancellationToken = default)
    {
        string normalized = ProjectEntity.NormalizeCode(code ?? string.Empty);
        return dbContext.Projects.IgnoreQueryFilters([Gggs.BuildingBlocks.Persistence.QueryFilters.SoftDelete]).AnyAsync(project => project.Code == normalized, cancellationToken);
    }
}
