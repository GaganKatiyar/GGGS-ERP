using System.Text.Json;
using Gggs.BuildingBlocks.Domain.Abstractions;
using Gggs.BuildingBlocks.Domain.Exceptions;
using Gggs.BuildingBlocks.Domain.Primitives;
using Gggs.Modules.Project.Contracts;

namespace Gggs.Modules.ProjectFinancials.Domain;

/// <summary>Where a billing request is: with the approver, approved and waiting for an invoice, sent back, turned down, or invoiced.</summary>
public enum BillingRequestStatus
{
    PendingApproval = 1,
    Approved = 2,
    Returned = 3,
    Rejected = 4,
    Invoiced = 5,
}

/// <summary>
/// One line of what is raised for billing, and so of the invoice made from it. A time-and-material line is one
/// person's hours, as the project manager entered them, at one rate.
/// </summary>
public sealed record BillingRequestLine(
    InvoiceLineKind Kind,
    string Description,
    string? Role,
    Guid? EmployeeId,
    decimal Quantity,
    decimal Rate,
    decimal Amount,
    decimal? CustomerHours = null,
    decimal? BilledHours = null,
    decimal? AddedHours = null,
    string? Unit = null);

/// <summary>
/// A project manager saying a billing milestone (fixed price) or billing period (time and material) is ready to
/// invoice. The billing approver approves, returns or rejects it; accounts then invoice exactly what was approved.
/// One live request per milestone: a rejected one can be raised again as a new request.
/// </summary>
public sealed class BillingRequest : AuditedAggregateRoot
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private BillingRequest()
    {
        Title = null!;
        BillingType = null!;
        Currency = null!;
        LinesJson = "[]";
    }

    public Guid ProjectId { get; private set; }

    public Guid MilestoneId { get; private set; }

    /// <summary>The milestone's name, or the period's, as the invoice will describe it.</summary>
    public string Title { get; private set; }

    public string BillingType { get; private set; }

    public string Currency { get; private set; }

    public DateOnly? PeriodFrom { get; private set; }

    public DateOnly? PeriodTo { get; private set; }

    public decimal Amount { get; private set; }

    /// <summary>Hours billed, on time and material; null on fixed price.</summary>
    public decimal? Hours { get; private set; }

    public BillingRequestStatus Status { get; private set; }

    public Guid? RaisedByEmployeeId { get; private set; }

    public DateOnly RaisedOn { get; private set; }

    /// <summary>What the project manager wants accounts to know: a cost centre, a reference for the invoice.</summary>
    public string? Note { get; private set; }

    /// <summary>Why no customer-approved timesheet is attached, when none is.</summary>
    public string? NoDocumentReason { get; private set; }

    public Guid? DecidedByEmployeeId { get; private set; }

    public DateOnly? DecidedOn { get; private set; }

    public string? DecisionComment { get; private set; }

    public Guid? InvoiceId { get; private set; }

    public string LinesJson { get; private set; }

    public IReadOnlyList<BillingRequestLine> Lines => JsonSerializer.Deserialize<List<BillingRequestLine>>(LinesJson, Json) ?? [];

    /// <summary>Still in play: no other request may be raised for its milestone.</summary>
    public bool IsLive => Status != BillingRequestStatus.Rejected;

    public static BillingRequest Raise(
        Guid projectId, Guid milestoneId, string title, string billingType, string currency, DateOnly? periodFrom, DateOnly? periodTo,
        IReadOnlyList<BillingRequestLine> lines, Guid? raisedBy, DateOnly raisedOn, string? note, string? noDocumentReason = null)
    {
        var request = new BillingRequest
        {
            ProjectId = Guard.NotEmpty(projectId),
            MilestoneId = Guard.NotEmpty(milestoneId),
            Title = Guard.MaxLength(Guard.NotNullOrWhiteSpace(title).Trim(), 200),
            BillingType = Guard.MaxLength(Guard.NotNullOrWhiteSpace(billingType).Trim(), 40),
            Currency = Guard.MaxLength(Guard.NotNullOrWhiteSpace(currency).Trim().ToUpperInvariant(), 3),
            PeriodFrom = periodFrom,
            PeriodTo = periodTo,
        };
        request.Submit(lines, raisedBy, raisedOn, note, noDocumentReason);
        return request;
    }

    /// <summary>Raises it again after the approver sent it back, with what it now bills.</summary>
    public void Resubmit(IReadOnlyList<BillingRequestLine> lines, Guid? raisedBy, DateOnly raisedOn, string? note, string? noDocumentReason = null)
    {
        if (Status != BillingRequestStatus.Returned)
        {
            throw new DomainRuleException("BILLING_REQUEST_STATE", "Only a request sent back to you can be raised again.");
        }

        Submit(lines, raisedBy, raisedOn, note, noDocumentReason);
    }

    public void Approve(Guid? by, DateOnly on, string? comment)
    {
        EnsurePending();
        Decide(BillingRequestStatus.Approved, by, on, comment);
    }

    public void Return(Guid? by, DateOnly on, string? comment)
    {
        EnsurePending();
        Decide(BillingRequestStatus.Returned, by, on, Required(comment, "Say what needs to change."));
    }

    public void Reject(Guid? by, DateOnly on, string? comment)
    {
        EnsurePending();
        Decide(BillingRequestStatus.Rejected, by, on, Required(comment, "Say why it is rejected."));
    }

    public void Invoice(Guid invoiceId)
    {
        if (Status != BillingRequestStatus.Approved)
        {
            throw new DomainRuleException("BILLING_REQUEST_STATE", Status == BillingRequestStatus.Invoiced
                ? "This has already been invoiced."
                : "Only approved billing can be invoiced.");
        }

        InvoiceId = Guard.NotEmpty(invoiceId);
        Status = BillingRequestStatus.Invoiced;
    }

    /// <summary>Its invoice was cancelled: approved again, waiting for a new invoice.</summary>
    public void ReleaseInvoice()
    {
        if (Status == BillingRequestStatus.Invoiced)
        {
            InvoiceId = null;
            Status = BillingRequestStatus.Approved;
        }
    }

    private void Submit(IReadOnlyList<BillingRequestLine> lines, Guid? raisedBy, DateOnly raisedOn, string? note, string? noDocumentReason)
    {
        ArgumentNullException.ThrowIfNull(lines);
        if (lines.Count == 0 || lines.Sum(line => line.Amount) <= 0)
        {
            throw new DomainRuleException("BILLING_REQUEST_EMPTY", BillingType == "TimeAndMaterial"
                ? "Enter the hours to bill for at least one person."
                : "There is nothing to bill: this milestone has no amount.");
        }

        LinesJson = JsonSerializer.Serialize(lines, Json);
        Amount = Math.Round(lines.Sum(line => line.Amount), 2);
        Hours = BillingType == "TimeAndMaterial" ? lines.Sum(line => line.Quantity) : null;
        RaisedByEmployeeId = raisedBy;
        RaisedOn = raisedOn;
        Note = string.IsNullOrWhiteSpace(note) ? null : Guard.MaxLength(note.Trim(), 1000);
        NoDocumentReason = string.IsNullOrWhiteSpace(noDocumentReason) ? null : Guard.MaxLength(noDocumentReason.Trim(), 500);
        Status = BillingRequestStatus.PendingApproval;
        DecidedByEmployeeId = null;
        DecidedOn = null;
        DecisionComment = null;
    }

    private void Decide(BillingRequestStatus status, Guid? by, DateOnly on, string? comment)
    {
        Status = status;
        DecidedByEmployeeId = by;
        DecidedOn = on;
        DecisionComment = string.IsNullOrWhiteSpace(comment) ? null : Guard.MaxLength(comment.Trim(), 1000);
    }

    private static string Required(string? comment, string message)
        => string.IsNullOrWhiteSpace(comment) ? throw new DomainRuleException("BILLING_REQUEST_COMMENT", message) : comment;

    private void EnsurePending()
    {
        if (Status != BillingRequestStatus.PendingApproval)
        {
            throw new DomainRuleException("BILLING_REQUEST_STATE", "This request has already been decided.");
        }
    }
}

