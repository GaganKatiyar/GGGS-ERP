using System.Text.Json;
using Gggs.BuildingBlocks.Domain.Abstractions;
using Gggs.BuildingBlocks.Domain.Exceptions;
using Gggs.BuildingBlocks.Domain.Primitives;

namespace Gggs.Modules.Crm.Domain;

/// <summary>Where a company is on the way from a bought list to a paying customer.</summary>
public enum LifecycleStage
{
    Raw = 1,
    Verified = 2,
    Targeted = 3,
    Lead = 4,
    Opportunity = 5,
    Customer = 6,
    Churned = 7,
    Disqualified = 8,
}

/// <summary>
/// A company the CRM knows: a prospect from a list, a lead's employer, a customer. It is the one
/// record every lead, deal and ticket hangs off; once a booking for it is approved it also points at
/// the ERP customer the booking created (or matched), so the two are never kept twice.
/// </summary>
public sealed class CrmCompany : TenantAggregateRoot
{
    private CrmCompany()
    {
        Name = string.Empty;
        NameKey = string.Empty;
    }

    public string Name { get; private set; }

    /// <summary>The name reduced for matching companies without a website.</summary>
    public string NameKey { get; private set; }

    /// <summary>The website's domain: the strong key for spotting duplicates.</summary>
    public string? Domain { get; private set; }

    public string? Industry { get; private set; }

    public string? City { get; private set; }

    public string? Country { get; private set; }

    public int? EmployeeCount { get; private set; }

    public string? Phone { get; private set; }

    public string? LinkedIn { get; private set; }

    public string? Source { get; private set; }

    public string? Notes { get; private set; }

    public LifecycleStage Lifecycle { get; private set; }

    public Guid? OwnerEmployeeId { get; private set; }

    public Guid? TerritoryId { get; private set; }

    /// <summary>The ERP customer this company is, once there is one.</summary>
    public Guid? ClientId { get; private set; }

    /// <summary>When the customer's current contract comes up for renewal.</summary>
    public DateOnly? RenewalOn { get; private set; }

    public static CrmCompany Create(CompanyDetails details, LifecycleStage lifecycle, Guid? ownerEmployeeId)
    {
        var company = new CrmCompany { Lifecycle = Enum.IsDefined(lifecycle) ? lifecycle : LifecycleStage.Raw, OwnerEmployeeId = ownerEmployeeId };
        company.Update(details);
        return company;
    }

    public static CrmCompany ForCustomer(Guid clientId, string name, Guid? accountManagerEmployeeId)
    {
        CrmCompany company = Create(new CompanyDetails(name, null, null, null, null, null, null, null, "ERP customer", null, null), LifecycleStage.Customer, accountManagerEmployeeId);
        company.ClientId = clientId;
        return company;
    }

    public void Update(CompanyDetails details)
    {
        ArgumentNullException.ThrowIfNull(details);
        Name = Guard.MaxLength(Guard.NotNullOrWhiteSpace(details.Name).Trim(), 200);
        NameKey = CrmText.NameKey(Name);
        Domain = CrmText.Domain(details.Website);
        Industry = CrmText.Optional(details.Industry, 100);
        City = CrmText.Optional(details.City, 100);
        Country = CrmText.Optional(details.Country, 100);
        EmployeeCount = details.EmployeeCount is null or >= 0 ? details.EmployeeCount : throw new DomainRuleException("CRM_EMPLOYEES", "The number of employees cannot be negative.");
        Phone = CrmText.Optional(details.Phone, 50);
        LinkedIn = CrmText.Optional(details.LinkedIn, 300);
        Source = CrmText.Optional(details.Source, 100);
        Notes = CrmText.Optional(details.Notes, 2000);
        RenewalOn = details.RenewalOn;
    }

