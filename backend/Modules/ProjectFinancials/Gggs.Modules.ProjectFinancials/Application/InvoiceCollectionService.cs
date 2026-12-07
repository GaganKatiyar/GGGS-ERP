using System.Globalization;
using Gggs.BuildingBlocks.Application;
using Gggs.BuildingBlocks.Domain.Exceptions;
using Gggs.BuildingBlocks.Installation;
using Gggs.BuildingBlocks.Security;
using Gggs.Data;
using Gggs.Modules.Client.Contracts;
using Gggs.Modules.Employee.Contracts;
using Gggs.Modules.Notification.Contracts;
using Gggs.Modules.Project.Contracts;
using Gggs.Modules.ProjectFinancials.Domain;
using Gggs.Modules.ProjectFinancials.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace Gggs.Modules.ProjectFinancials.Application;

public sealed record PaymentBody(DateOnly ReceivedOn, string? Mode, decimal Amount, decimal Tds, decimal BankCharges, decimal? InrCredited, string? Reference, string? Note);

public sealed record WriteOffBody(decimal Amount, string Reason, string? Note);

public sealed record DisputeBody(string Reason, decimal Amount, Guid? OwnerEmployeeId, string? Note);

public sealed record ResolveDisputeBody(DisputeOutcome Outcome, decimal? Amount, string Note);

public sealed record PaymentItem(Guid Id, DateOnly ReceivedOn, string Mode, decimal Amount, decimal Tds, decimal BankCharges, decimal Applied, decimal? InrCredited, string? Reference, string? Note, string? RecordedBy);

public sealed record WriteOffItem(Guid Id, DateOnly On, decimal Amount, string Reason, string? Note, string? By);

public sealed record DisputeItem(
    Guid Id, DateOnly RaisedOn, string Reason, decimal Amount, Guid? OwnerEmployeeId, string? OwnerName, string? Note,
    DateOnly? ResolvedOn, DisputeOutcome? Outcome, decimal? ResolvedAmount, string? ResolutionNote);

/// <summary>Collecting an invoice: what came in, what was written off, any dispute, and what is still outstanding.</summary>
public sealed record InvoiceCollectionView(
    Guid InvoiceId,
    string Number,
    string Currency,
    InvoiceStatus Status,
    DateOnly InvoiceDate,
    DateOnly? DueDate,
    decimal Total,
    decimal Credited,
    decimal Received,
    decimal WrittenOff,
    decimal Outstanding,
    bool Disputed,
    Guid? DefaultOwnerEmployeeId,
    IReadOnlyList<PaymentItem> Payments,
    IReadOnlyList<WriteOffItem> WriteOffs,
    IReadOnlyList<DisputeItem> Disputes,
    bool CanManage);