/// <summary>Someone billable on the project in a billing period, with their rate (per hour, or per unit when <paramref name="Unit"/> is set).</summary>
public sealed record PeriodPerson(
    Guid EmployeeId,
    string Role,
    int AllocationPercent,
    DateOnly OnFrom,
    DateOnly? OnTo,
    decimal? Rate,
    string? Unit = null);

/// <summary>Billing rules that need no database: which period a milestone bills, when it is ready, and who is billed for what.</summary>
public static class BillingRules
{
    public const string TimeAndMaterial = "TimeAndMaterial";

    /// <summary>Engagements billed through raised milestones: by milestone amount, or by the hours the project manager enters for each period.</summary>
    public static bool IsRaised(string billingType) => billingType is "FixedPrice" or "Milestone" or TimeAndMaterial;

    public static bool IsTimeBased(string billingType) => billingType == TimeAndMaterial;

    /// <summary>
    /// The days a billing milestone covers: from the day after the billing milestone before it (or the project's
    /// start) up to its own date. Cancelled milestones and ones that do not bill are skipped.
    /// </summary>
    public static (DateOnly From, DateOnly To) PeriodOf(IEnumerable<MilestoneFact> milestones, MilestoneFact milestone, DateOnly projectStart)
    {
        ArgumentNullException.ThrowIfNull(milestone);
        MilestoneFact? before = milestones
            .Where(other => other.IsBillable && other.Status != "Cancelled" && other.Id != milestone.Id
                && (other.PlannedDate < milestone.PlannedDate || (other.PlannedDate == milestone.PlannedDate && other.Id.CompareTo(milestone.Id) < 0)))
            .MaxBy(other => other.PlannedDate);
        DateOnly from = before is null ? projectStart : before.PlannedDate.AddDays(1);
        return (from > milestone.PlannedDate ? milestone.PlannedDate : from, milestone.PlannedDate);
    }