    /// <summary>Fills what the company does not have yet from an import row; never overwrites.</summary>
    public void Complete(CompanyDetails details)
    {
        Domain ??= CrmText.Domain(details.Website);
        Industry ??= CrmText.Optional(details.Industry, 100);
        City ??= CrmText.Optional(details.City, 100);
        Country ??= CrmText.Optional(details.Country, 100);
        EmployeeCount ??= details.EmployeeCount is >= 0 ? details.EmployeeCount : null;
        Phone ??= CrmText.Optional(details.Phone, 50);
        LinkedIn ??= CrmText.Optional(details.LinkedIn, 300);
    }

    public void SetLifecycle(LifecycleStage lifecycle)
    {
        if (!Enum.IsDefined(lifecycle))
        {
            throw new DomainRuleException("CRM_LIFECYCLE", "Unknown lifecycle stage.");
        }

        Lifecycle = lifecycle;
    }

    /// <summary>Moves the company forward to at least this stage; a customer or a closed record stays as it is.</summary>
    public void Advance(LifecycleStage atLeast)
    {
        if (Lifecycle < atLeast && Lifecycle < LifecycleStage.Customer)
        {
            Lifecycle = atLeast;
        }
    }

    public void Assign(Guid? ownerEmployeeId) => OwnerEmployeeId = ownerEmployeeId;

    public void PlaceIn(Guid? territoryId) => TerritoryId = territoryId;

    public void LinkCustomer(Guid clientId)
    {
        ClientId = Guard.NotEmpty(clientId);
        Lifecycle = LifecycleStage.Customer;
    }
}

/// <summary>What a person types about a company.</summary>
public sealed record CompanyDetails(
    string Name,
    string? Website,
    string? Industry,
    string? City,
    string? Country,
    int? EmployeeCount,
    string? Phone,
    string? LinkedIn,
    string? Source,
    string? Notes,
    DateOnly? RenewalOn);

/// <summary>A person at a company.</summary>
public sealed class CrmContact : TenantAggregateRoot
{
    private CrmContact()
    {
        Name = string.Empty;
    }

    public Guid CompanyId { get; private set; }

    public string Name { get; private set; }

    public string? Title { get; private set; }

    public string? Email { get; private set; }

    public string? Phone { get; private set; }

    public string? LinkedIn { get; private set; }

    public static CrmContact Create(Guid companyId, string name, string? title, string? email, string? phone, string? linkedIn)
    {
        var contact = new CrmContact { CompanyId = Guard.NotEmpty(companyId) };
        contact.Update(name, title, email, phone, linkedIn);
        return contact;
    }

    public void Update(string name, string? title, string? email, string? phone, string? linkedIn)
    {
        Name = Guard.MaxLength(Guard.NotNullOrWhiteSpace(name).Trim(), 200);
        Title = CrmText.Optional(title, 150);
        Email = CrmText.Email(email);
        Phone = CrmText.Optional(phone, 50);
        LinkedIn = CrmText.Optional(linkedIn, 300);
    }

    public void MoveTo(Guid companyId) => CompanyId = Guard.NotEmpty(companyId);
}

public enum LeadStatus
{
    New = 1,
    AttemptedContact = 2,
    Contacted = 3,
    Interested = 4,
    Qualified = 5,
    Nurturing = 6,
    Converted = 7,
    Disqualified = 8,
}

/// <summary>
/// Someone who may buy, worked until they are qualified into a deal or ruled out. A lead without an
/// owner waits in the inbound queue.
/// </summary>
public sealed class CrmLead : TenantAggregateRoot
{
    private CrmLead()
    {
        Name = string.Empty;
        SignalsJson = "[]";
    }

    public string Name { get; private set; }

    public string? Title { get; private set; }

    public string? Email { get; private set; }

    public string? Phone { get; private set; }

    public Guid? CompanyId { get; private set; }

    /// <summary>The company as given, for a lead not (yet) matched to a company record.</summary>
    public string? CompanyName { get; private set; }

    public LeadStatus Status { get; private set; }

    public string? Source { get; private set; }

    public Guid? CampaignId { get; private set; }

    public Guid? OwnerEmployeeId { get; private set; }

    /// <summary>What they asked for, in their words.</summary>
    public string? Message { get; private set; }

    public string SignalsJson { get; private set; }