/// <summary>
/// Accounts collecting a sent invoice: payments as they arrive (part or all, with TDS and bank charges), write-offs of
/// what will not come, and disputes, which pause collection until resolved. The project manager, account manager and
/// dispute owner are told of each.
/// </summary>
internal sealed class InvoiceCollectionService(
    AppDbContext dbContext,
    FinanceService finance,
    BillingService billing,
    IProjectDirectory projects,
    IProjectPermissions projectPermissions,
    ICustomerBilling customerBilling,
    IEmployeeDirectory employees,
    INotifier notifier,
    ICurrentUser currentUser,
    IOrganisationClock clock)
{
    public async Task<InvoiceCollectionView> CollectionAsync(Guid invoiceId, CancellationToken cancellationToken)
    {
        ProjectInvoice invoice = await InvoiceAsync(invoiceId, cancellationToken);
        await EnsureAsync(invoice.ProjectId, Permissions.Project.FinancialsView, cancellationToken);
        return await ViewAsync(invoice, cancellationToken);
    }

    public async Task<InvoiceCollectionView> RecordPaymentAsync(Guid invoiceId, PaymentBody body, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(body);
        ProjectInvoice invoice = await InvoiceAsync(invoiceId, cancellationToken);
        await EnsureAsync(invoice.ProjectId, Permissions.Project.FinancialsManage, cancellationToken);
        DateOnly today = await clock.TodayAsync(cancellationToken);
        if (body.ReceivedOn > today)
        {
            throw new DomainRuleException("PAYMENT_DATE", "A payment cannot be recorded for a future date.");
        }

        InvoicePayment payment = InvoicePayment.Record(invoice, new PaymentDetails(body.ReceivedOn, body.Mode, body.Amount, body.Tds, body.BankCharges, body.InrCredited, body.Reference, body.Note), currentUser.EmployeeId);
        invoice.ApplyPayment(payment.Applied, body.ReceivedOn);
        dbContext.InvoicePayments.Add(payment);
        string currency = await CurrencyAsync(invoice, cancellationToken);
        await NotifyAsync(invoice, invoice.Status == InvoiceStatus.Paid ? "payment received in full" : "a part payment was received",
            $"{Money(payment.Applied, currency)} settled (TDS {Money(payment.Tds, currency)}, bank charges {Money(payment.BankCharges, currency)}). Outstanding now {Money(Math.Max(0, invoice.Outstanding), currency)}.",
            null, cancellationToken);
        await dbContext.SaveChangesAsync(cancellationToken);
        return await ViewAsync(invoice, cancellationToken);
    }

    /// <summary>Written off at once, with no approval; the people on the invoice are told.</summary>
    public async Task<InvoiceCollectionView> WriteOffAsync(Guid invoiceId, WriteOffBody body, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(body);
        ProjectInvoice invoice = await InvoiceAsync(invoiceId, cancellationToken);
        await EnsureAsync(invoice.ProjectId, Permissions.Project.FinancialsManage, cancellationToken);
        if (invoice.IsDisputed)
        {
            throw new DomainRuleException("DISPUTE_STATE", "Resolve the dispute first; writing off part of it is one of the outcomes.");
        }

        DateOnly today = await clock.TodayAsync(cancellationToken);
        await WriteOffCoreAsync(invoice, body.Amount, body.Reason, body.Note, today, cancellationToken);
        await dbContext.SaveChangesAsync(cancellationToken);
        return await ViewAsync(invoice, cancellationToken);
    }

    public async Task<InvoiceCollectionView> RaiseDisputeAsync(Guid invoiceId, DisputeBody body, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(body);
        ProjectInvoice invoice = await InvoiceAsync(invoiceId, cancellationToken);
        await EnsureAsync(invoice.ProjectId, Permissions.Project.FinancialsManage, cancellationToken);
        if (body.Amount > invoice.Outstanding)
        {
            throw new DomainRuleException("DISPUTE_AMOUNT", $"Up to the {invoice.Outstanding:0.##} still outstanding can be disputed.");
        }

        DateOnly today = await clock.TodayAsync(cancellationToken);
        Guid? owner = body.OwnerEmployeeId ?? (await FactAsync(invoice.ProjectId, cancellationToken)).ProjectManagerEmployeeId;
        invoice.Dispute();
        InvoiceDispute dispute = InvoiceDispute.Raise(invoice, today, body.Reason, body.Amount, owner, body.Note);
        dbContext.InvoiceDisputes.Add(dispute);
        string currency = await CurrencyAsync(invoice, cancellationToken);
        await NotifyAsync(invoice, "the customer disputed it", $"{dispute.Reason}: {Money(dispute.Amount, currency)} in question. {dispute.Note} Reminders are paused until it is resolved.", owner, cancellationToken);
        await dbContext.SaveChangesAsync(cancellationToken);
        return await ViewAsync(invoice, cancellationToken);
    }

    public async Task<InvoiceCollectionView> ResolveDisputeAsync(Guid invoiceId, ResolveDisputeBody body, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(body);
        ProjectInvoice invoice = await InvoiceAsync(invoiceId, cancellationToken);
        await EnsureAsync(invoice.ProjectId, Permissions.Project.FinancialsManage, cancellationToken);
        InvoiceDispute dispute = await dbContext.InvoiceDisputes.Where(row => row.InvoiceId == invoiceId && row.ResolvedOn == null).OrderByDescending(row => row.RaisedOn).FirstOrDefaultAsync(cancellationToken)
            ?? throw new DomainRuleException("DISPUTE_STATE", "This invoice has no open dispute.");
        if (string.IsNullOrWhiteSpace(body.Note))
        {
            throw new DomainRuleException("DISPUTE_NOTE", "Say how the dispute was resolved.");
        }

        DateOnly today = await clock.TodayAsync(cancellationToken);
        string currency = await CurrencyAsync(invoice, cancellationToken);
        decimal? amount = null;
        invoice.EndDispute();
        switch (body.Outcome)
        {
            case DisputeOutcome.CreditNote:
                amount = RequireAmount(body.Amount, invoice);
                decimal rate = invoice.Amount > 0 ? invoice.TaxAmount / invoice.Amount : 0;
                decimal net = Math.Round(amount.Value / (1 + rate), 2);
                await billing.CreditAsync(invoice.ProjectId, invoice.Id, new CreditBody($"Dispute resolved: {dispute.Reason}", today, null, net, amount.Value - net), cancellationToken);
                invoice.SettleIfCleared(today);
                break;
            case DisputeOutcome.WriteOff:
                amount = RequireAmount(body.Amount, invoice);
                await WriteOffCoreAsync(invoice, amount.Value, $"Dispute resolved: {dispute.Reason}", body.Note, today, cancellationToken, notify: false);
                break;
            case DisputeOutcome.Reissue:
                if (invoice.ReceivedAmount > 0)
                {
                    throw new DomainRuleException("INVOICE_STATE", "Payments were received against this invoice; resolve with a credit note instead.");
                }

                dispute.Resolve(today, body.Outcome, null, body.Note);
                await dbContext.SaveChangesAsync(cancellationToken);
                await finance.CancelInvoiceAsync(invoice.ProjectId, invoice.Id, cancellationToken);
                await NotifyAsync(invoice, "the dispute was resolved", $"The invoice was cancelled for a corrected one; the approved billing is back in the billing queue. {body.Note}", dispute.OwnerEmployeeId, cancellationToken);
                await dbContext.SaveChangesAsync(cancellationToken);
                return await ViewAsync(invoice, cancellationToken);
            default:
                invoice.SettleIfCleared(today);
                break;
        }

        dispute.Resolve(today, body.Outcome, amount, body.Note);
        string outcome = body.Outcome switch
        {
            DisputeOutcome.CreditNote => $"a credit note for {Money(amount ?? 0, currency)}",
            DisputeOutcome.WriteOff => $"{Money(amount ?? 0, currency)} written off",
            _ => "accepted as invoiced",
        };
        await NotifyAsync(invoice, "the dispute was resolved", $"Resolved with {outcome}. {body.Note} Outstanding now {Money(Math.Max(0, invoice.Outstanding), currency)}.", dispute.OwnerEmployeeId, cancellationToken);
        await dbContext.SaveChangesAsync(cancellationToken);
        return await ViewAsync(invoice, cancellationToken);
    }

    private async Task WriteOffCoreAsync(ProjectInvoice invoice, decimal amount, string reason, string? note, DateOnly today, CancellationToken cancellationToken, bool notify = true)
    {
        invoice.WriteOff(amount, today);
        InvoiceWriteOff writeOff = InvoiceWriteOff.Record(invoice, today, amount, reason, note, currentUser.EmployeeId);
        dbContext.InvoiceWriteOffs.Add(writeOff);
        if (notify)
        {
            string currency = await CurrencyAsync(invoice, cancellationToken);
            await NotifyAsync(invoice, $"{Money(writeOff.Amount, currency)} was written off", $"{writeOff.Reason}. {writeOff.Note} Outstanding now {Money(Math.Max(0, invoice.Outstanding), currency)}.", null, cancellationToken);
        }
    }

    private static decimal RequireAmount(decimal? amount, ProjectInvoice invoice)
    {
        if (amount is not { } value || value <= 0 || Math.Round(value, 2) > invoice.Outstanding)
        {
            throw new DomainRuleException("DISPUTE_AMOUNT", $"Enter an amount up to the {invoice.Outstanding:0.##} outstanding.");
        }

        return Math.Round(value, 2);
    }

    private async Task NotifyAsync(ProjectInvoice invoice, string what, string details, Guid? owner, CancellationToken cancellationToken)
    {
        ProjectFinancialFacts fact = await FactAsync(invoice.ProjectId, cancellationToken);
        CustomerBillingParty? party = fact.ClientId is { } client ? await customerBilling.BillingPartyAsync(client, cancellationToken) : null;
        List<NotificationRecipient> people = [.. new[] { fact.ProjectManagerEmployeeId, party?.AccountManagerEmployeeId, owner }
            .OfType<Guid>().Distinct().Where(employee => employee != currentUser.EmployeeId).Select(employee => new NotificationRecipient(EmployeeId: employee))];
        if (people.Count == 0)
        {
            return;
        }

        await notifier.NotifyAsync(new NotificationRequest(
            NotificationTemplates.ProjectInvoiceCollection,
            people,
            new Dictionary<string, string>
            {
                ["invoiceNumber"] = invoice.Number,
                ["event"] = what,
                ["customer"] = party?.BillToName ?? fact.Name,
                ["projectCode"] = fact.Code,
                ["details"] = details.Trim(),
            },
            $"/invoicing/invoices/{invoice.Id}"), cancellationToken);
    }

    private async Task<InvoiceCollectionView> ViewAsync(ProjectInvoice invoice, CancellationToken cancellationToken)
    {
        List<InvoicePayment> payments = await dbContext.InvoicePayments.AsNoTracking().Where(row => row.InvoiceId == invoice.Id).OrderBy(row => row.ReceivedOn).ToListAsync(cancellationToken);
        List<InvoiceWriteOff> writeOffs = await dbContext.InvoiceWriteOffs.AsNoTracking().Where(row => row.InvoiceId == invoice.Id).OrderBy(row => row.On).ToListAsync(cancellationToken);
        List<InvoiceDispute> disputes = await dbContext.InvoiceDisputes.AsNoTracking().Where(row => row.InvoiceId == invoice.Id).OrderBy(row => row.RaisedOn).ToListAsync(cancellationToken);
        IEnumerable<Guid?> people = payments.Select(row => row.RecordedByEmployeeId).Concat(writeOffs.Select(row => row.WrittenOffByEmployeeId)).Concat(disputes.Select(row => row.OwnerEmployeeId));
        List<Guid> ids = [.. people.OfType<Guid>().Distinct()];
        Dictionary<Guid, string> names = ids.Count == 0 ? [] : (await employees.GetManyAsync(ids, cancellationToken)).ToDictionary(person => person.Id, person => person.DisplayName);
        ProjectFinancialFacts fact = await FactAsync(invoice.ProjectId, cancellationToken);
        string? Name(Guid? id) => id is { } value ? names.GetValueOrDefault(value) : null;

        return new InvoiceCollectionView(
            invoice.Id, invoice.Number, fact.Currency, invoice.Status, invoice.InvoiceDate, invoice.DueDate, invoice.Total, invoice.CreditedWithTax, invoice.ReceivedAmount, invoice.WrittenOffAmount,
            invoice.Outstanding, invoice.IsDisputed, fact.ProjectManagerEmployeeId,
            [.. payments.Select(row => new PaymentItem(row.Id, row.ReceivedOn, row.Mode, row.Amount, row.Tds, row.BankCharges, row.Applied, row.InrCredited, row.Reference, row.Note, Name(row.RecordedByEmployeeId)))],
            [.. writeOffs.Select(row => new WriteOffItem(row.Id, row.On, row.Amount, row.Reason, row.Note, Name(row.WrittenOffByEmployeeId)))],
            [.. disputes.Select(row => new DisputeItem(row.Id, row.RaisedOn, row.Reason, row.Amount, row.OwnerEmployeeId, Name(row.OwnerEmployeeId), row.Note, row.ResolvedOn, row.Outcome, row.ResolvedAmount, row.ResolutionNote))],
            await projectPermissions.CanAsync(invoice.ProjectId, Permissions.Project.FinancialsManage, cancellationToken));
    }

    private async Task<ProjectInvoice> InvoiceAsync(Guid invoiceId, CancellationToken cancellationToken)
        => await dbContext.ProjectInvoices.FirstOrDefaultAsync(row => row.Id == invoiceId, cancellationToken)
            ?? throw new NotFoundException(nameof(ProjectInvoice), invoiceId);

    private async Task<ProjectFinancialFacts> FactAsync(Guid projectId, CancellationToken cancellationToken)
        => await projects.FinancialFactsAsync([projectId], cancellationToken) is [var found, ..] ? found : throw new NotFoundException("Project", projectId);

    private async Task<string> CurrencyAsync(ProjectInvoice invoice, CancellationToken cancellationToken) => (await FactAsync(invoice.ProjectId, cancellationToken)).Currency;

    private static string Money(decimal amount, string currency) => $"{currency} {amount.ToString("N2", CultureInfo.InvariantCulture)}";

    private async Task EnsureAsync(Guid projectId, string permission, CancellationToken cancellationToken)
    {
        if (!await projectPermissions.CanAsync(projectId, permission, cancellationToken))
        {
            throw new NotFoundException(nameof(ProjectInvoice), projectId);
        }
    }
}
