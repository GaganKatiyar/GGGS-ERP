using Gggs.Modules.Crm.Domain;

namespace Gggs.Modules.Crm.Application;

// ----- Email campaigns ------------------------------------------------------------------------------

/// <summary>A draft campaign email. <c>SendAt</c> is an instant (a time without a zone is the organisation's wall clock); <c>DailyAt</c> is "HH:mm" there.</summary>
public sealed record MessageBody(
    Guid? AudienceId,
    Guid? TemplateId,
    string? Subject,
    string? PreviewText,
    string? BodyHtml,
    MessageTiming Timing,
    DateTime? SendAt,
    int PerDay,
    string? DailyAt);

/// <summary>How many people are at each point of a send.</summary>
public sealed record RecipientCounts(int Total, int Waiting, int Sent, int NotSent, int Failed, int Skipped, int Opened, int Clicked, int Unsubscribed);

/// <summary>A field the email uses that some people cannot fill, and how many.</summary>
public sealed record FieldGap(string Field, int People);

public sealed record SenderView(string? FromName, string? FromAddress, string? ReplyTo, bool Delivers, bool IsPaused);

/// <summary>
/// An email campaign as its page shows it: the draft, who it will reach, and how the send is going.
/// Times are UTC instants, as everywhere in the API.
/// </summary>
public sealed record MessageView(
    Guid CampaignId,
    string Name,
    SendState State,
    Guid? AudienceId,
    string? AudienceName,
    Guid? TemplateId,
    string? Subject,
    string? PreviewText,
    string? BodyHtml,
    MessageTiming Timing,
    DateTime? SendAt,
    int PerDay,
    string DailyAt,
    IReadOnlyList<string> Missing,
    int WillGet,
    int WillSkip,
    IReadOnlyList<FieldGap> Gaps,
    RecipientCounts Counts,
    SenderView Sender,
    int DailyLimit,
    DateTime? StartedAt,
    DateTime? FinishedAt,
    DateTime? NextBatchAt);

public sealed record RecipientRow(
    Guid Id,
    string Email,
    string? Name,
    string? Company,
    RecipientStatus Status,
    DateTime? SentAt,
    DateTime? OpenedAt,
    DateTime? ClickedAt,
    int Opens,
    int Clicks,
    DateTime? UnsubscribedAt,
    string? Note);

public sealed record RecipientPage(IReadOnlyList<RecipientRow> Items, int Total, int Page, int PageSize);

public sealed record TestBody(string To);

public sealed record TestResult(bool Sent, string Message);

public sealed record CreatedId(Guid Id);

/// <summary>One email campaign's send, for the Campaigns list.</summary>
public sealed record CampaignSendRow(
    Guid CampaignId,
    SendState State,
    string? AudienceName,
    MessageTiming Timing,
    DateTime? SendAt,
    int PerDay,
    int Total,
    int Sent,
    int Opened,
    int Clicked,
    DateTime? StartedAt,
    DateTime? FinishedAt);

/// <summary>The last 30 days of marketing email, and every email campaign's send.</summary>
public sealed record MarketingSummary(int Sent30, int Opened30, int Clicked30, IReadOnlyList<CampaignSendRow> Campaigns);

// ----- Templates -----------------------------------------------------------------------------------

public sealed record TemplateItem(Guid Id, string Name, string? Description, string Subject, string? PreviewText, string BodyHtml, int UsedBy, DateTime UpdatedAt);

public sealed record TemplateBody(string Name, string? Description, string? Subject, string? PreviewText, string? BodyHtml);

// ----- Audiences -----------------------------------------------------------------------------------

public sealed record AudienceSummary(Guid Id, string Name, string? Description, AudienceFilter Filter, int People, int CanEmail, int Added);

/// <summary>Someone on an audience: from the CRM, added by hand or from a file. <c>Blocked</c> says why they are skipped.</summary>
public sealed record AudiencePersonRow(string Email, string? Name, string? Company, string? City, string From, Guid? PersonId, string? Blocked);

public sealed record AudiencePeople(AudienceSummary Audience, IReadOnlyList<AudiencePersonRow> People, bool Cut);

public sealed record PersonBody(string Email, string? FirstName, string? LastName, string? Company, string? City);

public sealed record PeopleImportResult(int Added, int AlreadyThere, int Suppressed, int Invalid);

// ----- Settings ------------------------------------------------------------------------------------

public sealed record MarketingSettingsView(string? FooterAddress, string DefaultFooter, int DailyLimit, SenderView Sender);

public sealed record MarketingSettingsBody(string? FooterAddress, int DailyLimit);
