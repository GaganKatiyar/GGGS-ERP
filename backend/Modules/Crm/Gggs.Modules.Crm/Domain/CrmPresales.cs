using System.Text.Json;
using Gggs.BuildingBlocks.Domain.Abstractions;
using Gggs.BuildingBlocks.Domain.Exceptions;
using Gggs.BuildingBlocks.Domain.Primitives;

namespace Gggs.Modules.Crm.Domain;

public enum PresalesStatus
{
    New = 1,
    Assigned = 2,
    InAnalysis = 3,
    WaitingOnCustomer = 4,
    SolutionDesign = 5,
    Estimation = 6,
    DemoOrPoc = 7,
    Completed = 8,
    Cancelled = 9,
}

/// <summary>A rep asking presales for help on a deal: understand the need, design it, estimate it.</summary>
public sealed class CrmPresalesRequest : AuditedAggregateRoot
{
    private CrmPresalesRequest()
    {
        Title = string.Empty;
    }

    public Guid DealId { get; private set; }

    public string Title { get; private set; }

    public string? Requirements { get; private set; }

    public PresalesStatus Status { get; private set; }

    public TicketPriority Priority { get; private set; }

    public Guid? OwnerEmployeeId { get; private set; }

    public Guid? RequestedByEmployeeId { get; private set; }

    public DateOnly? DueOn { get; private set; }

    public static CrmPresalesRequest Create(Guid dealId, string title, string? requirements, TicketPriority priority, Guid? ownerEmployeeId, DateOnly? dueOn, Guid? requestedBy)
    {
        var request = new CrmPresalesRequest { DealId = Guard.NotEmpty(dealId), RequestedByEmployeeId = requestedBy, Status = PresalesStatus.New };
        request.Update(title, requirements, priority, ownerEmployeeId, dueOn);
        return request;
    }

    public void Update(string title, string? requirements, TicketPriority priority, Guid? ownerEmployeeId, DateOnly? dueOn)
    {
        Title = Guard.MaxLength(Guard.NotNullOrWhiteSpace(title).Trim(), 200);
        Requirements = CrmText.Optional(requirements, 4000);
        Priority = Enum.IsDefined(priority) ? priority : TicketPriority.Normal;
        if (ownerEmployeeId is not null && Status == PresalesStatus.New)
        {
            Status = PresalesStatus.Assigned;
        }

        OwnerEmployeeId = ownerEmployeeId;
        DueOn = dueOn;
    }

    public void SetStatus(PresalesStatus status) => Status = Enum.IsDefined(status) ? status : throw new DomainRuleException("CRM_PRESALES_STATUS", "Unknown status.");
}

public enum EstimateStatus
{
    Draft = 1,
    Submitted = 2,
    Approved = 3,
    Rejected = 4,
    Superseded = 5,
}

/// <summary>One role on an estimate: hours at a rate.</summary>
public sealed record EstimateLine(string Role, decimal Hours, decimal Rate)
{
    public decimal Cost => decimal.Round(Hours * Rate, 2);
}

/// <summary>
/// Presales' effort estimate for a deal: roles, hours and rates, plus contingency and margin, giving
/// the price. Submitted for approval through Workflow; a new version supersedes the last.
/// </summary>
public sealed class CrmEstimate : AuditedAggregateRoot
{
    private CrmEstimate()
    {
        LinesJson = "[]";
    }

    public Guid DealId { get; private set; }

    public int Version { get; private set; }

    public EstimateStatus Status { get; private set; }

    public decimal ContingencyPercent { get; private set; }

    public decimal MarginPercent { get; private set; }

    public string LinesJson { get; private set; }

    public string? Assumptions { get; private set; }

    public Guid? WorkflowInstanceId { get; private set; }

    public IReadOnlyList<EstimateLine> Lines => JsonSerializer.Deserialize<List<EstimateLine>>(LinesJson) ?? [];

    public decimal Hours => Lines.Sum(line => line.Hours);

    public decimal Cost => Lines.Sum(line => line.Cost);

    /// <summary>Cost, plus contingency, plus margin on that.</summary>
    public decimal Price => decimal.Round(Cost * (1 + (ContingencyPercent / 100m)) * (1 + (MarginPercent / 100m)), 0);

    public bool IsEditable => Status is EstimateStatus.Draft or EstimateStatus.Rejected;

    public static CrmEstimate Create(Guid dealId, int version, IReadOnlyList<EstimateLine> lines, decimal contingencyPercent, decimal marginPercent, string? assumptions)
    {
        var estimate = new CrmEstimate { DealId = Guard.NotEmpty(dealId), Version = version, Status = EstimateStatus.Draft };
        estimate.Update(lines, contingencyPercent, marginPercent, assumptions);
        return estimate;
    }

