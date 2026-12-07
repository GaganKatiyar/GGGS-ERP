using System.Globalization;
using System.Text.Json;
using Gggs.BuildingBlocks.Domain.Abstractions;
using Gggs.BuildingBlocks.Domain.Exceptions;
using Gggs.BuildingBlocks.Domain.Primitives;

namespace Gggs.Modules.Helpdesk.Domain;

/// <summary>Who must agree before a request type's ticket reaches the team.</summary>
public enum HelpdeskApproval
{
    None = 0,
    ReportingManager = 1,
    ProjectManager = 2,
    DeskOwner = 3,
}

/// <summary>How a team hands out new tickets.</summary>
public enum TeamAssignment
{
    /// <summary>Tickets wait in the team queue until someone takes one.</summary>
    Manual = 0,

    /// <summary>Each member in turn.</summary>
    RoundRobin = 1,

    /// <summary>The member with the fewest open tickets.</summary>
    LeastBusy = 2,
}

/// <summary>An extra question a request type asks when raising, such as the repository for GitHub access.</summary>
public sealed record RequestField(string Label, string Kind, bool Required, IReadOnlyList<string>? Options = null);

/// <summary>An answer to a request type's question, kept on the ticket with its label.</summary>
public sealed record TicketFieldValue(string Label, string Value);

/// <summary>
/// What someone can ask a desk for (JIRA access, laptop issue, salary query): the team that works it,
/// who approves it first, its own service targets when the desk's do not fit, and the extra fields
/// the raise form asks.
/// </summary>
public sealed class HelpdeskRequestType : AuditedAggregateRoot
{
    public const int MaxFields = 10;

    public static readonly IReadOnlyList<string> FieldKinds = ["Text", "Number", "Date", "Month", "YesNo", "Choice"];

    private HelpdeskRequestType()
    {
        Name = null!;
        FieldsJson = "[]";
    }

    public Guid CategoryId { get; private set; }

    public string Name { get; private set; }

    public string? Description { get; private set; }

    /// <summary>The team that works these tickets; the desk's default team when empty.</summary>
    public Guid? TeamId { get; private set; }

    public HelpdeskApproval Approval { get; private set; }

    /// <summary>Overrides the desk's response target, at normal priority.</summary>
    public int? ResponseHours { get; private set; }

    /// <summary>Overrides the desk's resolution target, at normal priority.</summary>
    public int? ResolutionHours { get; private set; }

    public string FieldsJson { get; private set; }

    public int SortOrder { get; private set; }

    public IReadOnlyList<RequestField> Fields => JsonSerializer.Deserialize<List<RequestField>>(FieldsJson, HelpdeskJson.Options) ?? [];

    public static HelpdeskRequestType Create(Guid categoryId, string name, string? description, Guid? teamId, HelpdeskApproval approval, int? responseHours, int? resolutionHours, IReadOnlyList<RequestField>? fields, int sortOrder)
    {
        var type = new HelpdeskRequestType { CategoryId = Guard.NotEmpty(categoryId) };
        type.Update(name, description, teamId, approval, responseHours, resolutionHours, fields, sortOrder, active: true);
        return type;
    }

    public void Update(string name, string? description, Guid? teamId, HelpdeskApproval approval, int? responseHours, int? resolutionHours, IReadOnlyList<RequestField>? fields, int sortOrder, bool active)
    {
        if (!Enum.IsDefined(approval))
        {
            throw new DomainRuleException("HELPDESK_APPROVAL", "Choose who approves this request type.");
        }

        if (responseHours is null != resolutionHours is null
            || (responseHours is { } response && (response is < 1 or > 720 || resolutionHours < response || resolutionHours > 2160)))
        {
            throw new DomainRuleException("HELPDESK_SLA", "Give both targets, or neither to use the desk's: response 1 to 720 hours, resolution from the response target up to 2160 hours.");
        }

        Name = Guard.MaxLength(Guard.NotNullOrWhiteSpace(name).Trim(), 100);
        Description = string.IsNullOrWhiteSpace(description) ? null : Guard.MaxLength(description.Trim(), 300);
        TeamId = teamId;
        Approval = approval;
        ResponseHours = responseHours;
        ResolutionHours = resolutionHours;
        FieldsJson = JsonSerializer.Serialize(CleanFields(fields ?? []), HelpdeskJson.Options);
        SortOrder = sortOrder;
        IsActive = active;
    }

