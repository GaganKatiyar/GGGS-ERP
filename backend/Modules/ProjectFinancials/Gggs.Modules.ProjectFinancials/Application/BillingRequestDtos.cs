using Gggs.Modules.ProjectFinancials.Domain;

namespace Gggs.Modules.ProjectFinancials.Application;

/// <summary>Where a billing milestone or period stands, from the project manager's side.</summary>
public enum BillingTriggerState
{
    NotDue = 1,
    Ready = 2,
    PendingApproval = 3,
    Returned = 4,
    Approved = 5,
    Invoiced = 6,
    Sent = 7,
    Paid = 8,
}

/// <summary>A billing milestone (fixed price) or billing period (time and material), and how far its billing has gone.</summary>
public sealed record BillingTriggerItem(
    Guid ProjectId,
    string ProjectCode,
    string ProjectName,
    string? CustomerName,
    string BillingType,
    string Currency,
    Guid MilestoneId,
    string MilestoneName,
    DateOnly PeriodFrom,
    DateOnly PeriodTo,
    DateOnly DueDate,
    string DeliveryStatus,
    bool RequiresAcceptance,
    DateOnly? AcceptedOn,
    decimal? Amount,
    bool AmountEstimated,
    BillingTriggerState State,
    int DaysLate,
    Guid? RequestId,
    Guid? InvoiceId,
    string? InvoiceNumber,
    bool CanRaise);

public sealed record BillingTriggerList(IReadOnlyList<BillingTriggerItem> Items, DateOnly Today);

/// <summary>Someone billable in the period, as the raise screen shows them under their role, with what the project manager entered.</summary>
public sealed record DraftPerson(
    Guid EmployeeId,
    string Name,
    int? AllocationPercent,
    DateOnly? OnFrom,
    DateOnly? OnTo,
    decimal? Rate,
    decimal Hours,
    decimal Amount,
    bool LeftOut,
    string? Unit = null,
    decimal Banked = 0,
    decimal? CustomerHours = null,
    decimal? BillHours = null,
    decimal? AddHours = null,
    decimal? Units = null);

/// <summary>A role on the project, with its rate when everyone on it bills the same, and its people.</summary>
public sealed record DraftRole(string Role, decimal? Rate, decimal Hours, decimal Amount, IReadOnlyList<DraftPerson> People);

public sealed record DraftReference(string Kind, string Label, string? Link);

/// <summary>Everything the raise-for-billing screen needs for one billing milestone or period.</summary>
public sealed record BillingDraft(
    Guid ProjectId,
    string ProjectCode,
    string ProjectName,
    string? CustomerName,
    string BillingType,
    string Currency,
    Guid MilestoneId,
    string MilestoneName,
    DateOnly PeriodFrom,
    DateOnly PeriodTo,
    DateOnly DueDate,
    string DeliveryStatus,
    DateOnly? DeliveredOn,
    bool RequiresAcceptance,
    DateOnly? AcceptedOn,
    string? AcceptedBy,
    string? AcceptanceEvidence,
    decimal? ContractValue,
    decimal? MilestoneAmount,
    decimal? SharePercent,
    string? PoNumber,
    decimal? PoValue,
    decimal? NotToExceed,
    decimal InvoicedSoFar,
    IReadOnlyList<DraftRole> Roles,
    decimal Amount,
    decimal Hours,
    IReadOnlyList<string> Warnings,
    bool Ready,
    int DaysLate,
    BillingTriggerState State,
    BillingRequestItem? Request,
    IReadOnlyList<DraftReference> References,
    bool CanRaise,
    IReadOnlyList<BillingFileItem>? Files = null,
    string? NoDocumentReason = null,
    bool NeedsSupport = false);

