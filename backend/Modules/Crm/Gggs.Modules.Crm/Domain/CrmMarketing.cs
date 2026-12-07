using System.Text.Json;
using Gggs.BuildingBlocks.Domain.Abstractions;
using Gggs.BuildingBlocks.Domain.Exceptions;
using Gggs.BuildingBlocks.Domain.Primitives;

namespace Gggs.Modules.Crm.Domain;

public enum CampaignType
{
    Email = 1,
    ColdCall = 2,
    Event = 3,
    Webinar = 4,
    Advertising = 5,
    Content = 6,
    Partner = 7,
    Other = 9,
}

public enum CampaignStatus
{
    Planned = 1,
    Active = 2,
    Paused = 3,
    Completed = 4,
}

/// <summary>
/// A marketing campaign. The leads and deals it brought are counted from the records that name it;
/// reach, opens and clicks are what the team records from the channel it ran on.
/// </summary>
public sealed class CrmCampaign : AuditedAggregateRoot
{
    private CrmCampaign()
    {
        Name = string.Empty;
    }

    public string Name { get; private set; }

    public CampaignType Type { get; private set; }

    public CampaignStatus Status { get; private set; }

    public Guid? OwnerEmployeeId { get; private set; }

    public DateOnly? StartOn { get; private set; }

    public DateOnly? EndOn { get; private set; }

    public decimal Budget { get; private set; }

    public int Reached { get; private set; }

    public int Opened { get; private set; }

    public int Clicked { get; private set; }

    public string? Description { get; private set; }

    public static CrmCampaign Create(CampaignDetails details)
    {
        var campaign = new CrmCampaign();
        campaign.Update(details);
        return campaign;
    }

    public void Update(CampaignDetails details)
    {
        ArgumentNullException.ThrowIfNull(details);
        if (details.Budget < 0 || details.Reached < 0 || details.Opened < 0 || details.Clicked < 0)
        {
            throw new DomainRuleException("CRM_CAMPAIGN_NUMBERS", "Budget and counts cannot be negative.");
        }

        if (details.StartOn is { } start && details.EndOn is { } end && end < start)
        {
            throw new DomainRuleException("CRM_CAMPAIGN_DATES", "A campaign cannot end before it starts.");
        }

        Name = Guard.MaxLength(Guard.NotNullOrWhiteSpace(details.Name).Trim(), 200);
        Type = Enum.IsDefined(details.Type) ? details.Type : CampaignType.Other;
        Status = Enum.IsDefined(details.Status) ? details.Status : CampaignStatus.Planned;
        OwnerEmployeeId = details.OwnerEmployeeId;
        StartOn = details.StartOn;
        EndOn = details.EndOn;
        Budget = decimal.Round(details.Budget, 2);
        Reached = details.Reached;
        Opened = details.Opened;
        Clicked = details.Clicked;
        Description = CrmText.Optional(details.Description, 2000);
    }
}

public sealed record CampaignDetails(
    string Name,
    CampaignType Type,
    CampaignStatus Status,
    Guid? OwnerEmployeeId,
    DateOnly? StartOn,
    DateOnly? EndOn,
    decimal Budget,
    int Reached,
    int Opened,
    int Clicked,
    string? Description);

/// <summary>Who an audience takes in. Every part that is set must match; empty lists match all.</summary>
public sealed record AudienceFilter(
    IReadOnlyList<string> Industries,
    IReadOnlyList<LifecycleStage> Lifecycles,
    string? TitleContains,
    string? City,
    bool PeopleOnly = false);

/// <summary>A saved segment of contacts, counted live and never including anyone suppressed.</summary>
public sealed class CrmAudience : AuditedAggregateRoot
{
    private CrmAudience()
    {
        Name = string.Empty;
        FilterJson = "{}";
    }

    public string Name { get; private set; }

    public string? Description { get; private set; }

    public string FilterJson { get; private set; }

    public AudienceFilter Filter => JsonSerializer.Deserialize<AudienceFilter>(FilterJson) ?? new AudienceFilter([], [], null, null);

    public static CrmAudience Create(string name, string? description, AudienceFilter filter)
    {
        var audience = new CrmAudience();
        audience.Update(name, description, filter);
        return audience;
    }

    public void Update(string name, string? description, AudienceFilter filter)
    {
        ArgumentNullException.ThrowIfNull(filter);
        Name = Guard.MaxLength(Guard.NotNullOrWhiteSpace(name).Trim(), 200);
        Description = CrmText.Optional(description, 1000);
        var clean = new AudienceFilter(
            [.. (filter.Industries ?? []).Where(value => !string.IsNullOrWhiteSpace(value)).Select(value => value.Trim()).Distinct(StringComparer.OrdinalIgnoreCase).Take(30)],
            [.. (filter.Lifecycles ?? []).Where(Enum.IsDefined).Distinct()],
            CrmText.Optional(filter.TitleContains, 200),
            CrmText.Optional(filter.City, 100),
            filter.PeopleOnly);
        FilterJson = JsonSerializer.Serialize(clean);
    }
}

public enum SequenceStepKind
{
    Email = 1,
    Call = 2,
    LinkedIn = 3,
    Task = 4,
}

/// <summary>One touch of a sequence, so many days after the lead joins it.</summary>
public sealed record SequenceStep(int Day, SequenceStepKind Kind, string Text);

