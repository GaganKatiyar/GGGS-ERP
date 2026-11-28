namespace Gggs.Modules.ProjectFinancials.Contracts;

/// <summary>An invoice that went out (sent or paid), as the sales totals and billing milestones count it.</summary>
public sealed record InvoiceFact(Guid ProjectId, Guid? MilestoneId, DateOnly InvoiceDate, DateOnly? PeriodFrom, decimal Amount, string? Number = null, bool Paid = false, DateOnly? PaidOn = null);

/// <summary>
/// Setting a project's commercial plan from another module (sales booking approval): what the
/// contract is worth, what each billing milestone invoices, and the purchase order.
/// Runs inside the caller's transaction.
/// </summary>
public interface IProjectFinanceSetup
{
    /// <summary>
    /// Adds <paramref name="contractValue"/> to the project's contract value and merges the milestone
    /// amounts (keyed by project milestone id) into its plan, so a later booking extends an earlier one.
    /// </summary>
    Task AddCommercialsAsync(Guid projectId, decimal contractValue, IReadOnlyDictionary<Guid, decimal> milestoneAmounts, string? poNumber, CancellationToken cancellationToken = default);

    /// <summary>Sent and paid invoices of the projects (amounts before tax, in the project currency).</summary>
    Task<IReadOnlyList<InvoiceFact>> InvoicesAsync(IEnumerable<Guid> projectIds, CancellationToken cancellationToken = default);
}