    public Guid? DealId { get; private set; }

    public string? DisqualifyReason { get; private set; }

    public IReadOnlyList<string> Signals => JsonSerializer.Deserialize<List<string>>(SignalsJson) ?? [];

    public bool IsClosed => Status is LeadStatus.Converted or LeadStatus.Disqualified;

    public static CrmLead Create(LeadDetails details, Guid? ownerEmployeeId)
    {
        var lead = new CrmLead { Status = LeadStatus.New, OwnerEmployeeId = ownerEmployeeId };
        lead.Update(details);
        return lead;
    }

    public void Update(LeadDetails details)
    {
        ArgumentNullException.ThrowIfNull(details);
        Name = Guard.MaxLength(Guard.NotNullOrWhiteSpace(details.Name).Trim(), 200);
        Title = CrmText.Optional(details.Title, 150);
        Email = CrmText.Email(details.Email);
        Phone = CrmText.Optional(details.Phone, 50);
        CompanyId = details.CompanyId;
        CompanyName = CrmText.Optional(details.CompanyName, 200);
        Source = CrmText.Optional(details.Source, 100);
        CampaignId = details.CampaignId;
        Message = CrmText.Optional(details.Message, 2000);
    }

    public void LinkCompany(Guid companyId) => CompanyId = Guard.NotEmpty(companyId);

    public void Assign(Guid ownerEmployeeId)
    {
        OpenOrThrow();
        OwnerEmployeeId = Guard.NotEmpty(ownerEmployeeId);
    }

    public void SetStatus(LeadStatus status)
    {
        OpenOrThrow();
        if (status is LeadStatus.Converted or LeadStatus.Disqualified || !Enum.IsDefined(status))
        {
            throw new DomainRuleException("CRM_LEAD_STATUS", "Qualify the lead into a deal, or disqualify it with a reason.");
        }

        Status = status;
    }

    public void SetSignals(IEnumerable<string> signals)
        => SignalsJson = JsonSerializer.Serialize(signals.Select(signal => signal.Trim().ToLowerInvariant()).Where(signal => signal.Length is > 0 and <= 40).Distinct().Take(20).ToList());

    public void Disqualify(string reason)
    {
        OpenOrThrow();
        DisqualifyReason = Guard.MaxLength(Guard.NotNullOrWhiteSpace(reason).Trim(), 200);
        Status = LeadStatus.Disqualified;
    }

    public void Convert(Guid dealId)
    {
        OpenOrThrow();
        DealId = Guard.NotEmpty(dealId);
        Status = LeadStatus.Converted;
    }

    private void OpenOrThrow()
    {
        if (IsClosed)
        {
            throw new DomainRuleException("CRM_LEAD_CLOSED", "This lead is closed.");
        }
    }
}

public sealed record LeadDetails(
    string Name,
    string? Title,
    string? Email,
    string? Phone,
    Guid? CompanyId,
    string? CompanyName,
    string? Source,
    Guid? CampaignId,
    string? Message);

/// <summary>A deal: what we hope to sell a company, moving through the pipeline to won or lost.</summary>
public sealed class CrmDeal : TenantAggregateRoot
{
    private CrmDeal()
    {
        Name = string.Empty;
        Currency = "INR";
        CompetitorIdsJson = "[]";
    }

    public string Name { get; private set; }

    public Guid CompanyId { get; private set; }

    public Guid? ContactId { get; private set; }

    public Guid StageId { get; private set; }

    public decimal Amount { get; private set; }

    public string Currency { get; private set; }

    public DateOnly CloseOn { get; private set; }

    public Guid OwnerEmployeeId { get; private set; }

    public string? NextStep { get; private set; }

    public string? Source { get; private set; }

    public string? Description { get; private set; }

    public Guid? LeadId { get; private set; }

    public Guid? CampaignId { get; private set; }

    public DateTime StageChangedAt { get; private set; }

    /// <summary>The day it was won or lost.</summary>
    public DateOnly? ClosedOn { get; private set; }

    public string? LostReason { get; private set; }