    /// <summary>
    /// Ready to raise: on time and material once its period has come to its last day; otherwise once delivered,
    /// and accepted by the client where the contract asks for that.
    /// </summary>
    public static bool IsReady(string billingType, MilestoneFact milestone, DateOnly periodTo, DateOnly today)
    {
        ArgumentNullException.ThrowIfNull(milestone);
        if (milestone.Status == "Cancelled")
        {
            return false;
        }

        return IsTimeBased(billingType)
            ? periodTo <= today
            : milestone.Status == "Achieved" && (!milestone.RequiresAcceptance || milestone.AcceptedOn is not null);
    }

    /// <summary>Days since a milestone's billing date, when it has passed and nothing has been raised.</summary>
    public static int DaysLate(DateOnly due, DateOnly today) => Math.Max(0, today.DayNumber - due.DayNumber);

    /// <summary>
    /// The billable team in the period, each at their rate on its last day. There are no timesheets, so nobody
    /// comes with hours: the project manager enters what each person bills.
    /// </summary>
    public static IReadOnlyList<PeriodPerson> People(FinanceInput input, DateOnly from, DateOnly to)
    {
        ArgumentNullException.ThrowIfNull(input);
        return [.. input.Project.Team
            .Where(member => member.Billable && member.StartDate <= to && (member.EndDate is null || member.EndDate >= from))
            .GroupBy(member => member.EmployeeId)
            .Select(group =>
            {
                ProjectAllocation member = group.MaxBy(seat => seat.StartDate)!;
                DateOnly last = member.EndDate is { } end && end < to ? end : to;
                return new PeriodPerson(group.Key, member.RoleName, member.AllocationPercent, member.StartDate, member.EndDate, FinanceCalculator.RatesFor(input, group.Key, last).BillingRate, member.BillingUnit);
            })];
    }

    /// <summary>
    /// What a time-and-material period bills, person by person, as the project manager entered it: the hours
    /// worked (as the customer's timesheet shows them), the hours to bill out of them, and banked hours to add; or units,
    /// for someone billed per server or per environment. Hours worked but not billed are banked; banked hours added are
    /// taken out of the bank. Someone with no hours entered is not billed.
    /// </summary>
    public static TimeBilling Bill(
        IEnumerable<PeriodPerson> people, IReadOnlyDictionary<Guid, PersonAdjustment> adjustments, IReadOnlyDictionary<Guid, decimal> banked,
        IReadOnlySet<Guid> leftOut, Func<Guid, string> nameOf)
    {
        ArgumentNullException.ThrowIfNull(people);
        ArgumentNullException.ThrowIfNull(adjustments);
        ArgumentNullException.ThrowIfNull(banked);
        ArgumentNullException.ThrowIfNull(leftOut);
        ArgumentNullException.ThrowIfNull(nameOf);

        List<BillingRequestLine> lines = [];
        List<BankMove> moves = [];
        foreach (IGrouping<Guid, PeriodPerson> group in people.GroupBy(person => person.EmployeeId)
            .OrderBy(group => group.First().Role, StringComparer.CurrentCulture).ThenBy(group => nameOf(group.Key), StringComparer.CurrentCulture))
        {
            Guid employee = group.Key;
            if (leftOut.Contains(employee))
            {
                continue;
            }

            string name = nameOf(employee);
            string role = group.First().Role;
            string? unit = group.First().Unit;
            decimal? rate = group.LastOrDefault(person => person.Rate is not null)?.Rate;
            PersonAdjustment? asked = adjustments.GetValueOrDefault(employee);

            if (unit is not null)
            {
                decimal units = asked?.Units ?? (rate is null ? 0 : 1);
                if (units < 0)
                {
                    throw new DomainRuleException("BILLING_UNITS", $"{name}: units cannot be negative.");
                }

                if (units > 0)
                {
                    decimal price = rate ?? throw new DomainRuleException("BILLING_NO_RATE", $"{name} has no rate per {unit.ToLowerInvariant()}. Set it on the project's Team.");
                    lines.Add(new BillingRequestLine(
                        InvoiceLineKind.Hours, $"{name}: {units:0.##} {unit.ToLowerInvariant()} at {price:0.##}", role, employee, units, price, Math.Round(units * price, 2), Unit: unit));
                }

                continue;
            }

            decimal customer = asked?.CustomerHours ?? 0;
            decimal bill = asked?.BillHours ?? customer;
            decimal add = asked?.AddHours ?? 0;
            decimal inBank = banked.GetValueOrDefault(employee);
            if (customer < 0 || bill < 0 || add < 0)
            {
                throw new DomainRuleException("BILLING_HOURS", $"{name}: hours cannot be negative.");
            }

            if (bill > customer)
            {
                throw new DomainRuleException("BILLING_HOURS", $"{name}: hours to bill ({bill:0.##}) are more than the customer timesheet hours ({customer:0.##}).");
            }

            if (add > inBank)
            {
                throw new DomainRuleException("BILLING_BANK", $"{name} has {inBank:0.##} banked hours; {add:0.##} cannot be added.");
            }

            decimal quantity = bill + add;
            if (quantity > 0)
            {
                decimal price = rate ?? throw new DomainRuleException("BILLING_NO_RATE", $"{name} has no billing rate. Set it on the project's Team or rate card.");
                string extra = add > 0 ? $" (incl. {add:0.##} h banked)" : string.Empty;
                lines.Add(new BillingRequestLine(
                    InvoiceLineKind.Hours, $"{name}: {quantity:0.##} h at {price:0.##}{extra}", role, employee, quantity, price, Math.Round(quantity * price, 2),
                    customer, bill, add));
            }

            if (customer > bill)
            {
                moves.Add(new BankMove(employee, customer - bill));
            }

            if (add > 0)
            {
                moves.Add(new BankMove(employee, -add));
            }
        }

        return new TimeBilling(lines, moves);
    }
}

