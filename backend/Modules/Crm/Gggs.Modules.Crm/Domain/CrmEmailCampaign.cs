using Gggs.BuildingBlocks.Domain.Abstractions;
using Gggs.BuildingBlocks.Domain.Exceptions;
using Gggs.BuildingBlocks.Domain.Primitives;

namespace Gggs.Modules.Crm.Domain;

/// <summary>When an email campaign goes out.</summary>
public enum MessageTiming
{
    /// <summary>Everyone, straight away.</summary>
    Now = 1,

    /// <summary>Everyone, once, at a set time.</summary>
    At = 2,

    /// <summary>A number of people each day at a set hour until everyone has it: right for big lists.</summary>
    Spread = 3,
}

public enum SendState
{
    Draft = 1,
    Scheduled = 2,
    Sending = 3,
    Paused = 4,
    Sent = 5,
    Stopped = 6,
}

/// <summary>What a draft campaign email says and when it goes; frozen once sending starts.</summary>
public sealed record MessageDraft(
    Guid? AudienceId,
    Guid? TemplateId,
    string? Subject,
    string? PreviewText,
    string? BodyHtml,
    MessageTiming Timing,
    DateTime? SendAt,
    int PerDay,
    TimeOnly DailyAt);

/// <summary>
/// The email of an email campaign: who it goes to, what it says, when, and how far the send has got.
/// One per campaign. Everything is frozen once it starts, so two halves of one send never say
/// different things.
/// </summary>
public sealed class CrmCampaignMessage : AuditedAggregateRoot
{
    public const int MostPerDay = 100_000;

    private CrmCampaignMessage()
    {
    }

    public Guid CampaignId { get; private set; }

    public Guid? AudienceId { get; private set; }

    /// <summary>The template the copy was taken from, for the record; the copy is the campaign's own.</summary>
    public Guid? TemplateId { get; private set; }

    public string? Subject { get; private set; }

    public string? PreviewText { get; private set; }

    public string? BodyHtml { get; private set; }

    public MessageTiming Timing { get; private set; }

    /// <summary>When an <see cref="MessageTiming.At"/> send goes, in UTC.</summary>
    public DateTime? SendAt { get; private set; }

    public int PerDay { get; private set; }

    /// <summary>The organisation's local hour a <see cref="MessageTiming.Spread"/> send releases each day's people.</summary>
    public TimeOnly DailyAt { get; private set; }

    public SendState State { get; private set; }

    public DateTime? StartedAt { get; private set; }

    public Guid? StartedBy { get; private set; }

    public DateTime? FinishedAt { get; private set; }

    /// <summary>The organisation's local day a spread send last released people on.</summary>
    public DateOnly? LastReleasedOn { get; private set; }

    public static CrmCampaignMessage For(Guid campaignId)
        => new() { CampaignId = Guard.NotEmpty(campaignId), Timing = MessageTiming.Now, PerDay = 300, DailyAt = new TimeOnly(10, 0), State = SendState.Draft };

    /// <summary>What still stops it from being sent, in words for the person; empty when it can go.</summary>
    public IReadOnlyList<string> Missing
    {
        get
        {
            List<string> missing = [];
            if (AudienceId is null)
            {
                missing.Add("who it goes to");
            }

            if (string.IsNullOrWhiteSpace(Subject))
            {
                missing.Add("a subject");
            }

            if (string.IsNullOrWhiteSpace(EmailHtml.Text(BodyHtml ?? string.Empty)))
            {
                missing.Add("the email itself");
            }

            if (Timing == MessageTiming.At && SendAt is null)
            {
                missing.Add("the date and time to send");
            }

            return missing;
        }
    }

    public void Edit(MessageDraft draft)
    {
        ArgumentNullException.ThrowIfNull(draft);
        if (State != SendState.Draft)
        {
            throw new DomainRuleException("CRM_CAMPAIGN_FROZEN", "This campaign has started, so its email can no longer change. Duplicate it to send something similar.");
        }

        if (draft.PerDay is < 1 or > MostPerDay)
        {
            throw new DomainRuleException("CRM_CAMPAIGN_PER_DAY", $"People per day runs from 1 to {MostPerDay:N0}.");
        }

        string? body = draft.BodyHtml is null ? null : EmailHtml.Clean(draft.BodyHtml);
        if (body is { Length: > 100_000 })
        {
            throw new DomainRuleException("CRM_CAMPAIGN_BODY", "The email is too long. Keep it under 100,000 characters.");
        }

        AudienceId = draft.AudienceId;
        TemplateId = draft.TemplateId;
        Subject = CrmText.Optional(draft.Subject, 300);
        PreviewText = CrmText.Optional(draft.PreviewText, 300);
        BodyHtml = string.IsNullOrWhiteSpace(body) ? null : body;
        Timing = Enum.IsDefined(draft.Timing) ? draft.Timing : MessageTiming.Now;
        SendAt = Timing == MessageTiming.At ? draft.SendAt : null;
        PerDay = draft.PerDay;
        DailyAt = draft.DailyAt;
    }