    public Guid? LostToCompetitorId { get; private set; }

    public string CompetitorIdsJson { get; private set; }

    public Guid? BookingId { get; private set; }

    public string? BookingReference { get; private set; }

    /// <summary>The ERP customer and project the approved booking created.</summary>
    public Guid? ClientId { get; private set; }

    public Guid? ProjectId { get; private set; }

    public IReadOnlyList<Guid> CompetitorIds => JsonSerializer.Deserialize<List<Guid>>(CompetitorIdsJson) ?? [];

    public static CrmDeal Create(DealDetails details, Guid stageId, Guid ownerEmployeeId, Guid? leadId, DateTime now)
    {
        var deal = new CrmDeal { StageId = Guard.NotEmpty(stageId), OwnerEmployeeId = Guard.NotEmpty(ownerEmployeeId), LeadId = leadId, StageChangedAt = now };
        deal.Update(details);
        return deal;
    }

    public void Update(DealDetails details)
    {
        ArgumentNullException.ThrowIfNull(details);
        Name = Guard.MaxLength(Guard.NotNullOrWhiteSpace(details.Name).Trim(), 200);
        CompanyId = Guard.NotEmpty(details.CompanyId);
        ContactId = details.ContactId;
        Amount = details.Amount >= 0 ? decimal.Round(details.Amount, 2) : throw new DomainRuleException("CRM_DEAL_AMOUNT", "A deal's amount cannot be negative.");
        Currency = CrmText.Currency(details.Currency);
        CloseOn = details.CloseOn;
        NextStep = CrmText.Optional(details.NextStep, 500);
        Source = CrmText.Optional(details.Source, 100);
        Description = CrmText.Optional(details.Description, 2000);
        CampaignId = details.CampaignId;
        CompetitorIdsJson = JsonSerializer.Serialize((details.CompetitorIds ?? []).Distinct().Take(10).ToList());
    }

    public void Reassign(Guid ownerEmployeeId) => OwnerEmployeeId = Guard.NotEmpty(ownerEmployeeId);

    /// <summary>To another open stage; a closed deal is reopened.</summary>
    public void MoveTo(CrmStage stage, DateTime now)
    {
        ArgumentNullException.ThrowIfNull(stage);
        if (stage.Kind != StageKind.Open)
        {
            throw new DomainRuleException("CRM_DEAL_CLOSE", "Mark the deal won or lost instead.");
        }

        if (BookingId is not null)
        {
            throw new DomainRuleException("CRM_DEAL_BOOKED", "A booking has been recorded for this deal; it stays won.");
        }

        if (StageId != stage.Id)
        {
            StageId = stage.Id;
            StageChangedAt = now;
        }

        ClosedOn = null;
        LostReason = null;
        LostToCompetitorId = null;
    }

    public void Win(CrmStage won, DateOnly today, DateTime now)
    {
        ArgumentNullException.ThrowIfNull(won);
        if (won.Kind != StageKind.Won)
        {
            throw new DomainRuleException("CRM_DEAL_STAGE", "That is not the won stage.");
        }

        StageId = won.Id;
        StageChangedAt = now;
        ClosedOn = today;
        LostReason = null;
        LostToCompetitorId = null;
    }

    public void Lose(CrmStage lost, string reason, Guid? competitorId, DateOnly today, DateTime now)
    {
        ArgumentNullException.ThrowIfNull(lost);
        if (lost.Kind != StageKind.Lost)
        {
            throw new DomainRuleException("CRM_DEAL_STAGE", "That is not the lost stage.");
        }

        if (BookingId is not null)
        {
            throw new DomainRuleException("CRM_DEAL_BOOKED", "A booking has been recorded for this deal; withdraw it in Sales first.");
        }

        StageId = lost.Id;
        StageChangedAt = now;
        ClosedOn = today;
        LostReason = Guard.MaxLength(Guard.NotNullOrWhiteSpace(reason).Trim(), 100);
        LostToCompetitorId = competitorId;
        if (competitorId is { } id && !CompetitorIds.Contains(id))
        {
            CompetitorIdsJson = JsonSerializer.Serialize(CompetitorIds.Append(id).ToList());
        }
    }