    /// <summary>The targets tickets of this type run to, at normal priority.</summary>
    public (int Response, int Resolution) Targets(HelpdeskCategory category)
    {
        ArgumentNullException.ThrowIfNull(category);
        return (ResponseHours ?? category.ResponseHours, ResolutionHours ?? category.ResolutionHours);
    }

    /// <summary>Checks the answers against the fields and returns the ones given, in field order.</summary>
    public IReadOnlyList<TicketFieldValue> Answer(IReadOnlyDictionary<string, string?>? answers)
    {
        List<TicketFieldValue> values = [];
        foreach (RequestField field in Fields)
        {
            string value = (answers?.GetValueOrDefault(field.Label) ?? string.Empty).Trim();
            if (value.Length == 0)
            {
                if (field.Required)
                {
                    throw new DomainRuleException("TICKET_FIELD", $"Fill in {field.Label}.");
                }

                continue;
            }

            bool valid = field.Kind switch
            {
                "Number" => decimal.TryParse(value, NumberStyles.Number, CultureInfo.InvariantCulture, out _),
                "Date" => DateOnly.TryParseExact(value, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out _),
                "Month" => DateOnly.TryParseExact(value + "-01", "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out _),
                "YesNo" => value is "Yes" or "No",
                "Choice" => field.Options?.Contains(value) == true,
                _ => true,
            };
            if (!valid)
            {
                throw new DomainRuleException("TICKET_FIELD", $"{field.Label} is not a valid {(field.Kind == "Choice" ? "choice" : field.Kind.ToLowerInvariant())}.");
            }

            values.Add(new TicketFieldValue(field.Label, Guard.MaxLength(value, 500)));
        }

        return values;
    }

    private static List<RequestField> CleanFields(IReadOnlyList<RequestField> fields)
    {
        if (fields.Count > MaxFields)
        {
            throw new DomainRuleException("HELPDESK_FIELDS", $"A request type asks at most {MaxFields} extra fields.");
        }

        List<RequestField> clean = [];
        foreach (RequestField field in fields)
        {
            string label = Guard.MaxLength(Guard.NotNullOrWhiteSpace(field.Label).Trim(), 80);
            if (!FieldKinds.Contains(field.Kind))
            {
                throw new DomainRuleException("HELPDESK_FIELD_KIND", $"{label}: choose a field type.");
            }

            if (clean.Any(other => string.Equals(other.Label, label, StringComparison.OrdinalIgnoreCase)))
            {
                throw new DomainRuleException("HELPDESK_FIELD_LABEL", $"Two fields are called {label}.");
            }

            List<string>? options = null;
            if (field.Kind == "Choice")
            {
                options = [.. (field.Options ?? []).Select(option => option.Trim()).Where(option => option.Length > 0).Distinct().Select(option => Guard.MaxLength(option, 100))];
                if (options.Count is < 2 or > 20)
                {
                    throw new DomainRuleException("HELPDESK_FIELD_OPTIONS", $"{label}: give 2 to 20 choices.");
                }
            }

            clean.Add(new RequestField(label, field.Kind, field.Required, options));
        }

        return clean;
    }
}

/// <summary>
/// The people who work a kind of ticket (Desktop support, DevOps, Payroll): a lead who hears about
/// missed targets, the members, and how new tickets are handed out.
/// </summary>
public sealed class HelpdeskTeam : AuditedAggregateRoot
{
    public const int MaxMembers = 50;

    private readonly List<Guid> _memberEmployeeIds = [];

    private HelpdeskTeam()
    {
        Name = null!;
    }

    public string Name { get; private set; }

    public Guid? LeadEmployeeId { get; private set; }

    public TeamAssignment Assignment { get; private set; }

    /// <summary>Who got the last ticket, so round robin carries on from the next person.</summary>
    public Guid? LastAssignedEmployeeId { get; private set; }

    public IReadOnlyList<Guid> MemberEmployeeIds => _memberEmployeeIds;

    public static HelpdeskTeam Create(string name, Guid? leadEmployeeId, TeamAssignment assignment, IEnumerable<Guid> memberEmployeeIds)
    {
        var team = new HelpdeskTeam();
        team.Update(name, leadEmployeeId, assignment, memberEmployeeIds, active: true);
        return team;
    }