    public void Update(IReadOnlyList<EstimateLine> lines, decimal contingencyPercent, decimal marginPercent, string? assumptions)
    {
        if (!IsEditable)
        {
            throw new DomainRuleException("CRM_ESTIMATE_LOCKED", "A submitted or approved estimate cannot change; start a new version.");
        }

        ArgumentNullException.ThrowIfNull(lines);
        if (lines.Count > 60 || lines.Any(line => string.IsNullOrWhiteSpace(line.Role) || line.Role.Trim().Length > 100 || line.Hours < 0 || line.Rate < 0 || line.Hours > 1_000_000))
        {
            throw new DomainRuleException("CRM_ESTIMATE_LINES", "Each line needs a role, and hours and a rate that are not negative.");
        }

        if (contingencyPercent is < 0 or > 100 || marginPercent is < -50 or > 300)
        {
            throw new DomainRuleException("CRM_ESTIMATE_PERCENT", "Contingency runs 0 to 100% and margin -50 to 300%.");
        }

        LinesJson = JsonSerializer.Serialize(lines.Select(line => new EstimateLine(line.Role.Trim(), decimal.Round(line.Hours, 2), decimal.Round(line.Rate, 2))).ToList());
        ContingencyPercent = contingencyPercent;
        MarginPercent = marginPercent;
        Assumptions = CrmText.Optional(assumptions, 4000);
        Status = EstimateStatus.Draft;
    }

    public void Submit()
    {
        if (!IsEditable || Lines.Count == 0)
        {
            throw new DomainRuleException("CRM_ESTIMATE_SUBMIT", "Add at least one role to a draft estimate before submitting it.");
        }

        Status = EstimateStatus.Submitted;
    }

    public void AwaitApproval(Guid workflowInstanceId) => WorkflowInstanceId = workflowInstanceId;

    public void Decide(bool approved)
    {
        if (Status == EstimateStatus.Submitted)
        {
            Status = approved ? EstimateStatus.Approved : EstimateStatus.Rejected;
        }
    }

    public void Supersede() => Status = EstimateStatus.Superseded;
}

public enum ProposalStatus
{
    Draft = 1,
    InReview = 2,
    Approved = 3,
    Sent = 4,
    Accepted = 5,
    Declined = 6,
    Expired = 7,
}

/// <summary>
/// The offer we send: scope, price (from an estimate or typed in) and discount. A discount above the
/// organisation's limit needs approval through Workflow before it can be sent.
/// </summary>
public sealed class CrmProposal : AuditedAggregateRoot
{
    private CrmProposal()
    {
        Title = string.Empty;
        Currency = "INR";
    }

    public Guid DealId { get; private set; }

    public int Version { get; private set; }

    public string Title { get; private set; }

    public ProposalStatus Status { get; private set; }

    public Guid? EstimateId { get; private set; }

    /// <summary>The price before discount.</summary>
    public decimal GrossAmount { get; private set; }

    public string Currency { get; private set; }

    public decimal DiscountPercent { get; private set; }

    public DateOnly ValidUntil { get; private set; }

    public string? Scope { get; private set; }

    public string? Terms { get; private set; }

    public Guid? WorkflowInstanceId { get; private set; }

    public DateOnly? SentOn { get; private set; }

    public decimal NetAmount => decimal.Round(GrossAmount * (1 - (DiscountPercent / 100m)), 2);

    public bool IsEditable => Status is ProposalStatus.Draft;

    public static CrmProposal Create(Guid dealId, int version, ProposalDetails details)
    {
        var proposal = new CrmProposal { DealId = Guard.NotEmpty(dealId), Version = version, Status = ProposalStatus.Draft };
        proposal.Update(details);
        return proposal;
    }

    public void Update(ProposalDetails details)
    {
        ArgumentNullException.ThrowIfNull(details);
        if (!IsEditable)
        {
            throw new DomainRuleException("CRM_PROPOSAL_LOCKED", "Only a draft proposal can change; start a new version.");
        }

        if (details.GrossAmount < 0 || details.DiscountPercent is < 0 or > 90)
        {
            throw new DomainRuleException("CRM_PROPOSAL_AMOUNT", "The price cannot be negative and the discount runs 0 to 90%.");
        }

        Title = Guard.MaxLength(Guard.NotNullOrWhiteSpace(details.Title).Trim(), 200);
        EstimateId = details.EstimateId;
        GrossAmount = decimal.Round(details.GrossAmount, 2);
        Currency = CrmText.Currency(details.Currency);
        DiscountPercent = decimal.Round(details.DiscountPercent, 2);
        ValidUntil = details.ValidUntil;
        Scope = CrmText.Optional(details.Scope, 8000);
        Terms = CrmText.Optional(details.Terms, 4000);
    }

    /// <summary>Within the limit it is approved at once; above it, it waits for the approvers.</summary>
    public void Submit(bool needsApproval)
    {
        if (Status != ProposalStatus.Draft)
        {
            throw new DomainRuleException("CRM_PROPOSAL_SUBMIT", "Only a draft proposal can be sent for approval.");
        }

        Status = needsApproval ? ProposalStatus.InReview : ProposalStatus.Approved;
    }