    public void RecordBooking(Guid bookingId, string reference)
    {
        BookingId = Guard.NotEmpty(bookingId);
        BookingReference = Guard.MaxLength(Guard.NotNullOrWhiteSpace(reference).Trim(), 40);
    }

    public void BookingApproved(Guid clientId, Guid projectId)
    {
        ClientId = Guard.NotEmpty(clientId);
        ProjectId = Guard.NotEmpty(projectId);
    }
}

public sealed record DealDetails(
    string Name,
    Guid CompanyId,
    Guid? ContactId,
    decimal Amount,
    string Currency,
    DateOnly CloseOn,
    string? NextStep,
    string? Source,
    string? Description,
    Guid? CampaignId,
    IReadOnlyList<Guid>? CompetitorIds);

public enum ActivityKind
{
    Call = 1,
    Email = 2,
    Meeting = 3,
    Note = 4,
    Task = 5,

    /// <summary>Written by the CRM itself: a stage change, a win, a booking.</summary>
    Update = 9,
}

/// <summary>Something that happened, or a task to do, on a deal, lead or company.</summary>
public sealed class CrmActivity : TenantAggregateRoot
{
    private CrmActivity()
    {
        Text = string.Empty;
    }

    public ActivityKind Kind { get; private set; }

    public string Text { get; private set; }

    public Guid? DealId { get; private set; }

    public Guid? LeadId { get; private set; }

    public Guid? CompanyId { get; private set; }

    public Guid? ByEmployeeId { get; private set; }

    public DateTime At { get; private set; }

    /// <summary>For a task: who does it and by when.</summary>
    public Guid? AssigneeEmployeeId { get; private set; }

    public DateOnly? DueOn { get; private set; }

    public bool Done { get; private set; }

    public DateTime? DoneAt { get; private set; }

    public static CrmActivity Log(ActivityKind kind, string text, Guid? dealId, Guid? leadId, Guid? companyId, Guid? byEmployeeId, DateTime at)
    {
        if (!Enum.IsDefined(kind) || kind == ActivityKind.Task)
        {
            throw new DomainRuleException("CRM_ACTIVITY_KIND", "Log a call, email, meeting or note; add a task as a task.");
        }

        if (dealId is null && leadId is null && companyId is null)
        {
            throw new DomainRuleException("CRM_ACTIVITY_SUBJECT", "Say which deal, lead or company it is about.");
        }

        return new CrmActivity
        {
            Kind = kind,
            Text = Guard.MaxLength(Guard.NotNullOrWhiteSpace(text).Trim(), 2000),
            DealId = dealId,
            LeadId = leadId,
            CompanyId = companyId,
            ByEmployeeId = byEmployeeId,
            At = at,
            Done = true,
        };
    }

    public static CrmActivity NewTask(string text, Guid? dealId, Guid? leadId, Guid? companyId, Guid assigneeEmployeeId, DateOnly dueOn, Guid? byEmployeeId, DateTime at)
        => new()
        {
            Kind = ActivityKind.Task,
            Text = Guard.MaxLength(Guard.NotNullOrWhiteSpace(text).Trim(), 2000),
            DealId = dealId,
            LeadId = leadId,
            CompanyId = companyId,
            AssigneeEmployeeId = Guard.NotEmpty(assigneeEmployeeId),
            DueOn = dueOn,
            ByEmployeeId = byEmployeeId,
            At = at,
        };

    public void Complete(bool done, DateTime now)
    {
        if (Kind != ActivityKind.Task)
        {
            throw new DomainRuleException("CRM_ACTIVITY_NOT_TASK", "Only a task can be ticked off.");
        }

        Done = done;
        DoneAt = done ? now : null;
    }

    public void MoveTo(Guid? dealId, Guid? leadId, Guid? companyId)
    {
        DealId = dealId ?? DealId;
        LeadId = leadId ?? LeadId;
        CompanyId = companyId ?? CompanyId;
    }
}
