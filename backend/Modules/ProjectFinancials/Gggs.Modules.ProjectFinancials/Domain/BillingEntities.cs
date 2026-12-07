using Gggs.BuildingBlocks.Domain.Abstractions;
using Gggs.BuildingBlocks.Domain.Exceptions;
using Gggs.BuildingBlocks.Domain.Primitives;

namespace Gggs.Modules.ProjectFinancials.Domain;

/// <summary>What an invoice line bills for.</summary>
public enum InvoiceLineKind
{
    Hours = 1,
    Milestone = 2,
    MonthlyFee = 3,
    Overage = 4,
    Seat = 5,
    Progress = 6,

    /// <summary>Money given back for SLA breaches, so its amount is negative.</summary>
    ServiceCredit = 7,

    /// <summary>Units of outcome the client has accepted.</summary>
    Outcome = 8,

    /// <summary>Added by accounts on the invoice: an expense, a discount, anything not from the plan.</summary>
    Other = 9,
}

/// <summary>Units of outcome the client accepted, at the price then in force. Accepted is what earns: delivered is not enough.</summary>
public sealed class ProjectOutcomeUnits : AuditedAggregateRoot
{
    private ProjectOutcomeUnits()
    {
        Reference = null!;
        AcceptedBy = null!;
    }

    public Guid ProjectId { get; private set; }

    public DateOnly AcceptedOn { get; private set; }

    public decimal Quantity { get; private set; }

    public decimal UnitPrice { get; private set; }

    /// <summary>What was accepted: "Release 4.2", "March tickets".</summary>
    public string Reference { get; private set; }

    public string AcceptedBy { get; private set; }

    public string? Evidence { get; private set; }

    public decimal Amount => Math.Round(Quantity * UnitPrice, 2);

    public static ProjectOutcomeUnits Accept(Guid projectId, DateOnly acceptedOn, decimal quantity, decimal unitPrice, string reference, string acceptedBy, string? evidence)
    {
        if (quantity <= 0 || unitPrice <= 0)
        {
            throw new DomainRuleException("OUTCOME_UNITS", "Record at least some units, at a price above zero.");
        }

        return new ProjectOutcomeUnits
        {
            ProjectId = Guard.NotEmpty(projectId),
            AcceptedOn = acceptedOn,
            Quantity = quantity,
            UnitPrice = unitPrice,
            Reference = Guard.MaxLength(Guard.NotNullOrWhiteSpace(reference).Trim(), 200),
            AcceptedBy = Guard.MaxLength(Guard.NotNullOrWhiteSpace(acceptedBy).Trim(), 200),
            Evidence = string.IsNullOrWhiteSpace(evidence) ? null : Guard.MaxLength(evidence.Trim(), 1000),
        };
    }
}

/// <summary>
/// One line of an invoice prepared from the work. <see cref="Month"/> and <see cref="ReferenceId"/> say what
/// it covers (a month's fee, a seat, a milestone), which is what stops the same thing being billed twice.
/// </summary>
public sealed class ProjectInvoiceLine : AuditedAggregateRoot
{
    private ProjectInvoiceLine()
    {
        Description = null!;
    }

    public Guid InvoiceId { get; private set; }

    public Guid ProjectId { get; private set; }

    public InvoiceLineKind Kind { get; private set; }

    public string Description { get; private set; }

    public decimal Quantity { get; private set; }

    public decimal Rate { get; private set; }

    public decimal Amount { get; private set; }

    public DateOnly? Month { get; private set; }

    /// <summary>The milestone, or the team seat, this line bills.</summary>
    public Guid? ReferenceId { get; private set; }

    public Guid? CreditNoteId { get; private set; }

    /// <summary>What the quantity counts, as printed: Man Hours, Man Months, Fixed.</summary>
    public string? Unit { get; private set; }

    public bool IsCredited => CreditNoteId is not null;

    public static ProjectInvoiceLine For(Guid invoiceId, Guid projectId, PlannedLine planned)
    {
        ArgumentNullException.ThrowIfNull(planned);
        return new ProjectInvoiceLine
        {
            InvoiceId = Guard.NotEmpty(invoiceId),
            ProjectId = Guard.NotEmpty(projectId),
            Kind = planned.Kind,
            Description = Guard.MaxLength(Guard.NotNullOrWhiteSpace(planned.Description).Trim(), 300),
            Quantity = planned.Quantity,
            Rate = planned.Rate,
            Amount = Math.Round(planned.Amount, 2),
            Month = planned.Month,
            ReferenceId = planned.ReferenceId,
            Unit = planned.Unit is null ? (planned.Kind == InvoiceLineKind.Hours ? "Man Hours" : null) : Guard.MaxLength(planned.Unit.Trim(), 40),
        };
    }

    /// <summary>Accounts' own line on a draft.</summary>
    public static ProjectInvoiceLine Added(Guid invoiceId, Guid projectId, string description, decimal quantity, string? unit, decimal rate)
    {
        var line = new ProjectInvoiceLine { InvoiceId = Guard.NotEmpty(invoiceId), ProjectId = Guard.NotEmpty(projectId), Kind = InvoiceLineKind.Other, Description = string.Empty };
        line.Change(description, quantity, unit, rate);
        return line;
    }

    /// <summary>Changed on a draft before it is generated: the amount follows quantity times rate.</summary>
    public void Change(string description, decimal quantity, string? unit, decimal rate)
    {
        if (quantity < 0)
        {
            throw new DomainRuleException("INVOICE_LINE", "A line's quantity cannot be negative.");
        }

        Description = Guard.MaxLength(Guard.NotNullOrWhiteSpace(description).Trim(), 300);
        Quantity = Math.Round(quantity, 2);
        Rate = Math.Round(rate, 2);
        Unit = string.IsNullOrWhiteSpace(unit) ? null : Guard.MaxLength(unit.Trim(), 40);
        Amount = Math.Round(Quantity * Rate, 2);
    }

    public void Credit(Guid creditNoteId) => CreditNoteId = Guard.NotEmpty(creditNoteId);
}

/// <summary>Takes back some or all of an invoice that has gone out. The accounting system keeps the tax position; this says what was reversed and why.</summary>
public sealed class ProjectCreditNote : AuditedAggregateRoot
{
    private ProjectCreditNote()
    {
        Number = null!;
        Reason = null!;
    }

    public Guid ProjectId { get; private set; }

    public Guid InvoiceId { get; private set; }

    public string Number { get; private set; }

    public DateOnly Date { get; private set; }

    public decimal Amount { get; private set; }

    public decimal TaxAmount { get; private set; }

    public string Reason { get; private set; }

    public static ProjectCreditNote Raise(ProjectInvoice invoice, string number, DateOnly date, decimal amount, decimal taxAmount, string reason)
    {
        ArgumentNullException.ThrowIfNull(invoice);
        return new ProjectCreditNote
        {
            ProjectId = invoice.ProjectId,
            InvoiceId = invoice.Id,
            Number = Guard.MaxLength(Guard.NotNullOrWhiteSpace(number).Trim(), 40),
            Date = date,
            Amount = Math.Round(amount, 2),
            TaxAmount = Math.Round(taxAmount, 2),
            Reason = Guard.MaxLength(Guard.NotNullOrWhiteSpace(reason).Trim(), 500),
        };
    }
}
