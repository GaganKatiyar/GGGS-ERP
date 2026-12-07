using System.Globalization;
using System.Text.Json;
using Gggs.BuildingBlocks.Domain.Abstractions;
using Gggs.BuildingBlocks.Domain.Exceptions;
using Gggs.BuildingBlocks.Domain.Primitives;

namespace Gggs.Modules.Sales.Domain;

public enum BookingStatus
{
    Draft = 1,
    Submitted = 2,
    Returned = 3,
    Approved = 4,
    Rejected = 5,
}

/// <summary>The two engagement models a booking can carry.</summary>
public enum EngagementModel
{
    FixedPrice = 1,
    TimeAndMaterial = 2,
}

/// <summary>When a billing milestone's invoice falls due.</summary>
public enum MilestoneDueRule
{
    Immediate = 1,
    MilestoneStart = 2,
    MilestoneCompletion = 3,
    SpecificDate = 4,
}

/// <summary>How often a T&amp;M booking is billed, which sets its calendar milestones.</summary>
public enum BillingPeriod
{
    Monthly = 1,
    Weekly = 2,
    Fortnightly = 3,
    OneTime = 4,
}

public enum BillingUnit
{
    PerHour = 1,
    PerDay = 2,
    PerMonth = 3,
}

/// <summary>What an attachment is for: the signed contract, or what delivery needs to start.</summary>
public enum AttachmentPurpose
{
    Contract = 1,
    Delivery = 2,
}

/// <summary>A new customer as sales describes it. Codes are master-data codes; the customer code is the approver's to set.</summary>
public sealed record BookingCustomer(
    string Name,
    string? Code,
    string? Website,
    string? GeographyCode,
    string? DomainCode,
    string? SubDomainCode,
    string? LeadSourceCode,
    string? LeadProcessingCode,
    string? Address,
    string? City,
    string? StateCode,
    string? PostalCode,
    string? CountryCode,
    string? Phone,
    bool NewsletterOptOut);

public sealed record BookingContact(string? Salutation, string Name, string? JobTitle, string? Email, string? RelationshipCode, string? StakeholderRoleCode);

/// <summary>
/// A billing milestone. Fixed price: a share of the booked value. T&amp;M: billed as per actual
/// (<see cref="SharePercent"/> null). Gets its project milestone id once approved.
/// </summary>
public sealed record BookingMilestone(string Description, decimal? SharePercent, MilestoneDueRule DueRule, DateOnly? DueDate, Guid? ProjectMilestoneId = null);

/// <summary>One line of a T&amp;M rate card: estimated value = rate × contract units.</summary>
public sealed record BookingRate(string Role, BillingUnit Unit, decimal Rate, decimal? UnitsPerMonth, decimal? MinimumAssured, decimal ContractUnits)
{
    public decimal EstimatedValue => decimal.Round(Rate * ContractUnits, 2);
}

/// <summary>Everything sales enters on a booking.</summary>
public sealed record BookingDraft(
    DateOnly BookingDate,
    string TypeCode,
    Guid OwnerEmployeeId,
    Guid? SupportingOwnerEmployeeId,
    Guid? PartnerId,
    Guid? ContractCompanyId,
    Guid? ExistingClientId,
    BookingCustomer? Customer,
    IReadOnlyList<BookingContact> Contacts,
    Guid? ExistingProjectId,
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
    decimal? BookedValue,
    decimal? BudgetedHours,
    BillingPeriod? BillingPeriod,
    IReadOnlyList<BookingMilestone> Milestones,
    IReadOnlyList<BookingRate> Rates,
    string? NotesToDelivery,
    string? NotesToAccounts,
    IReadOnlyDictionary<string, string> CustomValues);

/// <summary>Who runs the project: the approver names the project manager, who builds the rest of the team in the project.</summary>
public sealed record BookingTeam(Guid? ProjectManagerEmployeeId);