/// <summary>
/// A cadence of touches for a lead. Each day the CRM turns due steps into tasks for the lead's owner;
/// a lead leaves the sequence when they reply.
/// </summary>
public sealed class CrmSequence : AuditedAggregateRoot
{
    private CrmSequence()
    {
        Name = string.Empty;
        StepsJson = "[]";
    }

    public string Name { get; private set; }

    public string? Description { get; private set; }

    public string StepsJson { get; private set; }

    public IReadOnlyList<SequenceStep> Steps => JsonSerializer.Deserialize<List<SequenceStep>>(StepsJson) ?? [];

    public static CrmSequence Create(string name, string? description, IReadOnlyList<SequenceStep> steps, bool active)
    {
        var sequence = new CrmSequence();
        sequence.Update(name, description, steps, active);
        return sequence;
    }

    public void Update(string name, string? description, IReadOnlyList<SequenceStep> steps, bool active)
    {
        ArgumentNullException.ThrowIfNull(steps);
        if (steps.Count is 0 or > 20 || steps.Any(step => step.Day is < 0 or > 365 || !Enum.IsDefined(step.Kind) || string.IsNullOrWhiteSpace(step.Text) || step.Text.Trim().Length > 500))
        {
            throw new DomainRuleException("CRM_SEQUENCE_STEPS", "A sequence has 1 to 20 steps, each on day 0 to 365 with what to do.");
        }

        Name = Guard.MaxLength(Guard.NotNullOrWhiteSpace(name).Trim(), 200);
        Description = CrmText.Optional(description, 1000);
        StepsJson = JsonSerializer.Serialize(steps.OrderBy(step => step.Day).Select(step => step with { Text = step.Text.Trim() }).ToList());
        IsActive = active;
    }
}

public enum EnrollmentStatus
{
    Active = 1,
    Replied = 2,
    Finished = 3,
    Stopped = 4,
}

/// <summary>A lead going through a sequence.</summary>
public sealed class CrmSequenceEnrollment : AuditedAggregateRoot
{
    private CrmSequenceEnrollment()
    {
    }

    public Guid SequenceId { get; private set; }

    public Guid LeadId { get; private set; }

    public DateOnly StartedOn { get; private set; }

    /// <summary>The next step to turn into a task.</summary>
    public int NextStep { get; private set; }

    public EnrollmentStatus Status { get; private set; }

    public static CrmSequenceEnrollment Start(Guid sequenceId, Guid leadId, DateOnly today)
        => new() { SequenceId = Guard.NotEmpty(sequenceId), LeadId = Guard.NotEmpty(leadId), StartedOn = today, Status = EnrollmentStatus.Active };

    /// <summary>The steps due by today, moving past them; finishes after the last.</summary>
    public IReadOnlyList<SequenceStep> TakeDue(IReadOnlyList<SequenceStep> steps, DateOnly today)
    {
        ArgumentNullException.ThrowIfNull(steps);
        List<SequenceStep> due = [];
        if (Status != EnrollmentStatus.Active)
        {
            return due;
        }

        while (NextStep < steps.Count && StartedOn.AddDays(steps[NextStep].Day) <= today)
        {
            due.Add(steps[NextStep]);
            NextStep++;
        }

        if (NextStep >= steps.Count)
        {
            Status = EnrollmentStatus.Finished;
        }

        return due;
    }

    public void End(EnrollmentStatus status)
    {
        if (Status == EnrollmentStatus.Active && status is EnrollmentStatus.Replied or EnrollmentStatus.Stopped)
        {
            Status = status;
        }
    }
}

/// <summary>An email address or whole domain no campaign or sequence may reach.</summary>
public sealed class CrmSuppression : AuditedAggregateRoot
{
    private CrmSuppression()
    {
        Value = string.Empty;
        Reason = string.Empty;
    }

    public string Value { get; private set; }

    public string Reason { get; private set; }

    /// <summary>Where it came from: the campaign someone unsubscribed from or whose email bounced.</summary>
    public string? Source { get; private set; }

    /// <summary>What the system writes when someone clicks unsubscribe. Only that person can undo it.</summary>
    public const string Unsubscribed = "Unsubscribed";

    /// <summary>What the system writes when a mail server says the mailbox does not exist.</summary>
    public const string Bounced = "Bounced";

    /// <summary>An unsubscribe is the person's own request: nobody here may take it back.</summary>
    public bool IsPermanent => Reason == Unsubscribed;

    public static CrmSuppression Create(string value, string reason, string? source = null)
    {
        string text = Guard.NotNullOrWhiteSpace(value).Trim().ToLowerInvariant();
        string normalised = text.Contains('@', StringComparison.Ordinal)
            ? CrmText.Email(text)!
            : CrmText.Domain(text) ?? throw new DomainRuleException("CRM_SUPPRESSION", "Give an email address or a domain such as example.com.");
        return new CrmSuppression { Value = normalised, Reason = Guard.MaxLength(Guard.NotNullOrWhiteSpace(reason).Trim(), 100), Source = CrmText.Optional(source, 200) };
    }

    public bool Blocks(string? email)
        => !string.IsNullOrWhiteSpace(email) && (string.Equals(Value, email.Trim(), StringComparison.OrdinalIgnoreCase) || (!Value.Contains('@', StringComparison.Ordinal) && string.Equals(Value, CrmText.Domain(email), StringComparison.OrdinalIgnoreCase)));
}

