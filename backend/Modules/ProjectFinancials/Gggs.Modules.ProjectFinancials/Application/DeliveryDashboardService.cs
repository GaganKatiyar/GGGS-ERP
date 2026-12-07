using Gggs.BuildingBlocks.Installation;
using Gggs.BuildingBlocks.Security;
using Gggs.Modules.Client.Contracts;
using Gggs.Modules.Employee.Contracts;
using Gggs.Modules.Project.Contracts;

namespace Gggs.Modules.ProjectFinancials.Application;

/// <summary>One project on the delivery dashboard: who runs it, the people on it, money and margin.</summary>
public sealed record DeliveryProjectRow(
    Guid ProjectId,
    string Code,
    string Name,
    Guid? CustomerId,
    string? CustomerName,
    string BillingType,
    string Status,
    string Currency,
    DateOnly StartDate,
    DateOnly EndDate,
    Guid? ProjectManagerEmployeeId,
    string? ProjectManagerName,
    int People,
    decimal AllocatedFte,
    decimal BilledFte,
    decimal ContractValue,
    decimal Billed,
    decimal Unbilled,
    decimal? MarginPercent,
    string? Health);

public sealed record DeliveryDashboard(IReadOnlyList<DeliveryProjectRow> Projects, int Customers, int BodyCount, decimal AllocatedFte, decimal BilledFte);

/// <summary>
/// The delivery dashboard: every project the caller sees, grouped by customer in the screen, with its managers,
/// allocation (FTE = allocation share of each active team member) and the margin.
/// </summary>
internal sealed class DeliveryDashboardService(
    FinanceService finance,
    IProjectDirectory projects,
    IProjectPermissions projectPermissions,
    IClientDirectory clients,
    IEmployeeDirectory employees,
    IOrganisationClock clock)
{
    public async Task<DeliveryDashboard> GetAsync(CancellationToken cancellationToken)
    {
        DateOnly today = await clock.TodayAsync(cancellationToken);

        PortfolioFinance portfolio = await finance.PortfolioAsync(cancellationToken);
        Dictionary<Guid, ProjectFinanceRow> money = portfolio.Projects.ToDictionary(row => row.ProjectId);
        IReadOnlyCollection<Guid>? visible = await projectPermissions.VisibleIdsAsync(Permissions.Project.FinancialsView, cancellationToken);
        List<ProjectFinancialFacts> facts = [.. (await projects.FinancialFactsAsync(visible, cancellationToken)).Where(fact => fact.Status != "Cancelled" && money.ContainsKey(fact.Id))];
        IReadOnlyDictionary<Guid, ClientSummary> customers = await clients.GetManyAsync(facts.Select(fact => fact.ClientId).OfType<Guid>().Distinct(), cancellationToken);

        List<Guid> managerIds = [.. facts.Select(fact => fact.ProjectManagerEmployeeId).OfType<Guid>().Distinct()];
        Dictionary<Guid, string> names = managerIds.Count == 0 ? [] : (await employees.GetManyAsync(managerIds, cancellationToken)).ToDictionary(person => person.Id, person => person.DisplayName);

        bool Active(ProjectAllocation seat) => seat.IsActive && seat.StartDate <= today && (seat.EndDate is null || seat.EndDate >= today);
        List<DeliveryProjectRow> rows = [.. facts.Select(fact =>
        {
            ProjectFinanceRow row = money[fact.Id];
            List<ProjectAllocation> team = [.. fact.Team.Where(Active)];
            return new DeliveryProjectRow(
                fact.Id, fact.Code, fact.Name, fact.ClientId, fact.ClientId is { } client ? customers.GetValueOrDefault(client)?.Name : null, fact.BillingType, fact.Status, fact.Currency,
                fact.StartDate, fact.EndDate, fact.ProjectManagerEmployeeId, fact.ProjectManagerEmployeeId is { } pm ? names.GetValueOrDefault(pm) : null,
                team.Select(seat => seat.EmployeeId).Distinct().Count(),
                Math.Round(team.Sum(seat => seat.AllocationPercent) / 100m, 2),
                Math.Round(team.Where(seat => seat.Billable).Sum(seat => seat.AllocationPercent) / 100m, 2),
                row.ContractValue, row.Billed, row.Unbilled, row.MarginPercent, fact.HealthStatus);
        })];

        HashSet<Guid> people = [.. facts.SelectMany(fact => fact.Team.Where(Active)).Select(seat => seat.EmployeeId)];
        return new DeliveryDashboard(
            [.. rows.OrderBy(row => row.CustomerName ?? "~", StringComparer.CurrentCulture).ThenBy(row => row.Name, StringComparer.CurrentCulture)],
            rows.Select(row => row.CustomerId).OfType<Guid>().Distinct().Count(),
            people.Count,
            rows.Sum(row => row.AllocatedFte),
            rows.Sum(row => row.BilledFte));
    }
}
