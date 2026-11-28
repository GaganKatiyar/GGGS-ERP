using Gggs.Data;
using Gggs.Modules.ProjectFinancials.Contracts;
using Gggs.Modules.ProjectFinancials.Domain;
using Gggs.Modules.ProjectFinancials.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace Gggs.Modules.ProjectFinancials.Application;

/// <summary>A booking's commercials on its project: contract value and billing milestone amounts, added to what is there.</summary>
internal sealed class ProjectFinanceSetup(AppDbContext dbContext) : IProjectFinanceSetup
{
    public async Task AddCommercialsAsync(Guid projectId, decimal contractValue, IReadOnlyDictionary<Guid, decimal> milestoneAmounts, string? poNumber, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(milestoneAmounts);
        ProjectFinanceProfile? profile = await dbContext.ProjectFinanceProfiles.FirstOrDefaultAsync(row => row.ProjectId == projectId, cancellationToken);
        if (profile is null)
        {
            profile = ProjectFinanceProfile.For(projectId);
            dbContext.ProjectFinanceProfiles.Add(profile);
        }

        var amounts = new Dictionary<Guid, decimal>(profile.MilestoneAmounts);
        foreach ((Guid milestoneId, decimal amount) in milestoneAmounts)
        {
            amounts[milestoneId] = amount;
        }

        var terms = new CommercialTerms(
            profile.NotToExceed, string.IsNullOrWhiteSpace(poNumber) ? profile.PoNumber : poNumber, profile.PoValue, profile.IncludedHoursPerMonth,
            profile.RolloverPercent, profile.OverageRate, profile.UnitName, profile.UnitPrice, profile.TargetUnits);
        profile.Update((profile.ContractValue ?? 0m) + contractValue, profile.RetainerMonthlyFee, amounts, terms);
        await dbContext.SaveChangesAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<InvoiceFact>> InvoicesAsync(IEnumerable<Guid> projectIds, CancellationToken cancellationToken = default)
    {
        List<Guid> ids = [.. projectIds.Distinct()];
        if (ids.Count == 0)
        {
            return [];
        }

        return await dbContext.ProjectInvoices.AsNoTracking()
            .Where(invoice => ids.Contains(invoice.ProjectId) && (invoice.Status == InvoiceStatus.Sent || invoice.Status == InvoiceStatus.Paid))
            .Select(invoice => new InvoiceFact(invoice.ProjectId, invoice.MilestoneId, invoice.InvoiceDate, invoice.PeriodFrom, invoice.Amount, invoice.Number, invoice.Status == InvoiceStatus.Paid, invoice.PaidOn))
            .ToListAsync(cancellationToken);
    }
}