    /// <summary>Starts the send: scheduled when it has a time still ahead, otherwise sending now.</summary>
    public void Start(DateTime now, Guid? by)
    {
        if (State != SendState.Draft)
        {
            throw new DomainRuleException("CRM_CAMPAIGN_STARTED", "This campaign has already been sent or scheduled.");
        }

        if (Missing.Count > 0)
        {
            throw new DomainRuleException("CRM_CAMPAIGN_INCOMPLETE", $"Before it can go, the campaign needs {string.Join(", ", Missing)}.");
        }

        State = Timing == MessageTiming.At && SendAt > now ? SendState.Scheduled : SendState.Sending;
        StartedAt = now;
        StartedBy = by;
    }

    /// <summary>A scheduled send whose time has come starts sending.</summary>
    public bool BeginIfDue(DateTime now)
    {
        if (State == SendState.Scheduled && SendAt <= now)
        {
            State = SendState.Sending;
            return true;
        }

        return false;
    }

    /// <summary>Back to a draft: only a scheduled send that has not started can be taken back.</summary>
    public void CancelSchedule()
    {
        Require(State == SendState.Scheduled, "Only a scheduled campaign can be taken back to a draft.");
        State = SendState.Draft;
        StartedAt = null;
        StartedBy = null;
    }

    public void Pause()
    {
        Require(State == SendState.Sending, "Only a campaign that is sending can be paused.");
        State = SendState.Paused;
    }

    public void Resume()
    {
        Require(State == SendState.Paused, "Only a paused campaign can be resumed.");
        State = SendState.Sending;
    }

    /// <summary>Stops for good: whoever has not had it yet never will.</summary>
    public void Stop(DateTime now)
    {
        Require(State is SendState.Sending or SendState.Paused or SendState.Scheduled, "This campaign is not sending.");
        State = SendState.Stopped;
        FinishedAt = now;
    }

    public void Finish(DateTime now)
    {
        if (State == SendState.Sending)
        {
            State = SendState.Sent;
            FinishedAt = now;
        }
    }

    /// <summary>Failed emails sent again: a finished campaign is sending once more until they are through.</summary>
    public void Reopen()
    {
        if (State == SendState.Sent)
        {
            State = SendState.Sending;
            FinishedAt = null;
        }
    }

    public void Released(DateOnly localDay) => LastReleasedOn = localDay;

    /// <summary>A fresh draft with the same email, for "Duplicate".</summary>
    public CrmCampaignMessage CopyFor(Guid campaignId)
    {
        CrmCampaignMessage copy = For(campaignId);
        copy.AudienceId = AudienceId;
        copy.TemplateId = TemplateId;
        copy.Subject = Subject;
        copy.PreviewText = PreviewText;
        copy.BodyHtml = BodyHtml;
        copy.Timing = Timing == MessageTiming.At ? MessageTiming.Now : Timing;
        copy.PerDay = PerDay;
        copy.DailyAt = DailyAt;
        return copy;
    }

    private static void Require(bool condition, string message)
    {
        if (!condition)
        {
            throw new DomainRuleException("CRM_CAMPAIGN_STATE", message);
        }
    }
}

public enum RecipientStatus
{
    /// <summary>On the list, not yet released: a spread send keeps most people here.</summary>
    Waiting = 1,

    /// <summary>Released and due to go.</summary>
    Queued = 2,

    /// <summary>Claimed by the sender right now.</summary>
    Sending = 3,

    Sent = 4,

    /// <summary>No working mail connection: written to the server log, never delivered.</summary>
    NotSent = 5,

    Failed = 6,

    /// <summary>Never attempted: suppressed, unsubscribed, or the campaign was stopped.</summary>
    Skipped = 7,
}

/// <summary>
/// One person a campaign emails, and everything that happened to their email. The row is also the
/// answer to "has this person had this campaign": one per address per campaign, never two.
/// </summary>
public sealed class CrmCampaignRecipient : AuditedAggregateRoot
{
    public const int MostAttempts = 3;

    private CrmCampaignRecipient()
    {
        Email = string.Empty;
        Token = string.Empty;
    }

    public Guid CampaignId { get; private set; }

    public string Email { get; private set; }

    public string? FirstName { get; private set; }

    public string? LastName { get; private set; }

    public string? Company { get; private set; }

    public string? City { get; private set; }

    /// <summary>The CRM contact the person came from, when they did.</summary>
    public Guid? ContactId { get; private set; }

    public RecipientStatus Status { get; private set; }

    /// <summary>Why it was skipped or failed, in words.</summary>
    public string? Note { get; private set; }

    /// <summary>The random value in this email's tracking and unsubscribe links: who opened, who clicked.</summary>
    public string Token { get; private set; }

    public DateTime? ReleasedAt { get; private set; }

    public DateTime? ClaimedAt { get; private set; }

    public int Attempts { get; private set; }

    public DateTime? NextAttemptAt { get; private set; }

