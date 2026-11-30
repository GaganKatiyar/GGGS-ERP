using Gggs.Modules.Crm.Domain;

namespace Gggs.Modules.Crm.Application;

// ----- Shared -------------------------------------------------------------------------------------

public sealed record NamedItem(Guid Id, string Name);

public sealed record CountOf<T>(T Key, int Count);

public sealed record ScoreLine(string Label, int Points);

public sealed record SignalOption(string Code, string Label);

/// <summary>Everything the CRM's forms pick from, in one call.</summary>
public sealed record CrmOptions(
    CrmSettingsView Settings,
    IReadOnlyList<StageItem> Stages,
    IReadOnlyList<NamedItem> Competitors,
    IReadOnlyList<NamedItem> Campaigns,
    IReadOnlyList<NamedItem> Sequences,
    IReadOnlyList<TerritoryItem> Territories,
    IReadOnlyList<SignalOption> Signals,
    IReadOnlyList<string> Industries,
    IReadOnlyList<string> Sources,
    IReadOnlyList<string> LostReasons);

// ----- Set-up -------------------------------------------------------------------------------------

public sealed record CrmSettingsView(int HotThreshold, decimal DiscountLimitPercent, string Currency, int FiscalYearStartMonth);

public sealed record StageItem(Guid Id, string Name, int Probability, string Colour, int SortOrder, StageKind Kind, int DealCount);

public sealed record StageBody(Guid? Id, string Name, int Probability, string Colour, StageKind Kind);

public sealed record ScoringRuleItem(Guid? Id, ScoringRuleKind Kind, string Label, string? Value, int Points, bool Enabled);

public sealed record ScoringView(int HotThreshold, IReadOnlyList<ScoringRuleItem> Rules);

public sealed record TerritoryItem(Guid Id, string Name, string Covers, Guid? OwnerEmployeeId, string? OwnerName, int CompanyCount);

public sealed record TerritoryBody(string Name, string? Covers, Guid? OwnerEmployeeId);

public sealed record SlaItem(TicketPriority Priority, int FirstResponseMinutes, int ResolutionMinutes, bool BusinessHoursOnly);

public sealed record TargetBody(Guid OwnerEmployeeId, int Year, int Quarter, decimal Amount);

// ----- Companies ----------------------------------------------------------------------------------

public sealed record CompanyQuery(string? Q, LifecycleStage? Lifecycle, Guid? OwnerId, Guid? TerritoryId);

public sealed record CompanyRow(
    Guid Id,
    string Name,
    string? Domain,
    string? Industry,
    string? City,
    LifecycleStage Lifecycle,
    Guid? OwnerEmployeeId,
    string? OwnerName,
    Guid? TerritoryId,
    string? TerritoryName,
    int Contacts,
    int OpenDeals,
    decimal OpenAmount,
    Guid? ClientId);

public sealed record CompanyList(IReadOnlyList<CompanyRow> Items, IReadOnlyList<CountOf<LifecycleStage>> Counts, int Total, string Currency);

public sealed record ContactItem(Guid Id, Guid CompanyId, string Name, string? Title, string? Email, string? Phone, string? LinkedIn);

public sealed record HealthItem(
    Guid CompanyId,
    string Name,
    int Score,
    decimal Arr,
    string Currency,
    DateOnly? RenewalOn,
    int OpenTickets,
    int Breaches,
    DateOnly? LastActivityOn,
    IReadOnlyList<string> Signals,
    Guid? OwnerEmployeeId,
    string? OwnerName);

public sealed record CompanyDetail(
    CompanyRow Row,
    string? Country,
    int? EmployeeCount,
    string? Phone,
    string? LinkedIn,
    string? Source,
    string? Notes,
    DateOnly? RenewalOn,
    IReadOnlyList<ContactItem> Contacts,
    IReadOnlyList<DealRow> Deals,
    IReadOnlyList<LeadRow> Leads,
    IReadOnlyList<TicketRow> Tickets,
    IReadOnlyList<ActivityItem> Activities,
    HealthItem? Health);

public sealed record CompanyBody(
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
    DateOnly? RenewalOn,
    LifecycleStage Lifecycle,
    Guid? OwnerEmployeeId,
    Guid? TerritoryId);

public sealed record ContactBody(string Name, string? Title, string? Email, string? Phone, string? LinkedIn);

public sealed record DuplicatePair(string Reason, CompanyRow First, CompanyRow Second);

