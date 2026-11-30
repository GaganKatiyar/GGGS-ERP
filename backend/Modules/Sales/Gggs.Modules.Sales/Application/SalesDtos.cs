using Gggs.Modules.Client.Contracts;
using Gggs.Modules.Project.Contracts;
using Gggs.Modules.Sales.Domain;

namespace Gggs.Modules.Sales.Application;

/// <summary>
/// What the booking form sends. Lists default to empty; the owner defaults to whoever saves. The booking
/// date is not sent: the server sets it to the organisation's today when the booking is first saved.
/// </summary>
public sealed record BookingBody(
    string TypeCode,
    Guid? OwnerEmployeeId,
    Guid? SupportingOwnerEmployeeId,
    Guid? PartnerId,
    Guid? ContractCompanyId,
    Guid? ExistingClientId,
    BookingCustomer? Customer,
    IReadOnlyList<BookingContact>? Contacts,
    Guid? ExistingProjectId,
    string? ProjectTitle,
    DateOnly? StartDate,
    DateOnly? EndDate,
    string? PoNumber,
    DateOnly? PoDate,
    Guid? DepartmentId,
    EngagementModel Model,
    string? DeliveryLocationCode,
    IReadOnlyList<string>? OfferingCodes,
    string Currency,
    int PaymentTermDays,
    decimal? BookedValue,
    decimal? BudgetedHours,
    BillingPeriod? BillingPeriod,
    IReadOnlyList<BookingMilestone>? Milestones,
    IReadOnlyList<BookingRate>? Rates,
    string? NotesToDelivery,
    string? NotesToAccounts,
    IReadOnlyDictionary<string, string>? CustomValues,
    Guid? SourceDealId = null);

public sealed record BookingQuery
{
    public string? Search { get; init; }

    public BookingStatus? Status { get; init; }

    public EngagementModel? Model { get; init; }

    public Guid? OwnerEmployeeId { get; init; }

    public int? FiscalYear { get; init; }

    public int? Quarter { get; init; }

    /// <summary>NN, EN or EE.</summary>
    public string? Category { get; init; }

    public string? TypeCode { get; init; }

    public Guid? DepartmentId { get; init; }

    public Guid? PartnerId { get; init; }

    public string? Customer { get; init; }

    public DateOnly? From { get; init; }

    public DateOnly? To { get; init; }

    /// <summary>Booked value of at least this much, in USD.</summary>
    public decimal? MinUsd { get; init; }

    /// <summary>"mine", "pending" or "in-hand".</summary>
    public string? View { get; init; }
}

public sealed record BookingListItem(
    Guid Id,
    string Reference,
    DateOnly BookingDate,
    int FiscalYear,
    int Quarter,
    string TypeCode,
    string? TypeLabel,
    BookingStatus Status,
    string Category,
    Guid OwnerEmployeeId,
    string? OwnerName,
    Guid? PartnerId,
    string? PartnerName,
    string CustomerName,
    Guid? ClientId,
    string ProjectTitle,
    Guid? ProjectId,
    Guid? DepartmentId,
    string? DepartmentName,
    EngagementModel Model,
    string Currency,
    decimal BookedValue,
    decimal Invoiced,
    decimal InHand,
    decimal? BookedUsd,
    decimal? BookedInr,
    decimal? InvoicedUsd,
    decimal? InvoicedInr,
    DateTime? SubmittedOn,
    DateTime? DecidedOn,
    bool CanDelete);

/// <summary>Totals of approved bookings in one currency, plus how many are waiting for approval.</summary>
public sealed record BookingTotals(decimal Booked, decimal Invoiced, decimal InHand, int Pending);

public sealed record BookingList(IReadOnlyList<BookingListItem> Items, BookingTotals Usd, BookingTotals Inr, int MissingRates);

public sealed record BookingAttachmentItem(Guid Id, AttachmentPurpose Purpose, string? DocumentTypeCode, string FileName, string ContentType, long SizeBytes, string? UploadedByName, DateTime UploadedOn);

public sealed record BookingAbilities(bool Edit, bool Submit, bool Withdraw, bool Delete, bool Review, bool Attach);