/// <summary>
/// What the approver completes on review: the customer details sales does not provide (code,
/// account manager, billing company) or corrections to them, and the project's set-up and team.
/// </summary>
public sealed record BookingSetup(
    string? CustomerCode,
    BookingCustomer? CustomerEdits,
    Guid? AccountManagerEmployeeId,
    Guid? BillingCompanyId,
    DateOnly? CustomerSince,
    string? ProjectCode,
    string? ProjectTitle,
    Guid? BusinessUnitId,
    Guid? DepartmentId,
    string? ServiceTypeCode,
    string? CategoryCode,
    IReadOnlyList<string> TechStackCodes,
    IReadOnlyList<string> SubTechStackCodes,
    BookingTeam Team);

/// <summary>
/// A sales booking: one customer, one project (new or existing), what it is worth and how it is
/// billed. Sales saves and submits it; an approver completes the set-up and approves it, which
/// creates the customer and project. Approved bookings are locked - a change is a new booking.
/// </summary>
public sealed class SalesBooking : AuditedAggregateRoot
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private SalesBooking()
    {
        Reference = null!;
        TypeCode = null!;
        CustomerName = null!;
        ProjectTitle = null!;
        Currency = null!;
        OfferingCodes = string.Empty;
        ContactsJson = "[]";
        MilestonesJson = "[]";
        RatesJson = "[]";
        CustomValuesJson = "{}";
    }

    public string Reference { get; private set; }

    public DateOnly BookingDate { get; private set; }

    /// <summary>The financial year (April to March) by its starting year: 2026 for 2026-27.</summary>
    public int FiscalYear { get; private set; }

    public byte Quarter { get; private set; }

    public string TypeCode { get; private set; }

    public BookingStatus Status { get; private set; }

    public Guid OwnerEmployeeId { get; private set; }

    public Guid? SupportingOwnerEmployeeId { get; private set; }

    /// <summary>Set when the contract is signed with a partner rather than with one of our companies.</summary>
    public Guid? PartnerId { get; private set; }

    public Guid? ContractCompanyId { get; private set; }

    /// <summary>The customer the booking is for when it already exists.</summary>
    public Guid? ExistingClientId { get; private set; }

    /// <summary>The customer once approved: the existing one, or the one approval created.</summary>
    public Guid? ClientId { get; private set; }

    public string CustomerName { get; private set; }

    public string? CustomerJson { get; private set; }

    public Guid? ExistingProjectId { get; private set; }

    /// <summary>The project once approved: the existing one, or the one approval created.</summary>
    public Guid? ProjectId { get; private set; }

    public string ProjectTitle { get; private set; }

    public DateOnly? StartDate { get; private set; }

    public DateOnly? EndDate { get; private set; }

    public string? PoNumber { get; private set; }

    public DateOnly? PoDate { get; private set; }

    /// <summary>Set on bookings made before the form asked for the department; new bookings leave it empty.</summary>
    public Guid? BusinessUnitId { get; private set; }

    /// <summary>The department that delivers the work; the approver's project department starts from it.</summary>
    public Guid? DepartmentId { get; private set; }

    public EngagementModel Model { get; private set; }

    public string? DeliveryLocationCode { get; private set; }

    public string OfferingCodes { get; private set; }

    public string Currency { get; private set; }

    public int PaymentTermDays { get; private set; }

    /// <summary>Fixed price: as entered. T&amp;M: the rate card's estimated total.</summary>
    public decimal BookedValue { get; private set; }

    public decimal? BudgetedHours { get; private set; }

    public BillingPeriod? BillingPeriod { get; private set; }

    public string ContactsJson { get; private set; }

    public string MilestonesJson { get; private set; }

    public string RatesJson { get; private set; }

    public string? NotesToDelivery { get; private set; }

    public string? NotesToAccounts { get; private set; }

    public string CustomValuesJson { get; private set; }

    public string? SetupJson { get; private set; }

    public DateTime? SubmittedOn { get; private set; }

    public DateTime? DecidedOn { get; private set; }

    public Guid? DeciderEmployeeId { get; private set; }

    public string? DecisionComment { get; private set; }

    /// <summary>The booked value in USD and INR at the booking month's rate, fixed at approval.</summary>
    public decimal? ValueUsd { get; private set; }

    public decimal? ValueInr { get; private set; }

    /// <summary>NN: new customer and project. EN: existing customer, new project. EE: both existing.</summary>
    public string Category => ExistingClientId is null ? "NN" : ExistingProjectId is null ? "EN" : "EE";

    public BookingCustomer? Customer => CustomerJson is null ? null : JsonSerializer.Deserialize<BookingCustomer>(CustomerJson, Json);

    public IReadOnlyList<BookingContact> Contacts => JsonSerializer.Deserialize<List<BookingContact>>(ContactsJson, Json) ?? [];

    public IReadOnlyList<BookingMilestone> Milestones => JsonSerializer.Deserialize<List<BookingMilestone>>(MilestonesJson, Json) ?? [];

    public IReadOnlyList<BookingRate> Rates => JsonSerializer.Deserialize<List<BookingRate>>(RatesJson, Json) ?? [];

    public IReadOnlyDictionary<string, string> CustomValues => JsonSerializer.Deserialize<Dictionary<string, string>>(CustomValuesJson, Json) ?? [];

    public BookingSetup? Setup => SetupJson is null ? null : JsonSerializer.Deserialize<BookingSetup>(SetupJson, Json);

    public IReadOnlyList<string> Offerings => OfferingCodes.Length == 0 ? [] : OfferingCodes.Split(',', StringSplitOptions.RemoveEmptyEntries);

    public bool IsLocked => Status is BookingStatus.Approved or BookingStatus.Rejected;

    public static SalesBooking Create(string reference, BookingDraft draft)
    {
        var booking = new SalesBooking { Reference = Guard.MaxLength(Guard.NotNullOrWhiteSpace(reference), 40), Status = BookingStatus.Draft };
        booking.Apply(draft);
        return booking;
    }

    /// <summary>A new reference for a booking whose date was missing when it was first numbered; only before it is approved.</summary>
    public void Renumber(string reference)
    {
        if (IsLocked)
        {
            throw new DomainRuleException("BOOKING_LOCKED", "Approved and rejected bookings keep their reference.");
        }

        Reference = Guard.MaxLength(Guard.NotNullOrWhiteSpace(reference), 40);
    }

    /// <summary>Sales edits a draft or a returned booking; an approver may correct a submitted one.</summary>
    public void Edit(BookingDraft draft, bool asApprover)
    {
        bool open = Status is BookingStatus.Draft or BookingStatus.Returned || (asApprover && Status == BookingStatus.Submitted);
        if (!open)
        {
            throw new DomainRuleException("BOOKING_LOCKED", Status == BookingStatus.Submitted
                ? "The booking is waiting for approval. Withdraw it to make changes."
                : "Approved and rejected bookings cannot change. Record a new booking instead.");
        }

        Apply(draft);
    }

    private void Apply(BookingDraft draft)
    {
        ArgumentNullException.ThrowIfNull(draft);
        if (draft.Model is not (EngagementModel.FixedPrice or EngagementModel.TimeAndMaterial))
        {
            throw new DomainRuleException("BOOKING_MODEL", "Choose Fixed price or Time & material.");
        }

        if (draft.PaymentTermDays is < 0 or > 365)
        {
            throw new DomainRuleException("BOOKING_PAYMENT_TERMS", "Payment terms must be between 0 and 365 days.");
        }

        if (draft.ExistingProjectId is not null && draft.ExistingClientId is null)
        {
            throw new DomainRuleException("BOOKING_PROJECT_CUSTOMER", "An existing project needs its existing customer.");
        }

        // The server dates a booking on its first save; an empty date would file it under year 0, out of every list.
        if (draft.BookingDate == default)
        {
            throw new DomainRuleException("BOOKING_DATE_MISSING", "The booking has no date. Save it again.");
        }

        BookingDate = draft.BookingDate;
        (FiscalYear, Quarter) = FiscalPeriod(draft.BookingDate);
        TypeCode = Guard.MaxLength(Guard.NotNullOrWhiteSpace(draft.TypeCode).Trim().ToUpperInvariant(), 64);
        OwnerEmployeeId = Guard.NotEmpty(draft.OwnerEmployeeId);
        SupportingOwnerEmployeeId = draft.SupportingOwnerEmployeeId;
        PartnerId = draft.PartnerId;
        ContractCompanyId = draft.PartnerId is null ? draft.ContractCompanyId : null;
        ExistingClientId = draft.ExistingClientId;
        CustomerJson = draft.ExistingClientId is null && draft.Customer is { } customer ? JsonSerializer.Serialize(Clean(customer), Json) : null;
        CustomerName = Guard.MaxLength((draft.ExistingClientId is null ? draft.Customer?.Name : CustomerName)?.Trim() is { Length: > 0 } name ? name : "New customer", 200);
        ContactsJson = JsonSerializer.Serialize(draft.Contacts.Where(contact => !string.IsNullOrWhiteSpace(contact.Name)).ToList(), Json);
        ExistingProjectId = draft.ExistingProjectId;
        ProjectTitle = Guard.MaxLength(string.IsNullOrWhiteSpace(draft.ProjectTitle) ? "New project" : draft.ProjectTitle.Trim(), 200);
        StartDate = draft.StartDate;
        EndDate = draft.EndDate;
        PoNumber = Text(draft.PoNumber, 100);
        PoDate = draft.PoDate;
        DepartmentId = draft.DepartmentId;
        Model = draft.Model;
        DeliveryLocationCode = Text(draft.DeliveryLocationCode, 64)?.ToUpperInvariant();
        OfferingCodes = Guard.MaxLength(string.Join(',', draft.OfferingCodes.Where(code => !string.IsNullOrWhiteSpace(code)).Select(code => code.Trim().ToUpperInvariant()).Distinct()), 2000);
        Currency = Guard.MaxLength(Guard.NotNullOrWhiteSpace(draft.Currency).Trim().ToUpperInvariant(), 3);
        PaymentTermDays = draft.PaymentTermDays;
        RatesJson = JsonSerializer.Serialize(draft.Model == EngagementModel.TimeAndMaterial ? draft.Rates.ToList() : [], Json);
        BookedValue = draft.Model == EngagementModel.FixedPrice
            ? decimal.Round(draft.BookedValue ?? 0m, 2)
            : draft.Rates.Sum(rate => rate.EstimatedValue);
        if (BookedValue < 0)
        {
            throw new DomainRuleException("BOOKING_VALUE", "The booked value cannot be negative.");
        }

        BudgetedHours = draft.Model == EngagementModel.FixedPrice ? draft.BudgetedHours : null;
        BillingPeriod = draft.Model == EngagementModel.TimeAndMaterial ? draft.BillingPeriod : null;
        MilestonesJson = JsonSerializer.Serialize(
            draft.Milestones.Select(milestone => draft.Model == EngagementModel.TimeAndMaterial ? milestone with { SharePercent = null } : milestone).ToList(), Json);
        NotesToDelivery = Text(draft.NotesToDelivery, 4000);
        NotesToAccounts = Text(draft.NotesToAccounts, 4000);
        CustomValuesJson = JsonSerializer.Serialize(draft.CustomValues.Where(pair => !string.IsNullOrWhiteSpace(pair.Value)).ToDictionary(pair => pair.Key, pair => pair.Value.Trim()), Json);
    }

    /// <summary>The existing customer's display name, kept so lists need no lookup.</summary>
    public void NameCustomer(string name) => CustomerName = Guard.MaxLength(Guard.NotNullOrWhiteSpace(name).Trim(), 200);

    /// <summary>
    /// What is missing before the booking can be submitted, from the booking alone. The service adds
    /// the checks that need other records (documents, the form's required fields).
    /// </summary>
    public IReadOnlyList<string> Problems()
    {
        var problems = new List<string>();
        if (PartnerId is null && ContractCompanyId is null)
        {
            problems.Add("Choose who the contract is signed with");
        }

        if (ExistingClientId is null)
        {
            BookingCustomer? customer = Customer;
            if (customer is null || string.IsNullOrWhiteSpace(customer.Name) || customer.Name == "New customer")
            {
                problems.Add("Give the customer a name");
            }

            if (customer is null || string.IsNullOrWhiteSpace(customer.GeographyCode) || string.IsNullOrWhiteSpace(customer.DomainCode))
            {
                problems.Add("Choose the customer's geography and domain");
            }

            if (customer is null || string.IsNullOrWhiteSpace(customer.Address) || string.IsNullOrWhiteSpace(customer.City) || string.IsNullOrWhiteSpace(customer.CountryCode))
            {
                problems.Add("Fill in the customer's street, city and country");
            }
        }

        IReadOnlyList<BookingContact> contacts = Contacts;
        if (!contacts.Any(contact => !string.IsNullOrWhiteSpace(contact.Email) && contact.RelationshipCode == "DELIVERY_SPOC"))
        {
            problems.Add("Add a delivery contact with an email");
        }

        if (contacts.Any(contact => string.IsNullOrWhiteSpace(contact.JobTitle) || string.IsNullOrWhiteSpace(contact.Email) || string.IsNullOrWhiteSpace(contact.RelationshipCode)))
        {
            problems.Add("Give every contact a job title, email and relationship");
        }

        if (contacts.Any(contact => contact.Email is { Length: > 0 } email && !email.Contains('@', StringComparison.Ordinal)))
        {
            problems.Add("Check the contact email addresses");
        }

        if (ExistingProjectId is null && ProjectTitle == "New project")
        {
            problems.Add("Give the project a title");
        }

        if (StartDate is null || EndDate is null)
        {
            problems.Add("Set the project start and end dates");
        }
        else if (EndDate < StartDate)
        {
            problems.Add("The end date is before the start date");
        }

        if (DepartmentId is null)
        {
            problems.Add("Choose the department");
        }

        if (BookedValue <= 0)
        {
            problems.Add(Model == EngagementModel.FixedPrice ? "Enter the booked value" : "Add a rate card line with a rate and contract units");
        }

        IReadOnlyList<BookingMilestone> milestones = Milestones;
        if (milestones.Count == 0)
        {
            problems.Add(Model == EngagementModel.FixedPrice ? "Add the billing milestones" : "Generate the billing milestones");
        }
        else
        {
            if (milestones.Any(milestone => string.IsNullOrWhiteSpace(milestone.Description)))
            {
                problems.Add("Describe every billing milestone");
            }

            if (milestones.Any(milestone => milestone.DueRule == MilestoneDueRule.SpecificDate && milestone.DueDate is null))
            {
                problems.Add("Give a date to milestones due on a specific date");
            }

            if (Model == EngagementModel.FixedPrice && Math.Abs(milestones.Sum(milestone => milestone.SharePercent ?? 0m) - 100m) > 0.01m)
            {
                problems.Add("Make the milestone shares add up to 100%");
            }
        }

        if (Model == EngagementModel.TimeAndMaterial && BillingPeriod is null)
        {
            problems.Add("Choose the billing period");
        }

        return problems;
    }

    public void Submit(DateTime now)
    {
        if (Status is not (BookingStatus.Draft or BookingStatus.Returned))
        {
            throw new DomainRuleException("BOOKING_NOT_DRAFT", "Only a draft or a returned booking can be submitted.");
        }

        Status = BookingStatus.Submitted;
        SubmittedOn = now;
        DecidedOn = null;
        DeciderEmployeeId = null;
    }

    /// <summary>The owner takes a submitted booking back to change it.</summary>
    public void Withdraw()
    {
        if (Status != BookingStatus.Submitted)
        {
            throw new DomainRuleException("BOOKING_NOT_SUBMITTED", "Only a booking waiting for approval can be withdrawn.");
        }

        Status = BookingStatus.Draft;
        SubmittedOn = null;
    }

    public void SaveSetup(BookingSetup setup)
    {
        ArgumentNullException.ThrowIfNull(setup);
        if (Status != BookingStatus.Submitted)
        {
            throw new DomainRuleException("BOOKING_NOT_SUBMITTED", "Only a booking waiting for approval can be set up.");
        }

        SetupJson = JsonSerializer.Serialize(setup with { CustomerEdits = setup.CustomerEdits is null ? null : Clean(setup.CustomerEdits) }, Json);
    }

    /// <summary>What the approver still has to complete before approving.</summary>
    public IReadOnlyList<string> SetupProblems()
    {
        BookingSetup? setup = Setup;
        var problems = new List<string>();
        if (ExistingClientId is null && string.IsNullOrWhiteSpace(setup?.CustomerCode))
        {
            problems.Add("Give the new customer a code");
        }

        if (ExistingProjectId is null)
        {
            if ((setup?.DepartmentId ?? DepartmentId) is null)
            {
                problems.Add("Choose the project's department");
            }

            if (string.IsNullOrWhiteSpace(setup?.CategoryCode))
            {
                problems.Add("Choose the project category");
            }
        }

        if (setup?.Team.ProjectManagerEmployeeId is null)
        {
            problems.Add("Choose the project manager");
        }

        return problems;
    }

    public void Approve(Guid clientId, Guid projectId, IReadOnlyList<Guid> projectMilestoneIds, Guid? deciderEmployeeId, string? comment, DateTime now, decimal? valueUsd, decimal? valueInr)
    {
        ArgumentNullException.ThrowIfNull(projectMilestoneIds);
        EnsureSubmitted();
        List<BookingMilestone> milestones = [.. Milestones];
        if (projectMilestoneIds.Count != milestones.Count)
        {
            throw new InvalidOperationException("Every billing milestone needs its project milestone.");
        }

        MilestonesJson = JsonSerializer.Serialize(milestones.Select((milestone, index) => milestone with { ProjectMilestoneId = projectMilestoneIds[index] }).ToList(), Json);
        ClientId = clientId;
        ProjectId = projectId;
        ValueUsd = valueUsd;
        ValueInr = valueInr;
        Decide(BookingStatus.Approved, deciderEmployeeId, comment, now);
    }

    public void Return(Guid? deciderEmployeeId, string comment, DateTime now)
    {
        EnsureSubmitted();
        Decide(BookingStatus.Returned, deciderEmployeeId, Guard.NotNullOrWhiteSpace(comment), now);
    }

    public void Reject(Guid? deciderEmployeeId, string comment, DateTime now)
    {
        EnsureSubmitted();
        Decide(BookingStatus.Rejected, deciderEmployeeId, Guard.NotNullOrWhiteSpace(comment), now);
    }

    private void EnsureSubmitted()
    {
        if (Status != BookingStatus.Submitted)
        {
            throw new DomainRuleException("BOOKING_NOT_SUBMITTED", "This booking is not waiting for approval.");
        }
    }

    private void Decide(BookingStatus status, Guid? deciderEmployeeId, string? comment, DateTime now)
    {
        Status = status;
        DeciderEmployeeId = deciderEmployeeId;
        DecisionComment = Text(comment, 2000);
        DecidedOn = now;
    }

    /// <summary>Financial year (April start) by its starting year, and its quarter: April-June is Q1.</summary>
    public static (int Year, byte Quarter) FiscalPeriod(DateOnly date)
    {
        int year = date.Month >= 4 ? date.Year : date.Year - 1;
        byte quarter = (byte)(((date.Month + 8) % 12 / 3) + 1);
        return (year, quarter);
    }

    /// <summary>"2026-27/Q3/SEA_009": year, quarter, three letters of the customer and a running number per year.</summary>
    public static string ReferenceFor(DateOnly date, string customerName, int sequence)
    {
        (int year, byte quarter) = FiscalPeriod(date);
        string letters = new([.. (customerName ?? string.Empty).ToUpperInvariant().Where(char.IsAsciiLetter).Take(3)]);
        return string.Create(CultureInfo.InvariantCulture, $"{year}-{(year + 1) % 100:00}/Q{quarter}/{letters.PadRight(3, 'X')}_{sequence:000}");
    }

    private static BookingCustomer Clean(BookingCustomer customer) => customer with
    {
        Name = Guard.MaxLength(customer.Name?.Trim() ?? string.Empty, 200),
        Code = Text(customer.Code, 32)?.ToUpperInvariant(),
        Website = Text(customer.Website, 200),
        Address = Text(customer.Address, 500),
        City = Text(customer.City, 100),
        PostalCode = Text(customer.PostalCode, 20),
        Phone = Text(customer.Phone, 32),
    };

    private static string? Text(string? value, int max) => string.IsNullOrWhiteSpace(value) ? null : Guard.MaxLength(value.Trim(), max);
}