    public DateTime? SentAt { get; private set; }

    public DateTime? OpenedAt { get; private set; }

    public DateTime? ClickedAt { get; private set; }

    public int Opens { get; private set; }

    public int Clicks { get; private set; }

    public DateTime? UnsubscribedAt { get; private set; }

    public string FullName => string.Join(' ', new[] { FirstName, LastName }.Where(part => !string.IsNullOrWhiteSpace(part)));

    public static CrmCampaignRecipient Create(Guid campaignId, string email, string? firstName, string? lastName, string? company, string? city, Guid? contactId, string? blockedBecause)
        => new()
        {
            CampaignId = Guard.NotEmpty(campaignId),
            Email = Guard.MaxLength(Guard.NotNullOrWhiteSpace(email).Trim().ToLowerInvariant(), 256),
            FirstName = CrmText.Optional(firstName, 100),
            LastName = CrmText.Optional(lastName, 100),
            Company = CrmText.Optional(company, 200),
            City = CrmText.Optional(city, 100),
            ContactId = contactId,
            Status = blockedBecause is null ? RecipientStatus.Waiting : RecipientStatus.Skipped,
            Note = CrmText.Optional(blockedBecause, 300),
            Token = Guid.NewGuid().ToString("N"),
        };
}

/// <summary>Reusable copy to start a campaign email from. A campaign takes its own copy, so editing a template never changes one.</summary>
public sealed class CrmEmailTemplate : AuditedAggregateRoot
{
    private CrmEmailTemplate()
    {
        Name = string.Empty;
        Subject = string.Empty;
        BodyHtml = string.Empty;
    }

    public string Name { get; private set; }

    public string? Description { get; private set; }

    public string Subject { get; private set; }

    public string? PreviewText { get; private set; }

    public string BodyHtml { get; private set; }

    public static CrmEmailTemplate Create(string name, string? description, string? subject, string? previewText, string? bodyHtml)
    {
        var template = new CrmEmailTemplate();
        template.Update(name, description, subject, previewText, bodyHtml);
        return template;
    }

    public void Update(string name, string? description, string? subject, string? previewText, string? bodyHtml)
    {
        string body = EmailHtml.Clean(bodyHtml ?? string.Empty);
        if (body.Length > 100_000)
        {
            throw new DomainRuleException("CRM_TEMPLATE_BODY", "The template is too long. Keep it under 100,000 characters.");
        }

        Name = Guard.MaxLength(Guard.NotNullOrWhiteSpace(name).Trim(), 200);
        Description = CrmText.Optional(description, 500);
        Subject = CrmText.Optional(subject, 300) ?? string.Empty;
        PreviewText = CrmText.Optional(previewText, 300);
        BodyHtml = body;
    }
}

public enum AudiencePersonSource
{
    Manual = 1,
    File = 2,
}

/// <summary>Someone added to an audience by hand or from a file: people who are not in the CRM.</summary>
public sealed class CrmAudiencePerson : AuditedAggregateRoot
{
    private CrmAudiencePerson()
    {
        Email = string.Empty;
    }

    public Guid AudienceId { get; private set; }

    public string Email { get; private set; }

    public string? FirstName { get; private set; }

    public string? LastName { get; private set; }

    public string? Company { get; private set; }

    public string? City { get; private set; }

    public AudiencePersonSource Source { get; private set; }

    public static CrmAudiencePerson Create(Guid audienceId, string? email, string? firstName, string? lastName, string? company, string? city, AudiencePersonSource source)
        => new()
        {
            AudienceId = Guard.NotEmpty(audienceId),
            Email = CrmText.Email(email) ?? throw new DomainRuleException("CRM_PERSON_EMAIL", "Give an email address."),
            FirstName = CrmText.Optional(firstName, 100),
            LastName = CrmText.Optional(lastName, 100),
            Company = CrmText.Optional(company, 200),
            City = CrmText.Optional(city, 100),
            Source = source,
        };
}

/// <summary>The organisation's marketing email settings: set once.</summary>
public sealed class CrmMarketingSettings : AuditedAggregateRoot
{
    public const int DefaultDailyLimit = 1000;

    private CrmMarketingSettings()
    {
    }

    /// <summary>The company address at the bottom of every email; the company's own when empty.</summary>
    public string? FooterAddress { get; private set; }

    /// <summary>The most marketing emails a day, across every campaign. The rest go the next day.</summary>
    public int DailyLimit { get; private set; }

    public static CrmMarketingSettings Default() => new() { DailyLimit = DefaultDailyLimit };

    public void Update(string? footerAddress, int dailyLimit)
    {
        if (dailyLimit is < 1 or > CrmCampaignMessage.MostPerDay)
        {
            throw new DomainRuleException("CRM_MARKETING_LIMIT", $"The daily limit runs from 1 to {CrmCampaignMessage.MostPerDay:N0} emails.");
        }

        FooterAddress = CrmText.Optional(footerAddress, 500);
        DailyLimit = dailyLimit;
    }
}