    public void AwaitApproval(Guid workflowInstanceId) => WorkflowInstanceId = workflowInstanceId;

    public void Decide(bool approved)
    {
        if (Status == ProposalStatus.InReview)
        {
            Status = approved ? ProposalStatus.Approved : ProposalStatus.Draft;
        }
    }

    public void MarkSent(DateOnly today)
    {
        if (Status != ProposalStatus.Approved)
        {
            throw new DomainRuleException("CRM_PROPOSAL_SEND", "Only an approved proposal can be sent.");
        }

        Status = ProposalStatus.Sent;
        SentOn = today;
    }

    public void Answer(bool accepted)
    {
        if (Status != ProposalStatus.Sent)
        {
            throw new DomainRuleException("CRM_PROPOSAL_ANSWER", "The customer answers a proposal that has been sent.");
        }

        Status = accepted ? ProposalStatus.Accepted : ProposalStatus.Declined;
    }

    public void Expire() => Status = ProposalStatus.Expired;
}

public sealed record ProposalDetails(string Title, Guid? EstimateId, decimal GrossAmount, string Currency, decimal DiscountPercent, DateOnly ValidUntil, string? Scope, string? Terms);

public enum HandoverStatus
{
    Draft = 1,
    InProgress = 2,
    Accepted = 3,
}

/// <summary>One step of the handover checklist.</summary>
public sealed record HandoverItem(string Text, bool Done, string? Note);

/// <summary>
/// Handing a won deal to delivery: a checklist that ends with delivery accepting it. The customer and
/// project themselves come from approving the deal's Sales booking.
/// </summary>
public sealed class CrmHandover : AuditedAggregateRoot
{
    public static readonly IReadOnlyList<string> DefaultItems =
    [
        "Statement of work or contract signed",
        "Kick-off date agreed with the customer",
        "Booking approved in Sales (creates the customer and project)",
        "Project manager named on the booking",
        "Team requested in Resources",
        "Billing milestones checked against the proposal",
    ];

    private CrmHandover()
    {
        ItemsJson = "[]";
    }

    public Guid DealId { get; private set; }

    public HandoverStatus Status { get; private set; }

    public string ItemsJson { get; private set; }

    public DateOnly? KickoffOn { get; private set; }

    public string? NotesToDelivery { get; private set; }

    public Guid? AcceptedByEmployeeId { get; private set; }

    public DateTime? AcceptedAt { get; private set; }

    public IReadOnlyList<HandoverItem> Items => JsonSerializer.Deserialize<List<HandoverItem>>(ItemsJson) ?? [];

    public static CrmHandover Start(Guid dealId)
        => new()
        {
            DealId = Guard.NotEmpty(dealId),
            Status = HandoverStatus.Draft,
            ItemsJson = JsonSerializer.Serialize(DefaultItems.Select(text => new HandoverItem(text, false, null)).ToList()),
        };

    public void Update(IReadOnlyList<HandoverItem> items, DateOnly? kickoffOn, string? notesToDelivery)
    {
        ArgumentNullException.ThrowIfNull(items);
        if (Status == HandoverStatus.Accepted)
        {
            throw new DomainRuleException("CRM_HANDOVER_ACCEPTED", "Delivery has accepted this handover.");
        }

        if (items.Count is 0 or > 30 || items.Any(item => string.IsNullOrWhiteSpace(item.Text) || item.Text.Trim().Length > 200))
        {
            throw new DomainRuleException("CRM_HANDOVER_ITEMS", "Each checklist item needs its text.");
        }

        ItemsJson = JsonSerializer.Serialize(items.Select(item => new HandoverItem(item.Text.Trim(), item.Done, CrmText.Optional(item.Note, 300))).ToList());
        KickoffOn = kickoffOn;
        NotesToDelivery = CrmText.Optional(notesToDelivery, 4000);
        Status = items.Any(item => item.Done) ? HandoverStatus.InProgress : HandoverStatus.Draft;
    }

    /// <summary>The booking item ticks itself once the booking is approved.</summary>
    public void MarkBookingApproved()
    {
        List<HandoverItem> items = [.. Items];
        int index = items.FindIndex(item => item.Text.StartsWith("Booking approved", StringComparison.Ordinal));
        if (index >= 0 && !items[index].Done && Status != HandoverStatus.Accepted)
        {
            items[index] = items[index] with { Done = true };
            ItemsJson = JsonSerializer.Serialize(items);
            Status = HandoverStatus.InProgress;
        }
    }

    public void Accept(Guid? byEmployeeId, DateTime now)
    {
        if (Items.Any(item => !item.Done))
        {
            throw new DomainRuleException("CRM_HANDOVER_OPEN", "Tick every item on the checklist first.");
        }

        Status = HandoverStatus.Accepted;
        AcceptedByEmployeeId = byEmployeeId;
        AcceptedAt = now;
    }
}