public sealed record ImportColumn(string Header, string? Field, string? Sample);

public sealed record ImportPreview(int Rows, IReadOnlyList<ImportColumn> Columns, IReadOnlyList<NamedField> Fields);

public sealed record NamedField(string Key, string Label);

public sealed record ImportRowReport(int Line, string Outcome, string Detail);

public sealed record ImportResult(bool Applied, int Rows, int Created, int Matched, int Repeated, int Errors, int ContactsAdded, IReadOnlyList<ImportRowReport> Report);

// ----- Leads --------------------------------------------------------------------------------------

public sealed record LeadQuery(LeadStatus? Status, bool? Inbound, Guid? OwnerId, string? Q);

public sealed record LeadRow(
    Guid Id,
    string Name,
    string? Title,
    string? Email,
    Guid? CompanyId,
    string? CompanyName,
    LeadStatus Status,
    int Score,
    bool Hot,
    string? Source,
    Guid? CampaignId,
    string? CampaignName,
    Guid? OwnerEmployeeId,
    string? OwnerName,
    DateTime CreatedAt,
    string? Message,
    Guid? DealId);

public sealed record LeadList(IReadOnlyList<LeadRow> Items, IReadOnlyList<CountOf<LeadStatus>> Counts, int Inbound, int HotThreshold);

public sealed record EnrollmentItem(Guid Id, Guid SequenceId, string SequenceName, EnrollmentStatus Status, int NextStep, int Steps, DateOnly StartedOn);

public sealed record LeadDetail(
    LeadRow Row,
    string? Phone,
    IReadOnlyList<string> Signals,
    IReadOnlyList<ScoreLine> ScoreLines,
    IReadOnlyList<ActivityItem> Activities,
    IReadOnlyList<EnrollmentItem> Sequences,
    string? DisqualifyReason,
    string? DealName,
    bool Suppressed);

public sealed record LeadBody(
    string Name,
    string? Title,
    string? Email,
    string? Phone,
    Guid? CompanyId,
    string? CompanyName,
    string? Source,
    Guid? CampaignId,
    string? Message,
    Guid? OwnerEmployeeId);

public sealed record AssignBody(Guid OwnerEmployeeId);

public sealed record LeadStatusBody(LeadStatus Status);

public sealed record ReasonBody(string Reason);

public sealed record SignalsBody(IReadOnlyList<string> Signals);

public sealed record EnrollBody(Guid SequenceId);

// ----- Deals and activity -------------------------------------------------------------------------

public sealed record DealQuery(Guid? OwnerId, Guid? StageId, bool? Open, Guid? CompanyId, string? Q);

public sealed record DealRow(
    Guid Id,
    string Name,
    Guid CompanyId,
    string CompanyName,
    Guid StageId,
    string StageName,
    StageKind StageKind,
    int Probability,
    decimal Amount,
    string Currency,
    DateOnly CloseOn,
    Guid OwnerEmployeeId,
    string? OwnerName,
    int DaysInStage,
    string? LostReason,
    Guid? BookingId,
    string? BookingReference);

public sealed record DealList(IReadOnlyList<DealRow> Items, IReadOnlyList<StageItem> Stages, string Currency);

public sealed record CompetitorCard(Guid Id, string Name, string? HowToWin);

public sealed record DealDetail(
    DealRow Row,
    Guid? ContactId,
    string? NextStep,
    string? Source,
    string? Description,
    Guid? CampaignId,
    string? CampaignName,
    Guid? LeadId,
    IReadOnlyList<CompetitorCard> Competitors,
    Guid? LostToCompetitorId,
    DateOnly? ClosedOn,
    Guid? ClientId,
    Guid? ProjectId,
    LifecycleStage CompanyLifecycle,
    string? TerritoryName,
    IReadOnlyList<ContactItem> Contacts,
    IReadOnlyList<ActivityItem> Activities,
    IReadOnlyList<PresalesRow> Presales,
    IReadOnlyList<EstimateRow> Estimates,
    IReadOnlyList<ProposalRow> Proposals,
    HandoverRow? Handover);

public sealed record DealBody(
    string Name,
    Guid CompanyId,
    Guid? ContactId,
    decimal Amount,
    string? Currency,
    DateOnly CloseOn,
    string? NextStep,
    string? Source,
    string? Description,
    Guid? CampaignId,
    IReadOnlyList<Guid>? CompetitorIds,
    Guid? OwnerEmployeeId,
    Guid? StageId);