/// <summary>A file attached to a booking: a signed contract of a given type, or a document for delivery.</summary>
public sealed class BookingAttachment : AuditedAggregateRoot
{
    private BookingAttachment()
    {
        FileName = null!;
        ContentType = null!;
        StorageKey = null!;
    }

    public Guid BookingId { get; private set; }

    public AttachmentPurpose Purpose { get; private set; }

    /// <summary>For a signed contract: the document type (MSA, SOW, …) from master data.</summary>
    public string? DocumentTypeCode { get; private set; }

    public string FileName { get; private set; }

    public string ContentType { get; private set; }

    public long SizeBytes { get; private set; }

    public string StorageKey { get; private set; }

    public Guid? UploadedByEmployeeId { get; private set; }

    public static BookingAttachment Create(Guid id, Guid bookingId, AttachmentPurpose purpose, string? documentTypeCode, string fileName, string contentType, long sizeBytes, string storageKey, Guid? uploadedBy)
    {
        if (purpose == AttachmentPurpose.Contract && string.IsNullOrWhiteSpace(documentTypeCode))
        {
            throw new DomainRuleException("BOOKING_DOCUMENT_TYPE", "Say what kind of contract the file is.");
        }

        return new()
        {
            Id = id,
            BookingId = Guard.NotEmpty(bookingId),
            Purpose = purpose,
            DocumentTypeCode = purpose == AttachmentPurpose.Contract ? Guard.MaxLength(documentTypeCode!.Trim().ToUpperInvariant(), 64) : null,
            FileName = Guard.MaxLength(Guard.NotNullOrWhiteSpace(fileName), 260),
            ContentType = Guard.MaxLength(contentType, 100),
            SizeBytes = sizeBytes,
            StorageKey = Guard.MaxLength(storageKey, 400),
            UploadedByEmployeeId = uploadedBy,
        };
    }
}

