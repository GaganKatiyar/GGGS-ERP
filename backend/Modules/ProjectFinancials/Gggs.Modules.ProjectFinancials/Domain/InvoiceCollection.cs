using Gggs.BuildingBlocks.Domain.Abstractions;
using Gggs.BuildingBlocks.Domain.Exceptions;
using Gggs.BuildingBlocks.Domain.Primitives;

namespace Gggs.Modules.ProjectFinancials.Domain;

/// <summary>
/// Money received against an invoice. TDS the customer deducted and bank charges taken on the way count as paid too:
/// together they settle <see cref="Applied"/> of the invoice. The rupees that reached the bank are kept for the exchange gain or loss.
/// </summary>
public sealed class InvoicePayment : AuditedAggregateRoot
{
    private InvoicePayment()
    {
        Mode = null!;
    }

    public Guid InvoiceId { get; private set; }

    public Guid ProjectId { get; private set; }

    public DateOnly ReceivedOn { get; private set; }

    public string Mode { get; private set; }

    /// <summary>What the customer paid, in the invoice's currency.</summary>
    public decimal Amount { get; private set; }

    public decimal Tds { get; private set; }

    public decimal BankCharges { get; private set; }

    /// <summary>Rupees credited to the bank, for an invoice in another currency.</summary>
    public decimal? InrCredited { get; private set; }

    public string? Reference { get; private set; }

    public string? Note { get; private set; }

    public Guid? RecordedByEmployeeId { get; private set; }

    public decimal Applied => Amount + Tds + BankCharges;

    public static InvoicePayment Record(ProjectInvoice invoice, PaymentDetails details, Guid? recordedBy)
    {
        ArgumentNullException.ThrowIfNull(invoice);
        ArgumentNullException.ThrowIfNull(details);
        if (details.Amount < 0 || details.Tds < 0 || details.BankCharges < 0 || details.InrCredited < 0)
        {
            throw new DomainRuleException("PAYMENT_AMOUNT", "Amounts on a payment cannot be negative.");
        }

        if (details.Amount + details.Tds + details.BankCharges <= 0)
        {
            throw new DomainRuleException("PAYMENT_AMOUNT", "Enter what was received.");
        }

        return new InvoicePayment
        {
            InvoiceId = invoice.Id,
            ProjectId = invoice.ProjectId,
            ReceivedOn = details.ReceivedOn,
            Mode = Guard.MaxLength(string.IsNullOrWhiteSpace(details.Mode) ? "Wire transfer" : details.Mode.Trim(), 40),
            Amount = Math.Round(details.Amount, 2),
            Tds = Math.Round(details.Tds, 2),
            BankCharges = Math.Round(details.BankCharges, 2),
            InrCredited = details.InrCredited is { } inr ? Math.Round(inr, 2) : null,
            Reference = string.IsNullOrWhiteSpace(details.Reference) ? null : Guard.MaxLength(details.Reference.Trim(), 100),
            Note = string.IsNullOrWhiteSpace(details.Note) ? null : Guard.MaxLength(details.Note.Trim(), 500),
            RecordedByEmployeeId = recordedBy,
        };
    }
}

public sealed record PaymentDetails(DateOnly ReceivedOn, string? Mode, decimal Amount, decimal Tds, decimal BankCharges, decimal? InrCredited, string? Reference, string? Note);

/// <summary>Part of an invoice that will not be collected - bank charges, a small or agreed short balance, a bad debt.</summary>
public sealed class InvoiceWriteOff : AuditedAggregateRoot
{
    private InvoiceWriteOff()
    {
        Reason = null!;
    }

    public Guid InvoiceId { get; private set; }

    public Guid ProjectId { get; private set; }

    public DateOnly On { get; private set; }

    public decimal Amount { get; private set; }

    public string Reason { get; private set; }

    public string? Note { get; private set; }

    public Guid? WrittenOffByEmployeeId { get; private set; }

    public static InvoiceWriteOff Record(ProjectInvoice invoice, DateOnly on, decimal amount, string reason, string? note, Guid? by)
    {
        ArgumentNullException.ThrowIfNull(invoice);
        return new InvoiceWriteOff
        {
            InvoiceId = invoice.Id,
            ProjectId = invoice.ProjectId,
            On = on,
            Amount = Math.Round(amount, 2),
            Reason = Guard.MaxLength(Guard.NotNullOrWhiteSpace(reason).Trim(), 200),
            Note = string.IsNullOrWhiteSpace(note) ? null : Guard.MaxLength(note.Trim(), 1000),
            WrittenOffByEmployeeId = by,
        };
    }
}

/// <summary>How a dispute ended.</summary>
public enum DisputeOutcome
{
    /// <summary>The customer accepted the invoice as it is.</summary>
    Accepted = 1,

    /// <summary>A credit note took back part of it.</summary>
    CreditNote = 2,

    /// <summary>Part of it was written off.</summary>
    WriteOff = 3,

    /// <summary>The invoice was cancelled, for a corrected one from the billing queue.</summary>
    Reissue = 4,
}

/// <summary>The customer questioning an invoice. While it is open, reminders stop and past-due days do not count.</summary>
public sealed class InvoiceDispute : AuditedAggregateRoot
{
    private InvoiceDispute()
    {
        Reason = null!;
    }

    public Guid InvoiceId { get; private set; }

    public Guid ProjectId { get; private set; }

    public DateOnly RaisedOn { get; private set; }

    public string Reason { get; private set; }

    public decimal Amount { get; private set; }

    public Guid? OwnerEmployeeId { get; private set; }

    public string? Note { get; private set; }

    public DateOnly? ResolvedOn { get; private set; }

    public DisputeOutcome? Outcome { get; private set; }

    public decimal? ResolvedAmount { get; private set; }

    public string? ResolutionNote { get; private set; }

    public bool IsOpen => ResolvedOn is null;

    public static InvoiceDispute Raise(ProjectInvoice invoice, DateOnly on, string reason, decimal amount, Guid? owner, string? note)
    {
        ArgumentNullException.ThrowIfNull(invoice);
        if (amount <= 0)
        {
            throw new DomainRuleException("DISPUTE_AMOUNT", "Say how much of the invoice is in question.");
        }

        return new InvoiceDispute
        {
            InvoiceId = invoice.Id,
            ProjectId = invoice.ProjectId,
            RaisedOn = on,
            Reason = Guard.MaxLength(Guard.NotNullOrWhiteSpace(reason).Trim(), 200),
            Amount = Math.Round(amount, 2),
            OwnerEmployeeId = owner,
            Note = string.IsNullOrWhiteSpace(note) ? null : Guard.MaxLength(note.Trim(), 1000),
        };
    }

    public void Resolve(DateOnly on, DisputeOutcome outcome, decimal? amount, string note)
    {
        if (!IsOpen)
        {
            throw new DomainRuleException("DISPUTE_STATE", "This dispute is already resolved.");
        }

        ResolvedOn = on;
        Outcome = outcome;
        ResolvedAmount = amount is { } value ? Math.Round(value, 2) : null;
        ResolutionNote = Guard.MaxLength(Guard.NotNullOrWhiteSpace(note).Trim(), 1000);
    }
}