public sealed record StageMoveBody(Guid StageId);

public sealed record LoseBody(string Reason, Guid? CompetitorId);

public sealed record PrefillContact(string Name, string? Title, string? Email);

public sealed record PrefillRate(string Role, decimal Rate, decimal Hours);

/// <summary>What Add booking fills in from a won deal.</summary>
public sealed record BookingPrefill(
    Guid DealId,
    string DealName,
    Guid? ClientId,
    string CustomerName,
    string? Website,
    string? City,
    string? Phone,
    IReadOnlyList<PrefillContact> Contacts,
    string ProjectTitle,
    decimal Value,
    string Currency,
    Guid OwnerEmployeeId,
    string? NotesToDelivery,
    IReadOnlyList<PrefillRate> Rates);

public sealed record ActivityItem(
    Guid Id,
    ActivityKind Kind,
    string Text,
    Guid? DealId,
    string? DealName,
    Guid? LeadId,
    string? LeadName,
    Guid? CompanyId,
    string? CompanyName,
    Guid? ByEmployeeId,
    string? ByName,
    DateTime At,
    Guid? AssigneeEmployeeId,
    string? AssigneeName,
    DateOnly? DueOn,
    bool Done);

public sealed record ActivityBody(ActivityKind Kind, string Text, Guid? DealId, Guid? LeadId, Guid? CompanyId, Guid? AssigneeEmployeeId, DateOnly? DueOn);

public sealed record DoneBody(bool Done);

public sealed record StageTotal(Guid StageId, string Name, string Colour, int Probability, int Count, decimal Amount);

public sealed record CrmHome(
    string Currency,
    string QuarterLabel,
    decimal OpenAmount,
    int OpenDeals,
    decimal Weighted,
    decimal WonThisQuarter,
    int WonCountThisQuarter,
    int WinRate,
    int LeadsToWork,
    int Inbound,
    IReadOnlyList<StageTotal> Stages,
    IReadOnlyList<ActivityItem> Tasks,
    IReadOnlyList<DealRow> Closing,
    IReadOnlyList<ActivityItem> Recent);

public sealed record ForecastRow(Guid OwnerEmployeeId, string Name, decimal Target, decimal Won, decimal Commit, decimal BestCase, decimal Pipeline);

public sealed record ForecastView(int Year, int Quarter, string Label, DateOnly From, DateOnly To, string Currency, IReadOnlyList<ForecastRow> Rows);

public sealed record ScoreboardRow(Guid OwnerEmployeeId, string Name, int Won, decimal WonAmount, int Lost, int WinRate, decimal OpenAmount, int Activities);

public sealed record Scoreboard(string Label, string Currency, IReadOnlyList<ScoreboardRow> Rows);

// ----- Presales -----------------------------------------------------------------------------------

public sealed record PresalesRow(
    Guid Id,
    Guid DealId,
    string DealName,
    string CompanyName,
    string Title,
    PresalesStatus Status,
    TicketPriority Priority,
    Guid? OwnerEmployeeId,
    string? OwnerName,
    DateOnly? DueOn,
    Guid? EstimateId);

public sealed record PresalesDetail(PresalesRow Row, string? Requirements, Guid? RequestedByEmployeeId, string? RequestedByName, IReadOnlyList<EstimateRow> Estimates);

public sealed record PresalesBody(Guid DealId, string Title, string? Requirements, TicketPriority Priority, Guid? OwnerEmployeeId, DateOnly? DueOn);

public sealed record PresalesStatusBody(PresalesStatus Status);

public sealed record EstimateRow(
    Guid Id,
    Guid DealId,
    string DealName,
    string CompanyName,
    int Version,
    EstimateStatus Status,
    decimal Hours,
    decimal Price,
    string Currency,
    Guid? WorkflowInstanceId,
    DateTime UpdatedAt);

public sealed record EstimateDetail(
    EstimateRow Row,
    IReadOnlyList<EstimateLine> Lines,
    decimal Cost,
    decimal ContingencyPercent,
    decimal MarginPercent,
    string? Assumptions);

public sealed record EstimateBody(Guid DealId, IReadOnlyList<EstimateLine> Lines, decimal ContingencyPercent, decimal MarginPercent, string? Assumptions);