    public void Update(string name, Guid? leadEmployeeId, TeamAssignment assignment, IEnumerable<Guid> memberEmployeeIds, bool active)
    {
        ArgumentNullException.ThrowIfNull(memberEmployeeIds);
        if (!Enum.IsDefined(assignment))
        {
            throw new DomainRuleException("HELPDESK_ASSIGNMENT", "Choose how the team hands out tickets.");
        }

        List<Guid> members = [.. memberEmployeeIds.Where(id => id != Guid.Empty).Distinct()];
        if (members.Count > MaxMembers)
        {
            throw new DomainRuleException("HELPDESK_TEAM_SIZE", $"A team has at most {MaxMembers} members.");
        }

        Name = Guard.MaxLength(Guard.NotNullOrWhiteSpace(name).Trim(), 100);
        LeadEmployeeId = leadEmployeeId;
        Assignment = assignment;
        _memberEmployeeIds.Clear();
        _memberEmployeeIds.AddRange(members);
        if (LastAssignedEmployeeId is { } last && !members.Contains(last))
        {
            LastAssignedEmployeeId = null;
        }

        IsActive = active;
    }

    /// <summary>Whether the employee works this team's tickets, as a member or its lead.</summary>
    public bool Includes(Guid employeeId) => _memberEmployeeIds.Contains(employeeId) || LeadEmployeeId == employeeId;

    /// <summary>
    /// Who gets the next ticket: the next member after the last one (round robin), the member with
    /// the fewest open tickets (least busy), or nobody (manual, or no members).
    /// </summary>
    public Guid? PickAssignee(IReadOnlyDictionary<Guid, int> openLoad)
    {
        ArgumentNullException.ThrowIfNull(openLoad);
        if (!IsActive || _memberEmployeeIds.Count == 0 || Assignment == TeamAssignment.Manual)
        {
            return null;
        }

        Guid next = Assignment == TeamAssignment.LeastBusy
            ? _memberEmployeeIds.OrderBy(id => openLoad.GetValueOrDefault(id)).ThenBy(_memberEmployeeIds.IndexOf).First()
            : _memberEmployeeIds[(LastAssignedEmployeeId is { } last ? _memberEmployeeIds.IndexOf(last) + 1 : 0) % _memberEmployeeIds.Count];
        LastAssignedEmployeeId = next;
        return next;
    }
}

/// <summary>Where a new ticket goes and what it carries beyond the basics, worked out by the service.</summary>
public sealed record TicketRouting
{
    public Guid? RequestTypeId { get; init; }

    public Guid? TeamId { get; init; }

    public Guid? AssigneeEmployeeId { get; init; }

    public int? ResponseHours { get; init; }

    public int? ResolutionHours { get; init; }

    /// <summary>Who must approve first; the ticket waits, clock paused, until they do.</summary>
    public Guid? ApproverEmployeeId { get; init; }

    public Guid? ProjectId { get; init; }

    /// <summary>Set when someone raised the ticket for the requester.</summary>
    public Guid? RaisedByEmployeeId { get; init; }

    public IReadOnlyList<TicketFieldValue> Fields { get; init; } = [];

    public IReadOnlyList<Guid> Cc { get; init; } = [];
}

/// <summary>A file on a ticket (a screenshot or a document), stored in the organisation's file storage.</summary>
public sealed class TicketAttachment : AuditedAggregateRoot
{
    private TicketAttachment()
    {
        FileName = null!;
        ContentType = null!;
        StorageKey = null!;
    }

    public Guid TicketId { get; private set; }

    public Guid? UploadedByEmployeeId { get; private set; }

    public string FileName { get; private set; }

    public string ContentType { get; private set; }

    public long SizeBytes { get; private set; }

    public string StorageKey { get; private set; }

    public static TicketAttachment Create(Guid id, Guid ticketId, Guid? uploadedByEmployeeId, string fileName, string contentType, long sizeBytes, string storageKey) => new()
    {
        Id = Guard.NotEmpty(id),
        TicketId = Guard.NotEmpty(ticketId),
        UploadedByEmployeeId = uploadedByEmployeeId,
        FileName = Guard.MaxLength(Guard.NotNullOrWhiteSpace(fileName).Trim(), 200),
        ContentType = Guard.MaxLength(Guard.NotNullOrWhiteSpace(contentType), 100),
        SizeBytes = sizeBytes,
        StorageKey = Guard.MaxLength(Guard.NotNullOrWhiteSpace(storageKey), 400),
    };
}

internal static class HelpdeskJson
{
    public static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web);
}