public sealed record BookingDetail(
    Guid Id,
    string Reference,
    BookingStatus Status,
    string Category,
    DateOnly BookingDate,
    int FiscalYear,
    int Quarter,
    string TypeCode,
    Guid OwnerEmployeeId,
    string? OwnerName,
    Guid? SupportingOwnerEmployeeId,
    string? SupportingOwnerName,
    Guid? PartnerId,
    Guid? ContractCompanyId,
    Guid? ExistingClientId,
    Guid? ClientId,
    string CustomerName,
    BookingCustomer? Customer,
    IReadOnlyList<BookingContact> Contacts,
    Guid? ExistingProjectId,
    Guid? ProjectId,
    string ProjectTitle,
    DateOnly? StartDate,
    DateOnly? EndDate,
    string? PoNumber,
    DateOnly? PoDate,
    Guid? DepartmentId,
    EngagementModel Model,
    string? DeliveryLocationCode,
    IReadOnlyList<string> OfferingCodes,
    string Currency,
    int PaymentTermDays,
    decimal BookedValue,
    decimal? BudgetedHours,
    BillingPeriod? BillingPeriod,
    IReadOnlyList<BookingMilestone> Milestones,
    IReadOnlyList<BookingRate> Rates,
    string? NotesToDelivery,
    string? NotesToAccounts,
    IReadOnlyDictionary<string, string> CustomValues,
    BookingSetup? Setup,
    DateTime? SubmittedOn,
    DateTime? DecidedOn,
    string? DeciderName,
    string? DecisionComment,
    decimal? ValueUsd,
    decimal? ValueInr);

/// <summary>A booking with its files, what the viewer may do, and what is still missing before submitting.</summary>
public sealed record BookingView(
    BookingDetail Booking,
    IReadOnlyList<BookingAttachmentItem> Attachments,
    BookingAbilities Can,
    IReadOnlyList<string> Problems,
    CustomerProfileView? ExistingCustomer,
    CustomerProjectOption? ExistingProject);

/// <summary>The approver's form: the set-up so far (or suggestions), and what is still missing.</summary>
public sealed record ApprovalSetupView(BookingView Booking, BookingSetup Setup, IReadOnlyList<string> Problems);

public sealed record DecisionBody(string? Comment, BookingSetup? Setup);

public sealed record CustomerOption(Guid Id, string Code, string Name);

/// <summary>An existing customer picked on the booking form: its details, open projects and partners.</summary>
public sealed record CustomerContext(CustomerProfileView Profile, IReadOnlyList<CustomerProjectOption> Projects);

public sealed record CompanyOption(Guid Id, string Name);

public sealed record CalendarBody(DateOnly StartDate, DateOnly EndDate, BillingPeriod Period);

public sealed record FormFieldItem(
    Guid Id,
    string Key,
    string Section,
    string Label,
    FormFieldKind Kind,
    FormFieldType Type,
    bool Required,
    bool Visible,
    int SortOrder,
    string? Help,
    string? ListCode,
    IReadOnlyList<string> Options,
    bool IsRemoved);

public sealed record FormFieldBody(string Section, string Label, FormFieldType Type, bool Required, string? Help, string? ListCode, IReadOnlyList<string>? Options);

public sealed record FormFieldConfigBody(bool Visible, bool Required);

public sealed record IncomingBookingFile(string FileName, long Length, Func<Stream> Open);

public sealed record BookingFileContent(Stream Content, string ContentType, string FileName);

/// <summary>Where a billing milestone stands for invoicing.</summary>
public enum BillingState
{
    /// <summary>Its date has passed and nothing has been invoiced.</summary>
    Overdue = 1,

    /// <summary>Delivered (and accepted where needed) or its billing date reached; not invoiced yet.</summary>
    ReadyToBill = 2,

    Upcoming = 3,

    /// <summary>Invoiced (sent), not yet paid.</summary>
    Invoiced = 4,

    Paid = 5,

    /// <summary>On a booking still waiting for approval: no project milestone yet.</summary>
    NotApproved = 6,
}

/// <summary>
/// One billing milestone across customers: from an approved booking (its project milestone) or, flagged
/// <see cref="BillingState.NotApproved"/>, from a booking awaiting approval. T&amp;M amounts are estimates
/// (the booked value spread evenly) since they bill as per actual.
/// </summary>
public sealed record BillingMilestoneItem(
    Guid BookingId,
    string Reference,
    BookingStatus BookingStatus,
    EngagementModel Model,
    string CustomerName,
    Guid? ClientId,
    string ProjectTitle,
    Guid? ProjectId,
    Guid? MilestoneId,
    string Name,
    decimal? SharePercent,
    MilestoneDueRule DueRule,
    DateOnly DueDate,
    string Currency,
    decimal Amount,
    bool Estimated,
    decimal? AmountUsd,
    decimal? AmountInr,
    BillingState Billing,
    string? Delivery,
    DateOnly? AchievedOn,
    bool RequiresAcceptance,
    DateOnly? AcceptedOn,
    string? InvoiceNumber,
    DateOnly? InvoiceDate,
    DateOnly? PaidOn);

/// <summary>The milestones, and the organisation's today the states were worked out on.</summary>
public sealed record BillingMilestoneList(IReadOnlyList<BillingMilestoneItem> Items, DateOnly Today);