/// <summary>Billing milestones for a T&amp;M booking: one per period between the start and end dates, billed as per actual.</summary>
public static class BillingCalendar
{
    public const int MaxPeriods = 260;

    public static IReadOnlyList<BookingMilestone> Generate(DateOnly start, DateOnly end, BillingPeriod period)
    {
        if (end < start)
        {
            throw new DomainRuleException("BOOKING_DATES", "The end date is before the start date.");
        }

        var milestones = new List<BookingMilestone>();
        if (period == BillingPeriod.OneTime)
        {
            milestones.Add(new BookingMilestone(Describe(start, end), null, MilestoneDueRule.MilestoneCompletion, end));
            return milestones;
        }

        DateOnly from = start;
        while (from <= end)
        {
            DateOnly to = period switch
            {
                BillingPeriod.Weekly => from.AddDays(6),
                BillingPeriod.Fortnightly => from.AddDays(13),
                _ => new DateOnly(from.Year, from.Month, DateTime.DaysInMonth(from.Year, from.Month)),
            };
            if (to > end)
            {
                to = end;
            }

            milestones.Add(new BookingMilestone(Describe(from, to), null, MilestoneDueRule.MilestoneCompletion, to));
            if (milestones.Count > MaxPeriods)
            {
                throw new DomainRuleException("BOOKING_TOO_MANY_PERIODS", "That is too many billing periods; choose a longer period or shorter dates.");
            }

            from = to.AddDays(1);
        }

        return milestones;
    }

    private static string Describe(DateOnly from, DateOnly to)
        => string.Create(CultureInfo.InvariantCulture, $"{from:MMM dd, yyyy} - {to:MMM dd, yyyy}");
}