/// <summary>What the project manager set for one person on the trigger; null keeps the default.</summary>
public sealed record PersonAdjustment(Guid EmployeeId, decimal? CustomerHours, decimal? BillHours, decimal? AddHours, decimal? Units);

/// <summary>Hours into the bank (worked, not billed) or out of it (banked hours billed).</summary>
public sealed record BankMove(Guid EmployeeId, decimal Hours);

public sealed record TimeBilling(IReadOnlyList<BillingRequestLine> Lines, IReadOnlyList<BankMove> Bank);

/// <summary>
/// Accumulated hours: work beyond what was billed, banked per person per project, and taken out when a later month
/// adds them to its bill. Each row belongs to the billing request that moved the hours, and goes if it is sent back.
/// </summary>
public sealed class AccumulatedHours : AuditedAggregateRoot
{
    private AccumulatedHours()
    {
        Note = null!;
    }

    public Guid ProjectId { get; private set; }

    public Guid EmployeeId { get; private set; }

    public Guid BillingRequestId { get; private set; }

    public DateOnly Date { get; private set; }

    /// <summary>Into the bank when positive, out of it when negative.</summary>
    public decimal Hours { get; private set; }

    public string Note { get; private set; }

    public static AccumulatedHours Move(Guid projectId, Guid employeeId, Guid requestId, DateOnly date, decimal hours, string note)
        => new()
        {
            ProjectId = Guard.NotEmpty(projectId),
            EmployeeId = Guard.NotEmpty(employeeId),
            BillingRequestId = Guard.NotEmpty(requestId),
            Date = date,
            Hours = Math.Round(hours, 2),
            Note = Guard.MaxLength(Guard.NotNullOrWhiteSpace(note).Trim(), 200),
        };
}

/// <summary>A support document for a billing milestone: the customer-approved timesheet, or a screenshot of it.</summary>
public sealed class BillingAttachment : AuditedAggregateRoot
{
    private BillingAttachment()
    {
        FileName = null!;
        ContentType = null!;
        StorageKey = null!;
    }

    public Guid ProjectId { get; private set; }

    public Guid MilestoneId { get; private set; }

    public string FileName { get; private set; }

    public string ContentType { get; private set; }

    public long SizeBytes { get; private set; }

    public string StorageKey { get; private set; }

    public Guid? UploadedByEmployeeId { get; private set; }

    public static BillingAttachment Create(Guid id, Guid projectId, Guid milestoneId, string fileName, string contentType, long sizeBytes, string storageKey, Guid? uploadedBy)
        => new()
        {
            Id = id,
            ProjectId = Guard.NotEmpty(projectId),
            MilestoneId = Guard.NotEmpty(milestoneId),
            FileName = Guard.MaxLength(Guard.NotNullOrWhiteSpace(fileName), 260),
            ContentType = Guard.MaxLength(contentType, 100),
            SizeBytes = sizeBytes,
            StorageKey = Guard.MaxLength(storageKey, 400),
            UploadedByEmployeeId = uploadedBy,
        };
}