public sealed record ProposalRow(
    Guid Id,
    Guid DealId,
    string DealName,
    string CompanyName,
    int Version,
    string Title,
    ProposalStatus Status,
    decimal Gross,
    decimal DiscountPercent,
    decimal Net,
    string Currency,
    DateOnly ValidUntil,
    Guid? WorkflowInstanceId,
    bool NeedsApproval);

public sealed record ProposalDetail(
    ProposalRow Row,
    Guid? EstimateId,
    string? Scope,
    string? Terms,
    IReadOnlyList<EstimateLine> Lines,
    decimal DiscountLimitPercent,
    DateOnly? SentOn,
    string? CompanyCity,
    IReadOnlyList<ContactItem> Contacts,
    IReadOnlyList<EstimateRow> Estimates);

public sealed record ProposalBody(
    Guid DealId,
    string Title,
    Guid? EstimateId,
    decimal GrossAmount,
    string? Currency,
    decimal DiscountPercent,
    DateOnly ValidUntil,
    string? Scope,
    string? Terms);

public sealed record HandoverRow(
    Guid Id,
    Guid DealId,
    string DealName,
    string CompanyName,
    HandoverStatus Status,
    int Done,
    int Total,
    DateOnly? KickoffOn,
    Guid? BookingId,
    string? BookingReference,
    Guid? ProjectId,
    decimal Amount,
    string Currency);

public sealed record HandoverDetail(HandoverRow Row, IReadOnlyList<HandoverItem> Items, string? NotesToDelivery, string? AcceptedByName, DateTime? AcceptedAt, Guid OwnerEmployeeId);

public sealed record HandoverBody(IReadOnlyList<HandoverItem> Items, DateOnly? KickoffOn, string? NotesToDelivery);

// ----- Marketing ----------------------------------------------------------------------------------

public sealed record CampaignRow(
    Guid Id,
    string Name,
    CampaignType Type,
    CampaignStatus Status,
    Guid? OwnerEmployeeId,
    string? OwnerName,
    DateOnly? StartOn,
    DateOnly? EndOn,
    decimal Budget,
    int Reached,
    int Opened,
    int Clicked,
    int Leads,
    int Deals,
    int WonDeals,
    decimal Pipeline,
    decimal WonAmount,
    string? Description);

public sealed record CampaignList(IReadOnlyList<CampaignRow> Items, string Currency);

public sealed record CampaignDetail(CampaignRow Row, IReadOnlyList<LeadRow> Leads, IReadOnlyList<DealRow> Deals, string Currency);

public sealed record CampaignBody(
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

public sealed record AudienceItem(Guid Id, string Name, string? Description, AudienceFilter Filter, int Count);

public sealed record AudienceBody(string Name, string? Description, AudienceFilter Filter);

public sealed record AudienceMember(Guid ContactId, string Name, string? Title, string? Email, Guid CompanyId, string CompanyName);

public sealed record SequenceItem(Guid Id, string Name, string? Description, IReadOnlyList<SequenceStep> Steps, bool Active, int Enrolled, int Replied, int Finished, int ReplyRate);

public sealed record SequenceBody(string Name, string? Description, IReadOnlyList<SequenceStep> Steps, bool Active);

public sealed record SuppressionItem(Guid Id, string Value, string Reason, DateTime AddedAt);

public sealed record SuppressionBody(string Value, string Reason);

// ----- Customer success ---------------------------------------------------------------------------

public sealed record TicketRow(
    Guid Id,
    int Number,
    string Code,
    Guid CompanyId,
    string CompanyName,
    string? ContactName,
    string Subject,
    string? Description,
    TicketPriority Priority,
    TicketStatus Status,
    Guid? AssigneeEmployeeId,
    string? AssigneeName,
    DateTime OpenedAt,
    DateTime ResponseDueAt,
    DateTime ResolveDueAt,
    DateTime? FirstResponseAt,
    DateTime? ResolvedAt,
    bool Breached);

public sealed record TicketBody(Guid CompanyId, string Subject, string? Description, string? ContactName, TicketPriority Priority, Guid? AssigneeEmployeeId);

public sealed record TicketStatusBody(TicketStatus Status);

public sealed record CompetitorItem(Guid Id, string Name, string? Website, string? Strengths, string? Weaknesses, string? HowToWin, int Won, int Lost, IReadOnlyList<NamedItem> OpenDeals);

public sealed record CompetitorBody(string Name, string? Website, string? Strengths, string? Weaknesses, string? HowToWin);