public sealed record BillingLineItem(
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

public sealed record BillingCheck(bool Ok, string Text);

/// <summary>A billing request as the approver, the accounts team and the project manager see it.</summary>
public sealed record BillingRequestItem(
    Guid Id,
    Guid ProjectId,
    string ProjectCode,
    string ProjectName,
    string? CustomerName,
    string BillingType,
    string Currency,
    Guid MilestoneId,
    string Title,
    DateOnly? PeriodFrom,
    DateOnly? PeriodTo,
    decimal Amount,
    decimal? Hours,
    BillingRequestStatus Status,
    Guid? RaisedByEmployeeId,
    string? RaisedByName,
    DateOnly RaisedOn,
    string? Note,
    Guid? DecidedByEmployeeId,
    string? DecidedByName,
    DateOnly? DecidedOn,
    string? DecisionComment,
    Guid? InvoiceId,
    string? InvoiceNumber,
    InvoiceStatus? InvoiceStatus,
    DateOnly? InvoiceDueDate,
    bool InvoiceOverdue,
    IReadOnlyList<BillingLineItem> Lines,
    IReadOnlyList<BillingCheck> Checks,
    string? NoDocumentReason = null,
    IReadOnlyList<BillingFileItem>? Files = null);

public sealed record RaiseBillingBody(Guid ProjectId, Guid MilestoneId, IReadOnlyList<Guid>? LeftOut, string? Note, IReadOnlyList<PersonAdjustment>? People = null, string? NoDocumentReason = null);

public sealed record BillingDecisionBody(string? Comment);

public sealed record CreateInvoiceBody(DateOnly? InvoiceDate, DateOnly? DueDate, decimal? TaxPercent, string? Notes);

public sealed record SendInvoiceBody(IReadOnlyList<string> To, string? Subject, string? Message);

/// <summary>A draft invoice as accounts edit it: its details and every line (an id keeps a line, none adds one, a line left out comes off).</summary>
public sealed record InvoiceDraftBody(
    string Number,
    DateOnly InvoiceDate,
    int? PayTermDays,
    DateOnly? DueDate,
    string? Title,
    string? PoNumber,
    DateOnly? PoDate,
    InvoiceTaxMode TaxMode,
    string? PaymentInstructions,
    string? Notes,
    IReadOnlyList<InvoiceDraftLine> Lines);

public sealed record InvoiceDraftLine(Guid? Id, string Description, decimal Quantity, string? Unit, decimal Rate);

/// <summary>An invoice in the list across projects.</summary>
public sealed record InvoiceListItem(
    Guid Id,
    string Number,
    Guid ProjectId,
    string ProjectCode,
    string ProjectName,
    string? CustomerName,
    string Currency,
    DateOnly InvoiceDate,
    DateOnly? DueDate,
    decimal Amount,
    decimal TaxAmount,
    InvoiceStatus Status,
    DateOnly? PaidOn,
    bool IsOverdue,
    string? SentTo,
    DateOnly? SentOn,
    Guid? RequestId,
    string? Title,
    string? CustomerCode = null,
    string? CompanyName = null,
    string? DepartmentName = null,
    bool ThroughPartner = false,
    decimal CreditedAmount = 0,
    DateOnly? IssuedOn = null,
    decimal ReceivedAmount = 0,
    decimal WrittenOffAmount = 0,
    decimal Outstanding = 0,
    bool IsDisputed = false);

public sealed record InvoiceParty(string Name, string? LegalName, IReadOnlyList<string> AddressLines, string? TaxId, string? Pan, string? Email);

public sealed record InvoiceContact(string Name, string Email, string? Designation, bool IsPrimary);

/// <summary>Everything the invoice page prints and sends: who from, who to and the lines.</summary>
public sealed record InvoiceDocument(
    InvoiceItem Invoice,
    Guid ProjectId,
    string ProjectCode,
    string ProjectName,
    string BillingType,
    string Currency,
    string? Title,
    string? PoNumber,
    InvoiceParty? From,
    InvoiceParty To,
    string? CustomerName,
    bool BilledThroughPartner,
    IReadOnlyList<InvoiceContact> Contacts,
    string? SentTo,
    DateOnly? SentOn,
    Guid? RequestId,
    string DefaultSubject,
    string DefaultMessage,
    bool CanManage,
    DateOnly? PoDate = null,
    InvoiceTaxMode TaxMode = InvoiceTaxMode.None,
    string? PaymentInstructions = null,
    decimal? ApprovedAmount = null,
    string? Phone = null,
    InvoiceTaxAdvice? TaxAdvice = null);
