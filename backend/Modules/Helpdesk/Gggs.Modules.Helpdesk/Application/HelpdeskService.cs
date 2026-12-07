using System.Globalization;
using Gggs.BuildingBlocks.Application;
using Gggs.BuildingBlocks.Domain.Exceptions;
using Gggs.BuildingBlocks.Files;
using Gggs.BuildingBlocks.Installation;
using Gggs.BuildingBlocks.Persistence;
using Gggs.BuildingBlocks.Security;
using Gggs.Data;
using Gggs.Modules.Employee.Contracts;
using Gggs.Modules.Helpdesk.Domain;
using Gggs.Modules.Helpdesk.Infrastructure;
using Gggs.Modules.Notification.Contracts;
using Gggs.Modules.Project.Contracts;
using Microsoft.EntityFrameworkCore;

namespace Gggs.Modules.Helpdesk.Application;

public sealed record TicketItem(
    Guid Id,
    string Number,
    Guid RequesterEmployeeId,
    string? RequesterName,
    Guid CategoryId,
    string CategoryName,
    string Subject,
    TicketPriority Priority,
    TicketStatus Status,
    Guid? AssigneeEmployeeId,
    string? AssigneeName,
    bool IsConfidential,
    DateTime CreatedDate,
    DateTime ResponseDueAt,
    DateTime ResolutionDueAt,
    DateTime? FirstRespondedAt,
    DateTime? ResolvedAt,
    bool ResponseBreached,
    bool ResolutionBreached,
    int? SatisfactionRating,
    Guid? RequestTypeId = null,
    string? RequestTypeName = null,
    Guid? TeamId = null,
    string? TeamName = null,
    TicketApproval Approval = TicketApproval.NotNeeded,
    Guid? ApproverEmployeeId = null,
    string? ApproverName = null,
    DateTime? PausedAt = null,
    Guid? RaisedByEmployeeId = null,
    string? RaisedByName = null);

public sealed record CommentItem(Guid Id, Guid? AuthorEmployeeId, string? AuthorName, string Body, bool IsInternal, DateTime CreatedDate);

public sealed record PersonRef(Guid Id, string? Name);

public sealed record PersonOption(Guid Id, string Name, string Code, string? Designation);

public sealed record AttachmentItem(Guid Id, string FileName, string ContentType, long SizeBytes, string? UploadedBy, DateTime UploadedDate);

/// <summary>Who raised the ticket, as the agent working it needs to know them.</summary>
public sealed record RequesterCard(Guid Id, string? Name, string? EmployeeCode, string? Designation, string? Email, string? ManagerName);

public sealed record TicketView(
    TicketItem Ticket,
    string Description,
    string? Resolution,
    string? SatisfactionComment,
    int ReopenCount,
    IReadOnlyList<CommentItem> Comments,
    bool IsAgent,
    bool IsRequester,
    bool IsApprover = false,
    IReadOnlyList<TicketFieldValue>? Fields = null,
    IReadOnlyList<PersonRef>? Cc = null,
    IReadOnlyList<AttachmentItem>? Attachments = null,
    Guid? ProjectId = null,
    string? ProjectName = null,
    string? ApprovalNote = null,
    DateTime? ApprovalDecidedAt = null,
    RequesterCard? Requester = null,
    IReadOnlyList<TicketItem>? RecentTickets = null);

public sealed record TicketQuery
{
    public TicketStatus? Status { get; init; }

    public Guid? CategoryId { get; init; }

    public Guid? RequesterId { get; init; }

    /// <summary>Only tickets assigned to the caller.</summary>
    public bool? Mine { get; init; }

    public bool? Breached { get; init; }

    public bool? OpenOnly { get; init; }
}

public sealed record RaiseBody(
    Guid CategoryId,
    string Subject,
    string Description,
    TicketPriority Priority = TicketPriority.Medium,
    Guid? RequestTypeId = null,
    Guid? ForEmployeeId = null,
    Guid? ProjectId = null,
    IReadOnlyDictionary<string, string?>? Fields = null,
    IReadOnlyList<Guid>? Cc = null);

public sealed record CommentBody(string Body, bool IsInternal = false);

public sealed record AssignBody(Guid? AssigneeEmployeeId, Guid? TeamId = null);

public sealed record StatusBody(TicketStatus Status, string? Resolution, string? Note = null);

public sealed record RecategoriseBody(Guid CategoryId, TicketPriority Priority, Guid? RequestTypeId = null);

public sealed record ReopenBody(string Reason);

public sealed record RateBody(int Rating, string? Comment);

public sealed record DecisionBody(string? Note);

public sealed record CcBody(IReadOnlyList<Guid> EmployeeIds);

public sealed record ProjectOption(Guid Id, string Code, string Name, Guid? ManagerEmployeeId, string? ManagerName);

/// <summary>What the raise form needs to say who approves: the requester's manager and their projects.</summary>
public sealed record RaiseContext(Guid EmployeeId, string? EmployeeName, Guid? ManagerEmployeeId, string? ManagerName, IReadOnlyList<ProjectOption> Projects);

public sealed record IncomingTicketFile(string FileName, long Length, Func<Stream> Open);

public sealed record AttachmentContent(Stream Content, string ContentType, string FileName);

public sealed record ArticleItem(Guid Id, Guid? CategoryId, string? CategoryName, string Title, string? Tags, bool IsPublished, int Views, int HelpfulVotes, int UnhelpfulVotes, DateTime? ModifiedDate);

public sealed record ArticleView(ArticleItem Article, string Body);

public sealed record ArticleBody(Guid? CategoryId, string Title, string Body, string? Tags, bool Publish);

public sealed record VoteBody(bool Helpful);

/// <summary>One desk on the dashboard: its open tickets by stage and how often it meets its resolution target.</summary>
public sealed record DeskStat(Guid CategoryId, string Code, string Name, string? Color, string? Icon, int Open, int New, int InProgress, int Waiting, int PendingApproval, double SlaMetPercent);

public sealed record DayCount(DateOnly Day, int Raised, int Resolved);

public sealed record WorkloadItem(Guid EmployeeId, string? Name, int Open, int Overdue);

public sealed record HelpdeskDashboard(
    int Open,
    int Unassigned,
    int ResponseBreached,
    int ResolutionBreached,
    double? AverageResolutionHours,
    double? AverageSatisfaction,
    double ResponseSlaMetPercent,
    IReadOnlyDictionary<string, int> OpenByCategory,
    IReadOnlyDictionary<string, int> OpenByPriority,
    int DueToday = 0,
    int PendingApproval = 0,
    int Ratings = 0,
    IReadOnlyList<DeskStat>? Desks = null,
    IReadOnlyList<DayCount>? Trend = null,
    IReadOnlyList<WorkloadItem>? Workload = null,
    IReadOnlyList<Guid>? MyTeamIds = null);

/// <summary>
/// The employee helpdesk (spec: helpdesk): desks and request types with service targets, teams and
/// approvals; tickets routed, worked and resolved against SLA, with a conversation, internal notes,
/// attachments and people copied in; satisfaction; and a knowledge base.
/// </summary>
internal sealed class HelpdeskService(
    AppDbContext dbContext,
    IEmployeeDirectory employees,
    IProjectDirectory projects,
    INotifier notifier,
    IPermissionProvider permissions,
    ICurrentUser currentUser,
    IFileStorage fileStorage,
    TimeProvider timeProvider,
    IOrganisationClock clock)
{
    /// <summary>A screenshot, photo or PDF, up to 5 MB, judged by its first bytes.</summary>
    public const long MaxAttachmentBytes = 5 * 1024 * 1024;

    public const int MaxAttachments = 10;

    private DateTime Now => timeProvider.GetUtcNow().UtcDateTime;

    // ----- Tickets ------------------------------------------------------------------------------

    public async Task<IReadOnlyList<TicketItem>> TicketsAsync(TicketQuery query, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        IQueryable<Ticket> rows = await AgentTicketsAsync(cancellationToken);
        if (query.Status is { } status)
        {
            rows = rows.Where(row => row.Status == status);
        }

        if (query.OpenOnly == true)
        {
            rows = rows.Where(row => row.Status == TicketStatus.Open || row.Status == TicketStatus.InProgress || row.Status == TicketStatus.WaitingOnRequester || row.Status == TicketStatus.PendingApproval);
        }

        if (query.CategoryId is { } category)
        {
            rows = rows.Where(row => row.CategoryId == category);
        }

        if (query.RequesterId is { } requester)
        {
            rows = rows.Where(row => row.RequesterEmployeeId == requester);
        }

        if (query.Mine == true)
        {
            Guid? me = currentUser.EmployeeId;
            rows = rows.Where(row => row.AssigneeEmployeeId == me);
        }

        if (query.Breached == true)
        {
            rows = rows.Where(row => row.ResponseBreached || row.ResolutionBreached);
        }

        return await ItemsAsync(await rows.OrderByDescending(row => row.CreatedDate).Take(500).ToListAsync(cancellationToken), cancellationToken);
    }

    public async Task<IReadOnlyList<TicketItem>> MyTicketsAsync(CancellationToken cancellationToken)
    {
        Guid me = Me();
        return await ItemsAsync(
            await dbContext.Tickets.AsNoTracking().Where(row => row.RequesterEmployeeId == me || row.RaisedByEmployeeId == me).OrderByDescending(row => row.CreatedDate).Take(300).ToListAsync(cancellationToken),
            cancellationToken);
    }

    /// <summary>Tickets waiting for the caller's approval.</summary>
    public async Task<IReadOnlyList<TicketItem>> ApprovalsAsync(CancellationToken cancellationToken)
    {
        Guid me = Me();
        return await ItemsAsync(
            await dbContext.Tickets.AsNoTracking().Where(row => row.ApproverEmployeeId == me && row.Status == TicketStatus.PendingApproval).OrderBy(row => row.CreatedDate).ToListAsync(cancellationToken),
            cancellationToken);
    }

    public async Task<TicketView> TicketAsync(Guid id, CancellationToken cancellationToken)
        => await ViewAsync(await VisibleAsync(id, tracked: false, cancellationToken), cancellationToken);

    /// <summary>The requester's manager and current projects, for the raise form's approval line.</summary>
    /// <summary>
    /// Active colleagues matching a name or code, for raising on someone's behalf, copying people in and
    /// picking agents. Every employee may raise tickets, so this is open to them: name, code and title only.
    /// </summary>
    public async Task<IReadOnlyList<PersonOption>> PeopleAsync(string? search, CancellationToken cancellationToken)
    {
        string term = (search ?? string.Empty).Trim();
        if (term.Length < 2)
        {
            return [];
        }

        IReadOnlyList<Guid> ids = await employees.ListActiveIdsAsync(null, null, cancellationToken);
        return [.. (await employees.GetManyAsync(ids, cancellationToken))
            .Where(person => person.DisplayName.Contains(term, StringComparison.OrdinalIgnoreCase) || person.EmployeeCode.Contains(term, StringComparison.OrdinalIgnoreCase))
            .OrderBy(person => !person.DisplayName.StartsWith(term, StringComparison.OrdinalIgnoreCase)).ThenBy(person => person.DisplayName)
            .Take(10)
            .Select(person => new PersonOption(person.Id, person.DisplayName, person.EmployeeCode, person.Designation))];
    }

    public async Task<RaiseContext> RaiseContextAsync(Guid? forEmployeeId, CancellationToken cancellationToken)
    {
        Guid employeeId = forEmployeeId ?? Me();
        EmployeeSummary person = await employees.GetAsync(employeeId, cancellationToken) ?? throw new NotFoundException("Employee", employeeId);
        List<ProjectMembership> memberships = [.. (await projects.MembershipsAsync(employeeId, cancellationToken)).Where(row => row.IsActive).DistinctBy(row => row.ProjectId)];
        IReadOnlyDictionary<Guid, ProjectSummary> summaries = await projects.GetManyAsync(memberships.Select(row => row.ProjectId), cancellationToken);
        Dictionary<Guid, string> names = await NamesAsync(
            summaries.Values.Where(row => row.ProjectManagerEmployeeId != null).Select(row => row.ProjectManagerEmployeeId!.Value).Concat(person.ManagerEmployeeId is { } manager ? [manager] : []),
            cancellationToken);
        return new RaiseContext(
            employeeId,
            person.DisplayName,
            person.ManagerEmployeeId,
            person.ManagerEmployeeId is { } boss ? names.GetValueOrDefault(boss) : null,
            [.. memberships.Select(row =>
            {
                Guid? pm = summaries.GetValueOrDefault(row.ProjectId)?.ProjectManagerEmployeeId;
                return new ProjectOption(row.ProjectId, row.ProjectCode, row.ProjectName, pm, pm is { } id ? names.GetValueOrDefault(id) : null);
            }).OrderBy(row => row.Name)]);
    }

    public async Task<TicketView> RaiseAsync(RaiseBody body, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(body);
        Guid me = Me();
        Guid requester = body.ForEmployeeId ?? me;
        EmployeeSummary person = (requester == me ? await employees.GetAsync(me, cancellationToken) : null)
            ?? (await employees.IsActiveAsync(requester, cancellationToken) ? await employees.GetAsync(requester, cancellationToken) : null)
            ?? throw new DomainRuleException("TICKET_REQUESTER", "Raise the ticket for an active employee.");
        HelpdeskCategory category = await dbContext.HelpdeskCategories.AsNoTracking().FirstOrDefaultAsync(row => row.Id == body.CategoryId && row.IsActive, cancellationToken)
            ?? throw new DomainRuleException("TICKET_CATEGORY", "Choose an active type.");
        HelpdeskRequestType? type = null;
        if (body.RequestTypeId is { } typeId)
        {
            type = await dbContext.HelpdeskRequestTypes.AsNoTracking().FirstOrDefaultAsync(row => row.Id == typeId && row.CategoryId == category.Id && row.IsActive, cancellationToken)
                ?? throw new DomainRuleException("TICKET_REQUEST_TYPE", "Choose one of the type's sub types.");
        }

        // Without a request type the ticket goes to the desk as a whole (the help assistant and older
        // clients raise this way); the raise screen asks for one whenever the desk has any.
        IReadOnlyList<TicketFieldValue> fields = type?.Answer(body.Fields) ?? [];
        Guid? projectId = await ProjectForAsync(type, requester, body.ProjectId, cancellationToken);
        Guid? approver = await ApproverAsync(type, category, person, projectId, me, cancellationToken);
        await EnsureActiveAsync(body.Cc ?? [], "TICKET_CC", "Copy in active employees only.", cancellationToken);

        (int response, int resolution) = type?.Targets(category) ?? (category.ResponseHours, category.ResolutionHours);
        Guid? teamId = type?.TeamId ?? category.DefaultTeamId;
        Guid? assignee = approver is null ? await PickAssigneeAsync(teamId, category, cancellationToken) : null;
        string number = await NextNumberAsync(cancellationToken);
        var ticket = Ticket.Raise(number, requester, category, body.Subject, body.Description, body.Priority, Now, new TicketRouting
        {
            RequestTypeId = type?.Id,
            TeamId = teamId,
            AssigneeEmployeeId = assignee,
            ResponseHours = response,
            ResolutionHours = resolution,
            ApproverEmployeeId = approver,
            ProjectId = projectId,
            RaisedByEmployeeId = me,
            Fields = fields,
            Cc = body.Cc ?? [],
        });
        dbContext.Tickets.Add(ticket);
        await dbContext.SaveChangesAsync(cancellationToken);
        if (approver is { } approverId)
        {
            await NotifyApproverAsync(ticket, approverId, person.DisplayName, type?.Name ?? category.Name, cancellationToken);
        }
        else
        {
            await NotifyAssignedAsync(ticket, cancellationToken);
        }

        if (requester != me)
        {
            await NotifyRequesterAsync(ticket, "raised for you", string.Empty, cancellationToken);
        }

        await dbContext.SaveChangesAsync(cancellationToken);
        return await ViewAsync(ticket, cancellationToken);
    }

    public async Task<TicketView> ApproveAsync(Guid id, string? note, CancellationToken cancellationToken)
    {
        Ticket ticket = await ApprovableAsync(id, cancellationToken);
        ticket.Approve(note, Now);
        HelpdeskCategory category = await dbContext.HelpdeskCategories.AsNoTracking().FirstAsync(row => row.Id == ticket.CategoryId, cancellationToken);
        ticket.Route(ticket.TeamId, await PickAssigneeAsync(ticket.TeamId, category, cancellationToken));
        dbContext.TicketComments.Add(TicketComment.Write(ticket.Id, currentUser.EmployeeId, string.IsNullOrWhiteSpace(note) ? "Approved." : $"Approved: {note.Trim()}", isInternal: false));
        await dbContext.SaveChangesAsync(cancellationToken);
        await NotifyRequesterAsync(ticket, "approved", string.IsNullOrWhiteSpace(note) ? string.Empty : note.Trim(), cancellationToken);
        await NotifyAssignedAsync(ticket, cancellationToken);
        await dbContext.SaveChangesAsync(cancellationToken);
        return await ViewAsync(ticket, cancellationToken);
    }

    public async Task<TicketView> RejectAsync(Guid id, string? note, CancellationToken cancellationToken)
    {
        Ticket ticket = await ApprovableAsync(id, cancellationToken);
        ticket.Reject(note ?? string.Empty, Now);
        dbContext.TicketComments.Add(TicketComment.Write(ticket.Id, currentUser.EmployeeId, $"Not approved: {note!.Trim()}", isInternal: false));
        await dbContext.SaveChangesAsync(cancellationToken);
        await NotifyRequesterAsync(ticket, "not approved", note.Trim(), cancellationToken);
        await dbContext.SaveChangesAsync(cancellationToken);
        return await ViewAsync(ticket, cancellationToken);
    }

    public async Task<TicketView> CommentAsync(Guid id, CommentBody body, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(body);
        Ticket ticket = await VisibleAsync(id, tracked: true, cancellationToken);
        bool agent = await IsAgentAsync(ticket, cancellationToken);
        bool requester = ticket.RequesterEmployeeId == currentUser.EmployeeId;
        if (body.IsInternal && !agent)
        {
            throw new ForbiddenException("TICKET_INTERNAL", "Only the helpdesk can add internal notes.");
        }

        if (ticket.Status is TicketStatus.Closed or TicketStatus.Cancelled)
        {
            throw new DomainRuleException("TICKET_NOT_OPEN", "The ticket is closed; raise a new one.");
        }

        dbContext.TicketComments.Add(TicketComment.Write(ticket.Id, currentUser.EmployeeId, body.Body, body.IsInternal));
        if (agent && !requester && !body.IsInternal)
        {
            if (ticket.Status != TicketStatus.PendingApproval)
            {
                ticket.Responded(Now);
            }

            await NotifyRequesterAsync(ticket, "updated with a reply", body.Body, cancellationToken);
        }
        else if (requester)
        {
            ticket.RequesterReplied(Now);
            await NotifyAssignedAsync(ticket, cancellationToken, reply: true);
        }

        await dbContext.SaveChangesAsync(cancellationToken);
        return await ViewAsync(ticket, cancellationToken);
    }

    /// <summary>
    /// Hands the ticket to someone, or to a team's queue. A helpdesk manager assigns anyone; others
    /// working the ticket can only take it themselves.
    /// </summary>
    public async Task<TicketView> AssignAsync(Guid id, AssignBody body, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(body);
        Ticket ticket = await AgentTicketAsync(id, cancellationToken);
        bool manager = (await permissions.GetCurrentAsync(cancellationToken)).Has(Permissions.Helpdesk.TicketManage);
        if (!manager && (body.AssigneeEmployeeId != currentUser.EmployeeId || (body.TeamId is { } team && team != ticket.TeamId)))
        {
            throw new ForbiddenException("TICKET_ASSIGN", "You can take a ticket yourself; a helpdesk manager assigns it to others.");
        }

        if (body.AssigneeEmployeeId is { } assignee && !await employees.IsActiveAsync(assignee, cancellationToken))
        {
            throw new DomainRuleException("TICKET_ASSIGNEE", "Assign the ticket to an active employee.");
        }

        Guid? teamId = body.TeamId ?? ticket.TeamId;
        if (body.TeamId is { } newTeam && !await dbContext.HelpdeskTeams.AnyAsync(row => row.Id == newTeam && row.IsActive, cancellationToken))
        {
            throw new DomainRuleException("TICKET_TEAM", "Choose an active team.");
        }

        ticket.Route(teamId, body.AssigneeEmployeeId);
        await dbContext.SaveChangesAsync(cancellationToken);
        await NotifyAssignedAsync(ticket, cancellationToken);
        await dbContext.SaveChangesAsync(cancellationToken);
        return await ViewAsync(ticket, cancellationToken);
    }

    public async Task<TicketView> ChangeStatusAsync(Guid id, StatusBody body, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(body);
        Ticket ticket = await AgentTicketAsync(id, cancellationToken);
        ticket.MoveTo(body.Status, body.Resolution, Now);
        string note = body.Note?.Trim() ?? string.Empty;
        if (note.Length > 0)
        {
            dbContext.TicketComments.Add(TicketComment.Write(ticket.Id, currentUser.EmployeeId, note, isInternal: false));
        }

        await dbContext.SaveChangesAsync(cancellationToken);
        string label = body.Status switch
        {
            TicketStatus.Resolved => "resolved",
            TicketStatus.WaitingOnRequester => "waiting on you",
            _ => "in progress",
        };
        string message = body.Status == TicketStatus.Resolved ? $"Resolution: {ticket.Resolution} You can reopen it within {Ticket.AutoCloseDays} days." : note;
        await NotifyRequesterAsync(ticket, label, message, cancellationToken);
        await dbContext.SaveChangesAsync(cancellationToken);
        return await ViewAsync(ticket, cancellationToken);
    }

    public async Task<TicketView> RecategoriseAsync(Guid id, RecategoriseBody body, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(body);
        Ticket ticket = await AgentTicketAsync(id, cancellationToken);
        HelpdeskCategory category = await dbContext.HelpdeskCategories.AsNoTracking().FirstOrDefaultAsync(row => row.Id == body.CategoryId, cancellationToken) ?? throw new NotFoundException(nameof(HelpdeskCategory), body.CategoryId);
        HelpdeskRequestType? type = null;
        if (body.RequestTypeId is { } typeId)
        {
            type = await dbContext.HelpdeskRequestTypes.AsNoTracking().FirstOrDefaultAsync(row => row.Id == typeId && row.CategoryId == category.Id, cancellationToken)
                ?? throw new DomainRuleException("TICKET_REQUEST_TYPE", "Choose one of the type's sub types.");
        }

        Guid? before = ticket.AssigneeEmployeeId;
        bool moved = category.Id != ticket.CategoryId || type?.Id != ticket.RequestTypeId;
        (int response, int resolution) = type?.Targets(category) ?? (category.ResponseHours, category.ResolutionHours);
        Guid? teamId = moved ? type?.TeamId ?? category.DefaultTeamId : ticket.TeamId;
        Guid? assignee = !moved ? ticket.AssigneeEmployeeId
            : ticket.Status == TicketStatus.PendingApproval ? null
            : await PickAssigneeAsync(teamId, category, cancellationToken);
        ticket.Recategorise(category, body.Priority, Now, new TicketRouting { RequestTypeId = type?.Id, TeamId = teamId, AssigneeEmployeeId = assignee, ResponseHours = response, ResolutionHours = resolution });
        await dbContext.SaveChangesAsync(cancellationToken);
        if (ticket.AssigneeEmployeeId != before)
        {
            await NotifyAssignedAsync(ticket, cancellationToken);
            await dbContext.SaveChangesAsync(cancellationToken);
        }

        return await ViewAsync(ticket, cancellationToken);
    }

    /// <summary>Who else hears about the ticket: the requester or anyone working it can change the list.</summary>
    public async Task<TicketView> SetCcAsync(Guid id, IReadOnlyList<Guid> employeeIds, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(employeeIds);
        Ticket ticket = await VisibleAsync(id, tracked: true, cancellationToken);
        if (ticket.RequesterEmployeeId != currentUser.EmployeeId && !await IsAgentAsync(ticket, cancellationToken))
        {
            throw new ForbiddenException("TICKET_CC", "Only the requester and the helpdesk change who is copied in.");
        }

        await EnsureActiveAsync(employeeIds, "TICKET_CC", "Copy in active employees only.", cancellationToken);
        ticket.SetCc(employeeIds);
        await dbContext.SaveChangesAsync(cancellationToken);
        return await ViewAsync(ticket, cancellationToken);
    }

    /// <summary>The requester's own actions on a ticket: reopen, close, cancel or rate.</summary>
    public async Task<TicketView> ReopenAsync(Guid id, string reason, CancellationToken cancellationToken)
    {
        Ticket ticket = await OwnAsync(id, cancellationToken);
        ticket.Reopen(reason, Now);
        dbContext.TicketComments.Add(TicketComment.Write(ticket.Id, currentUser.EmployeeId, $"Reopened: {reason}", isInternal: false));
        await dbContext.SaveChangesAsync(cancellationToken);
        await NotifyAssignedAsync(ticket, cancellationToken);
        await dbContext.SaveChangesAsync(cancellationToken);
        return await ViewAsync(ticket, cancellationToken);
    }

    public async Task<TicketView> CloseAsync(Guid id, CancellationToken cancellationToken)
    {
        Ticket ticket = await OwnAsync(id, cancellationToken);
        ticket.Close(Now);
        await dbContext.SaveChangesAsync(cancellationToken);
        return await ViewAsync(ticket, cancellationToken);
    }

    public async Task<TicketView> CancelAsync(Guid id, CancellationToken cancellationToken)
    {
        Ticket ticket = await OwnAsync(id, cancellationToken);
        ticket.Cancel(Now);
        await dbContext.SaveChangesAsync(cancellationToken);
        return await ViewAsync(ticket, cancellationToken);
    }

    public async Task<TicketView> RateAsync(Guid id, RateBody body, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(body);
        Ticket ticket = await OwnAsync(id, cancellationToken);
        ticket.Rate(body.Rating, body.Comment);
        await dbContext.SaveChangesAsync(cancellationToken);
        return await ViewAsync(ticket, cancellationToken);
    }

    // ----- Attachments --------------------------------------------------------------------------

    public async Task<AttachmentItem> AttachAsync(Guid id, IncomingTicketFile file, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(file);
        Ticket ticket = await VisibleAsync(id, tracked: false, cancellationToken);
        if (ticket.Status is TicketStatus.Closed or TicketStatus.Cancelled)
        {
            throw new DomainRuleException("TICKET_NOT_OPEN", "The ticket is closed; raise a new one.");
        }

        if (file.Length is <= 0 or > MaxAttachmentBytes)
        {
            throw new DomainRuleException("TICKET_FILE_SIZE", "Attach a file of up to 5 MB.");
        }

        if (await dbContext.TicketAttachments.CountAsync(row => row.TicketId == id, cancellationToken) >= MaxAttachments)
        {
            throw new DomainRuleException("TICKET_FILE_COUNT", $"A ticket holds at most {MaxAttachments} files.");
        }

        byte[] head = new byte[8];
        await using (Stream peek = file.Open())
        {
            int read = await peek.ReadAtLeastAsync(head, head.Length, throwOnEndOfStream: false, cancellationToken);
            head = head[..read];
        }

        string contentType = Sniff(head) ?? throw new DomainRuleException("TICKET_FILE_TYPE", "Attach a PDF, JPEG or PNG file.");
        Guid attachmentId = Guid.CreateVersion7();
        string fileName = Path.GetFileName(file.FileName);
        StoredFile stored;
        await using (Stream content = file.Open())
        {
            stored = await fileStorage.SaveAsync(new FileToStore { Content = content, RelativeKey = $"helpdesk/{id:N}/{attachmentId:N}", ContentType = contentType }, cancellationToken);
        }

        var attachment = TicketAttachment.Create(attachmentId, id, currentUser.EmployeeId, string.IsNullOrWhiteSpace(fileName) ? "file" : fileName, contentType, stored.SizeBytes, stored.StorageKey);
        dbContext.TicketAttachments.Add(attachment);
        try
        {
            await dbContext.SaveChangesAsync(cancellationToken);
        }
        catch
        {
            await fileStorage.DeleteAsync(stored.StorageKey, CancellationToken.None);
            throw;
        }

        string? uploader = currentUser.EmployeeId is { } me ? (await NamesAsync([me], cancellationToken)).GetValueOrDefault(me) : null;
        return new AttachmentItem(attachment.Id, attachment.FileName, attachment.ContentType, attachment.SizeBytes, uploader, attachment.CreatedDate == default ? Now : attachment.CreatedDate);
    }

    public async Task<AttachmentContent> OpenAttachmentAsync(Guid id, Guid attachmentId, CancellationToken cancellationToken)
    {
        await VisibleAsync(id, tracked: false, cancellationToken);
        TicketAttachment attachment = await dbContext.TicketAttachments.AsNoTracking().FirstOrDefaultAsync(row => row.Id == attachmentId && row.TicketId == id, cancellationToken)
            ?? throw new NotFoundException(nameof(TicketAttachment), attachmentId);
        return new AttachmentContent(await fileStorage.OpenReadAsync(attachment.StorageKey, cancellationToken), attachment.ContentType, attachment.FileName);
    }

    // ----- Sweep and dashboard ------------------------------------------------------------------

    /// <summary>
    /// Marks missed targets and tells whoever works the ticket (or the team lead, or the desk owner
    /// when nobody does), the team lead as well, and the desk owner when a resolution target is
    /// missed; closes tickets resolved over a week ago.
    /// </summary>
    public async Task<(int Breached, int Closed)> SweepAsync(CancellationToken cancellationToken)
    {
        DateTime now = Now;
        List<Ticket> open = await dbContext.Tickets
            .Where(row => (row.Status == TicketStatus.Open || row.Status == TicketStatus.InProgress || row.Status == TicketStatus.WaitingOnRequester)
                && row.PausedAt == null
                && ((!row.ResponseBreached && row.FirstRespondedAt == null && row.ResponseDueAt < now) || (!row.ResolutionBreached && row.ResolutionDueAt < now)))
            .ToListAsync(cancellationToken);
        Dictionary<Guid, Guid?> owners = await dbContext.HelpdeskCategories.AsNoTracking().ToDictionaryAsync(row => row.Id, row => row.OwnerEmployeeId, cancellationToken);
        Dictionary<Guid, Guid?> leads = await dbContext.HelpdeskTeams.AsNoTracking().ToDictionaryAsync(row => row.Id, row => row.LeadEmployeeId, cancellationToken);
        List<(Ticket Ticket, string Kind)> breaches = [];
        foreach (Ticket ticket in open)
        {
            (bool response, bool resolution) = ticket.CheckSla(now);
            if (response)
            {
                breaches.Add((ticket, "response"));
            }

            if (resolution)
            {
                breaches.Add((ticket, "resolution"));
            }
        }

        DateTime cutoff = now.AddDays(-Ticket.AutoCloseDays);
        List<Ticket> stale = await dbContext.Tickets.Where(row => row.Status == TicketStatus.Resolved && row.ResolvedAt < cutoff).ToListAsync(cancellationToken);
        foreach (Ticket ticket in stale)
        {
            ticket.Close(now);
        }

        foreach ((Ticket ticket, string kind) in breaches)
        {
            Guid? lead = ticket.TeamId is { } team ? leads.GetValueOrDefault(team) : null;
            Guid? owner = owners.GetValueOrDefault(ticket.CategoryId);
            HashSet<Guid> recipients = [];
            if ((ticket.AssigneeEmployeeId ?? lead ?? owner) is { } first)
            {
                recipients.Add(first);
            }

            if (lead is { } teamLead)
            {
                recipients.Add(teamLead);
            }

            if (kind == "resolution" && owner is { } deskOwner)
            {
                recipients.Add(deskOwner);
            }

            if (recipients.Count == 0)
            {
                continue;
            }

            await notifier.NotifyAsync(
                new NotificationRequest(
                    NotificationTemplates.TicketSlaBreached,
                    [.. recipients.Select(id => new NotificationRecipient(id))],
                    new Dictionary<string, string>
                    {
                        ["number"] = ticket.Number,
                        ["subject"] = ticket.Subject,
                        ["kind"] = kind,
                        ["dueAt"] = await clock.FormatAsync(kind == "response" ? ticket.ResponseDueAt : ticket.ResolutionDueAt, cancellationToken: cancellationToken),
                    },
                    $"/helpdesk/tickets/{ticket.Id}"),
                cancellationToken);
        }

        // Last, because notifications commit with the caller's save.
        await dbContext.SaveChangesAsync(cancellationToken);
        return (breaches.Count, stale.Count);
    }

    public async Task<HelpdeskDashboard> DashboardAsync(CancellationToken cancellationToken)
    {
        DateTime now = Now;
        DateTime since = now.AddDays(-90);
        List<Ticket> rows = await (await AgentTicketsAsync(cancellationToken))
            .Where(row => row.CreatedDate >= since || row.ResolvedAt >= since || row.Status == TicketStatus.Open || row.Status == TicketStatus.InProgress || row.Status == TicketStatus.WaitingOnRequester || row.Status == TicketStatus.PendingApproval)
            .ToListAsync(cancellationToken);
        List<HelpdeskCategory> categories = await dbContext.HelpdeskCategories.AsNoTracking().OrderBy(row => row.Name).ToListAsync(cancellationToken);
        List<Ticket> open = [.. rows.Where(row => row.IsOpen)];
        List<Ticket> working = [.. open.Where(row => row.Status != TicketStatus.PendingApproval)];
        List<Ticket> resolved = [.. rows.Where(row => row.ResolvedAt != null)];
        List<Ticket> responded = [.. rows.Where(row => row.FirstRespondedAt != null || row.ResponseBreached)];
        List<int> ratings = [.. rows.Where(row => row.SatisfactionRating != null).Select(row => row.SatisfactionRating!.Value)];

        TimeZoneInfo zone = await clock.GetTimeZoneAsync(cancellationToken);
        DateOnly today = await clock.TodayAsync(cancellationToken);
        DateTime endOfToday = await clock.ToUtcAsync(today.AddDays(1), TimeOnly.MinValue, cancellationToken);
        DateOnly Local(DateTime utc) => DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(utc, DateTimeKind.Utc), zone));

        List<DayCount> trend = [.. Enumerable.Range(0, 14).Select(offset => today.AddDays(offset - 13)).Select(day => new DayCount(
            day,
            rows.Count(row => Local(row.CreatedDate) == day),
            rows.Count(row => row.ResolvedAt is { } at && Local(at) == day)))];

        List<DeskStat> desks = [.. categories.Where(row => row.IsActive || open.Any(ticket => ticket.CategoryId == row.Id)).Select(category =>
        {
            List<Ticket> mine = [.. open.Where(row => row.CategoryId == category.Id)];
            List<Ticket> judged = [.. rows.Where(row => row.CategoryId == category.Id && (row.ResolvedAt != null || row.ResolutionBreached))];
            return new DeskStat(
                category.Id, category.Code, category.Name, category.Color, category.Icon,
                mine.Count,
                mine.Count(row => row.Status == TicketStatus.Open),
                mine.Count(row => row.Status == TicketStatus.InProgress),
                mine.Count(row => row.Status == TicketStatus.WaitingOnRequester),
                mine.Count(row => row.Status == TicketStatus.PendingApproval),
                judged.Count == 0 ? 100 : Math.Round(100.0 * judged.Count(row => !row.ResolutionBreached) / judged.Count, 1));
        })];

        List<IGrouping<Guid, Ticket>> byAssignee = [.. working.Where(row => row.AssigneeEmployeeId != null).GroupBy(row => row.AssigneeEmployeeId!.Value)];
        Dictionary<Guid, string> names = await NamesAsync(byAssignee.Select(group => group.Key), cancellationToken);
        List<WorkloadItem> workload = [.. byAssignee
            .Select(group => new WorkloadItem(group.Key, names.GetValueOrDefault(group.Key), group.Count(), group.Count(row => row.ResponseBreached || row.ResolutionBreached)))
            .OrderByDescending(row => row.Open).Take(8)];

        Dictionary<Guid, string> categoryNames = categories.ToDictionary(row => row.Id, row => row.Name);
        return new HelpdeskDashboard(
            open.Count,
            working.Count(row => row.AssigneeEmployeeId == null),
            open.Count(row => row.ResponseBreached),
            open.Count(row => row.ResolutionBreached),
            resolved.Count == 0 ? null : Math.Round(resolved.Average(row => Math.Max(0, (row.ResolvedAt!.Value - row.CreatedDate).TotalHours - (row.PausedMinutes / 60.0))), 1),
            ratings.Count == 0 ? null : Math.Round(ratings.Average(), 2),
            responded.Count == 0 ? 100 : Math.Round(100.0 * responded.Count(row => !row.ResponseBreached) / responded.Count, 1),
            open.GroupBy(row => categoryNames.GetValueOrDefault(row.CategoryId) ?? "Other").ToDictionary(group => group.Key, group => group.Count()),
            open.GroupBy(row => row.Priority.ToString()).ToDictionary(group => group.Key, group => group.Count()),
            working.Count(row => row.PausedAt == null && !row.ResolutionBreached && row.ResolutionDueAt >= now && row.ResolutionDueAt < endOfToday),
            open.Count(row => row.Status == TicketStatus.PendingApproval),
            ratings.Count,
            desks,
            trend,
            workload,
            await MyTeamIdsAsync(cancellationToken));
    }

    // ----- Knowledge base -----------------------------------------------------------------------

    public async Task<IReadOnlyList<ArticleItem>> ArticlesAsync(string? search, Guid? categoryId, CancellationToken cancellationToken)
    {
        bool manager = (await permissions.GetCurrentAsync(cancellationToken)).Has(Permissions.Helpdesk.KnowledgeManage);
        IQueryable<KnowledgeArticle> rows = dbContext.KnowledgeArticles.AsNoTracking();
        if (!manager)
        {
            rows = rows.Where(row => row.IsPublished);
        }

        if (categoryId is { } category)
        {
            rows = rows.Where(row => row.CategoryId == category);
        }

        List<KnowledgeArticle> articles = await rows.ToListAsync(cancellationToken);
        string[] terms = (search ?? string.Empty).ToLowerInvariant().Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        IEnumerable<KnowledgeArticle> ranked = terms.Length == 0
            ? articles.OrderByDescending(row => row.Views)
            : articles
                .Select(row => (Article: row, Score: terms.Sum(term => Score(row, term))))
                .Where(row => row.Score > 0)
                .OrderByDescending(row => row.Score).ThenByDescending(row => row.Article.HelpfulVotes)
                .Select(row => row.Article);
        Dictionary<Guid, string> categories = await dbContext.HelpdeskCategories.AsNoTracking().ToDictionaryAsync(row => row.Id, row => row.Name, cancellationToken);
        return [.. ranked.Take(50).Select(row => Item(row, categories))];
    }

    public async Task<ArticleView> ArticleAsync(Guid id, CancellationToken cancellationToken)
    {
        bool manager = (await permissions.GetCurrentAsync(cancellationToken)).Has(Permissions.Helpdesk.KnowledgeManage);
        KnowledgeArticle article = await dbContext.KnowledgeArticles.FirstOrDefaultAsync(row => row.Id == id && (manager || row.IsPublished), cancellationToken) ?? throw new NotFoundException(nameof(KnowledgeArticle), id);
        article.Viewed();
        await dbContext.SaveChangesAsync(cancellationToken);
        return await ArticleViewAsync(article, cancellationToken);
    }

    public async Task<ArticleView> SaveArticleAsync(Guid? id, ArticleBody body, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(body);
        if (body.CategoryId is { } category && !await dbContext.HelpdeskCategories.AnyAsync(row => row.Id == category, cancellationToken))
        {
            throw new NotFoundException(nameof(HelpdeskCategory), category);
        }

        KnowledgeArticle article;
        if (id is { } existing)
        {
            article = await dbContext.KnowledgeArticles.FirstOrDefaultAsync(row => row.Id == existing, cancellationToken) ?? throw new NotFoundException(nameof(KnowledgeArticle), existing);
            article.Update(body.CategoryId, body.Title, body.Body, body.Tags, body.Publish);
        }
        else
        {
            article = KnowledgeArticle.Write(body.CategoryId, body.Title, body.Body, body.Tags, body.Publish);
            dbContext.KnowledgeArticles.Add(article);
        }

        await dbContext.SaveChangesAsync(cancellationToken);
        return await ArticleViewAsync(article, cancellationToken);
    }

    public async Task<ArticleView> VoteAsync(Guid id, bool helpful, CancellationToken cancellationToken)
    {
        KnowledgeArticle article = await dbContext.KnowledgeArticles.FirstOrDefaultAsync(row => row.Id == id && row.IsPublished, cancellationToken) ?? throw new NotFoundException(nameof(KnowledgeArticle), id);
        article.Vote(helpful);
        await dbContext.SaveChangesAsync(cancellationToken);
        return await ArticleViewAsync(article, cancellationToken);
    }

    // ----- Internals ----------------------------------------------------------------------------

    /// <summary>The document type its first bytes declare: PDF, JPEG or PNG; anything else is refused.</summary>
    internal static string? Sniff(ReadOnlySpan<byte> head)
    {
        if (head.StartsWith("%PDF"u8))
        {
            return "application/pdf";
        }

        if (head.Length >= 3 && head[0] == 0xFF && head[1] == 0xD8 && head[2] == 0xFF)
        {
            return "image/jpeg";
        }

        return head.StartsWith((byte[])[0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A]) ? "image/png" : null;
    }

    private static int Score(KnowledgeArticle article, string term)
        => (article.Title.Contains(term, StringComparison.OrdinalIgnoreCase) ? 5 : 0)
            + (article.Tags?.Contains(term, StringComparison.OrdinalIgnoreCase) == true ? 3 : 0)
            + (article.Body.Contains(term, StringComparison.OrdinalIgnoreCase) ? 1 : 0);

    private static ArticleItem Item(KnowledgeArticle row, Dictionary<Guid, string> categories)
        => new(row.Id, row.CategoryId, row.CategoryId is { } category ? categories.GetValueOrDefault(category) : null, row.Title, row.Tags, row.IsPublished, row.Views, row.HelpfulVotes, row.UnhelpfulVotes, row.ModifiedDate ?? row.CreatedDate);

    private async Task<ArticleView> ArticleViewAsync(KnowledgeArticle article, CancellationToken cancellationToken)
    {
        Dictionary<Guid, string> categories = await dbContext.HelpdeskCategories.AsNoTracking().ToDictionaryAsync(row => row.Id, row => row.Name, cancellationToken);
        return new ArticleView(Item(article, categories), article.Body);
    }

    private Guid Me() => currentUser.EmployeeId ?? throw new DomainRuleException("HELPDESK_NO_EMPLOYEE", "Your account is not linked to an employee record.");

    /// <summary>The project a project-manager approval needs: one the requester is on now.</summary>
    private async Task<Guid?> ProjectForAsync(HelpdeskRequestType? type, Guid requester, Guid? projectId, CancellationToken cancellationToken)
    {
        if (type?.Approval != HelpdeskApproval.ProjectManager)
        {
            return null;
        }

        if (projectId is not { } project)
        {
            throw new DomainRuleException("TICKET_PROJECT", "Choose the project this is for; its project manager approves it.");
        }

        if (!(await projects.MembershipsAsync(requester, cancellationToken)).Any(row => row.ProjectId == project && row.IsActive))
        {
            throw new DomainRuleException("TICKET_PROJECT", "Choose a project the person is on now.");
        }

        return project;
    }

    /// <summary>
    /// Who must approve before the team starts, per the request type. Nobody when the approver is the
    /// requester or the person raising it: they have, in effect, already agreed.
    /// </summary>
    private async Task<Guid?> ApproverAsync(HelpdeskRequestType? type, HelpdeskCategory category, EmployeeSummary requester, Guid? projectId, Guid raisedBy, CancellationToken cancellationToken)
    {
        Guid? approver = type?.Approval switch
        {
            HelpdeskApproval.ReportingManager => requester.ManagerEmployeeId ?? category.OwnerEmployeeId
                ?? throw new DomainRuleException("TICKET_APPROVER", $"Nobody can approve this: {requester.DisplayName} has no reporting manager and the desk has no owner."),
            HelpdeskApproval.ProjectManager => (await projects.GetManyAsync([projectId!.Value], cancellationToken)).GetValueOrDefault(projectId.Value)?.ProjectManagerEmployeeId
                ?? throw new DomainRuleException("TICKET_APPROVER", "The project has no project manager to approve this."),
            HelpdeskApproval.DeskOwner => category.OwnerEmployeeId
                ?? throw new DomainRuleException("TICKET_APPROVER", $"The {category.Name} desk has no owner to approve this."),
            _ => null,
        };
        return approver == requester.Id || approver == raisedBy ? null : approver;
    }

    /// <summary>The team's next person by its rule; the desk owner when there is no team or it has nobody in it.</summary>
    private async Task<Guid?> PickAssigneeAsync(Guid? teamId, HelpdeskCategory category, CancellationToken cancellationToken)
    {
        HelpdeskTeam? team = teamId is { } id ? await dbContext.HelpdeskTeams.FirstOrDefaultAsync(row => row.Id == id, cancellationToken) : null;
        if (team is null || !team.IsActive || team.MemberEmployeeIds.Count == 0)
        {
            return category.OwnerEmployeeId;
        }

        List<Guid> members = [.. team.MemberEmployeeIds];
        Dictionary<Guid, int> load = await dbContext.Tickets.AsNoTracking()
            .Where(row => row.AssigneeEmployeeId != null && members.Contains(row.AssigneeEmployeeId.Value)
                && (row.Status == TicketStatus.Open || row.Status == TicketStatus.InProgress || row.Status == TicketStatus.WaitingOnRequester))
            .GroupBy(row => row.AssigneeEmployeeId!.Value)
            .Select(group => new { group.Key, Count = group.Count() })
            .ToDictionaryAsync(row => row.Key, row => row.Count, cancellationToken);
        return team.PickAssignee(load);
    }

    private async Task EnsureActiveAsync(IReadOnlyList<Guid> employeeIds, string code, string message, CancellationToken cancellationToken)
    {
        foreach (Guid id in employeeIds.Distinct())
        {
            if (!await employees.IsActiveAsync(id, cancellationToken))
            {
                throw new DomainRuleException(code, message);
            }
        }
    }

    private async Task<List<Guid>> MyTeamIdsAsync(CancellationToken cancellationToken)
    {
        if (currentUser.EmployeeId is not { } me)
        {
            return [];
        }

        List<HelpdeskTeam> teams = await dbContext.HelpdeskTeams.AsNoTracking().Where(row => row.IsActive).ToListAsync(cancellationToken);
        return [.. teams.Where(team => team.Includes(me)).Select(team => team.Id)];
    }

    /// <summary>
    /// Tickets the helpdesk sees: every ticket for helpdesk managers; for viewers, every ticket but
    /// confidential ones, which only the assignee and the ticket's team see; for anyone else, the
    /// tickets assigned to them or to their teams.
    /// </summary>
    private async Task<IQueryable<Ticket>> AgentTicketsAsync(CancellationToken cancellationToken)
    {
        PermissionSet granted = await permissions.GetCurrentAsync(cancellationToken);
        Guid? me = currentUser.EmployeeId;
        IQueryable<Ticket> rows = dbContext.Tickets.AsNoTracking();
        if (granted.Has(Permissions.Helpdesk.TicketManage))
        {
            return rows;
        }

        List<Guid> teams = await MyTeamIdsAsync(cancellationToken);
        return granted.Has(Permissions.Helpdesk.TicketView)
            ? rows.Where(row => !row.IsConfidential || row.AssigneeEmployeeId == me || (row.TeamId != null && teams.Contains(row.TeamId.Value)))
            : rows.Where(row => row.AssigneeEmployeeId == me || (row.TeamId != null && teams.Contains(row.TeamId.Value)));
    }

    private async Task<bool> IsAgentAsync(Ticket ticket, CancellationToken cancellationToken)
    {
        PermissionSet granted = await permissions.GetCurrentAsync(cancellationToken);
        if (granted.Has(Permissions.Helpdesk.TicketManage)
            || (ticket.AssigneeEmployeeId is not null && ticket.AssigneeEmployeeId == currentUser.EmployeeId)
            || (granted.Has(Permissions.Helpdesk.TicketView) && !ticket.IsConfidential))
        {
            return true;
        }

        return ticket.TeamId is { } team && currentUser.EmployeeId is { } me
            && (await dbContext.HelpdeskTeams.AsNoTracking().FirstOrDefaultAsync(row => row.Id == team, cancellationToken))?.Includes(me) == true;
    }

    /// <summary>The requester, whoever raised it for them, the approver, people copied in, and the helpdesk.</summary>
    private async Task<Ticket> VisibleAsync(Guid id, bool tracked, CancellationToken cancellationToken)
    {
        IQueryable<Ticket> source = tracked ? dbContext.Tickets : dbContext.Tickets.AsNoTracking();
        Ticket ticket = await source.FirstOrDefaultAsync(row => row.Id == id, cancellationToken) ?? throw new NotFoundException(nameof(Ticket), id);
        Guid? me = currentUser.EmployeeId;
        bool involved = me is { } self
            && (ticket.RequesterEmployeeId == self || ticket.RaisedByEmployeeId == self || ticket.ApproverEmployeeId == self || ticket.CcEmployeeIds.Contains(self));
        return involved || await IsAgentAsync(ticket, cancellationToken) ? ticket : throw new NotFoundException(nameof(Ticket), id);
    }

    /// <summary>A ticket the caller works on: a helpdesk manager, a viewer on a non-confidential ticket, its assignee or its team.</summary>
    private async Task<Ticket> AgentTicketAsync(Guid id, CancellationToken cancellationToken)
    {
        Ticket ticket = await dbContext.Tickets.FirstOrDefaultAsync(row => row.Id == id, cancellationToken) ?? throw new NotFoundException(nameof(Ticket), id);
        return await IsAgentAsync(ticket, cancellationToken) ? ticket : throw new NotFoundException(nameof(Ticket), id);
    }

    /// <summary>A ticket waiting for the caller's approval; a helpdesk manager may decide for an approver who is away.</summary>
    private async Task<Ticket> ApprovableAsync(Guid id, CancellationToken cancellationToken)
    {
        Ticket ticket = await dbContext.Tickets.FirstOrDefaultAsync(row => row.Id == id, cancellationToken) ?? throw new NotFoundException(nameof(Ticket), id);
        bool approver = ticket.ApproverEmployeeId is not null && ticket.ApproverEmployeeId == currentUser.EmployeeId;
        return approver || (await permissions.GetCurrentAsync(cancellationToken)).Has(Permissions.Helpdesk.TicketManage)
            ? ticket
            : throw new NotFoundException(nameof(Ticket), id);
    }

    private async Task<Ticket> OwnAsync(Guid id, CancellationToken cancellationToken)
        => await dbContext.Tickets.FirstOrDefaultAsync(row => row.Id == id && (row.RequesterEmployeeId == currentUser.EmployeeId || row.RaisedByEmployeeId == currentUser.EmployeeId), cancellationToken)
            ?? throw new NotFoundException(nameof(Ticket), id);

    private async Task<string> NextNumberAsync(CancellationToken cancellationToken)
    {
        const string prefix = "TKT-";
        List<string> taken = await dbContext.Tickets.IgnoreQueryFilters([QueryFilters.SoftDelete]).Select(row => row.Number).ToListAsync(cancellationToken);
        int next = taken.Select(number => int.TryParse(number.AsSpan(prefix.Length), NumberStyles.Integer, CultureInfo.InvariantCulture, out int value) ? value : 0).DefaultIfEmpty(0).Max() + 1;
        return $"{prefix}{next:000000}";
    }

    private async Task NotifyAssignedAsync(Ticket ticket, CancellationToken cancellationToken, bool reply = false)
    {
        if (ticket.AssigneeEmployeeId is not { } assignee || assignee == currentUser.EmployeeId)
        {
            return;
        }

        if (reply)
        {
            await notifier.NotifyAsync(
                new NotificationRequest(
                    NotificationTemplates.TicketCcUpdate,
                    [new NotificationRecipient(assignee)],
                    new Dictionary<string, string> { ["number"] = ticket.Number, ["subject"] = ticket.Subject, ["status"] = "updated by the requester", ["note"] = string.Empty },
                    $"/helpdesk/tickets/{ticket.Id}"),
                cancellationToken);
            return;
        }

        await notifier.NotifyAsync(
            new NotificationRequest(
                NotificationTemplates.TicketAssigned,
                [new NotificationRecipient(assignee)],
                new Dictionary<string, string>
                {
                    ["number"] = ticket.Number,
                    ["subject"] = ticket.Subject,
                    ["priority"] = ticket.Priority.ToString(),
                    ["dueAt"] = await clock.FormatAsync(ticket.ResponseDueAt, cancellationToken: cancellationToken),
                },
                $"/helpdesk/tickets/{ticket.Id}"),
            cancellationToken);
    }

    private Task NotifyApproverAsync(Ticket ticket, Guid approver, string requesterName, string what, CancellationToken cancellationToken)
        => notifier.NotifyAsync(
            new NotificationRequest(
                NotificationTemplates.TicketApprovalRequested,
                [new NotificationRecipient(approver)],
                new Dictionary<string, string> { ["number"] = ticket.Number, ["subject"] = ticket.Subject, ["requesterName"] = requesterName, ["requestType"] = what },
                $"/me/tickets/{ticket.Id}"),
            cancellationToken);

    /// <summary>Tells the requester, and separately the people copied in, unless they made the change themselves.</summary>
    private async Task NotifyRequesterAsync(Ticket ticket, string status, string note, CancellationToken cancellationToken)
    {
        string shortNote = note.Length > 300 ? note[..300] + "..." : note;
        Dictionary<string, string> values = new() { ["number"] = ticket.Number, ["subject"] = ticket.Subject, ["status"] = status, ["note"] = shortNote };
        if (ticket.RequesterEmployeeId != currentUser.EmployeeId)
        {
            await notifier.NotifyAsync(new NotificationRequest(NotificationTemplates.TicketUpdate, [new NotificationRecipient(ticket.RequesterEmployeeId)], values, $"/me/tickets/{ticket.Id}"), cancellationToken);
        }

        List<NotificationRecipient> cc = [.. ticket.CcEmployeeIds.Where(id => id != currentUser.EmployeeId).Select(id => new NotificationRecipient(id))];
        if (cc.Count > 0)
        {
            await notifier.NotifyAsync(new NotificationRequest(NotificationTemplates.TicketCcUpdate, cc, values, $"/me/tickets/{ticket.Id}"), cancellationToken);
        }
    }

    private async Task<Dictionary<Guid, string>> NamesAsync(IEnumerable<Guid> ids, CancellationToken cancellationToken)
        => (await employees.GetManyAsync(ids.Distinct(), cancellationToken)).ToDictionary(person => person.Id, person => person.DisplayName);

    private async Task<TicketView> ViewAsync(Ticket ticket, CancellationToken cancellationToken)
    {
        bool agent = await IsAgentAsync(ticket, cancellationToken);
        List<TicketComment> comments = await dbContext.TicketComments.AsNoTracking()
            .Where(row => row.TicketId == ticket.Id && (agent || !row.IsInternal))
            .OrderBy(row => row.CreatedDate).ToListAsync(cancellationToken);
        List<TicketAttachment> files = await dbContext.TicketAttachments.AsNoTracking().Where(row => row.TicketId == ticket.Id).OrderBy(row => row.CreatedDate).ToListAsync(cancellationToken);
        EmployeeSummary? requester = await employees.GetAsync(ticket.RequesterEmployeeId, cancellationToken);
        Dictionary<Guid, string> names = await NamesAsync(
            comments.Where(row => row.AuthorEmployeeId != null).Select(row => row.AuthorEmployeeId!.Value)
                .Concat(files.Where(row => row.UploadedByEmployeeId != null).Select(row => row.UploadedByEmployeeId!.Value))
                .Concat(ticket.CcEmployeeIds)
                .Concat(requester?.ManagerEmployeeId is { } manager ? [manager] : []),
            cancellationToken);
        string? projectName = ticket.ProjectId is { } project ? (await projects.GetManyAsync([project], cancellationToken)).GetValueOrDefault(project)?.Name : null;
        bool seesConfidential = agent && (await permissions.GetCurrentAsync(cancellationToken)).Has(Permissions.Helpdesk.TicketManage);
        List<TicketItem> recent = agent
            ? await ItemsAsync(await dbContext.Tickets.AsNoTracking().Where(row => row.RequesterEmployeeId == ticket.RequesterEmployeeId && row.Id != ticket.Id && (seesConfidential || !row.IsConfidential)).OrderByDescending(row => row.CreatedDate).Take(5).ToListAsync(cancellationToken), cancellationToken)
            : [];
        Guid? me = currentUser.EmployeeId;
        return new TicketView(
            (await ItemsAsync([ticket], cancellationToken))[0],
            ticket.Description,
            ticket.Resolution,
            ticket.SatisfactionComment,
            ticket.ReopenCount,
            [.. comments.Select(row => new CommentItem(row.Id, row.AuthorEmployeeId, row.AuthorEmployeeId is { } author ? names.GetValueOrDefault(author) : null, row.Body, row.IsInternal, row.CreatedDate))],
            agent,
            ticket.RequesterEmployeeId == me || (ticket.RaisedByEmployeeId is not null && ticket.RaisedByEmployeeId == me),
            ticket.Status == TicketStatus.PendingApproval && ticket.ApproverEmployeeId is not null && ticket.ApproverEmployeeId == me,
            ticket.FieldValues,
            [.. ticket.CcEmployeeIds.Select(id => new PersonRef(id, names.GetValueOrDefault(id)))],
            [.. files.Select(row => new AttachmentItem(row.Id, row.FileName, row.ContentType, row.SizeBytes, row.UploadedByEmployeeId is { } by ? names.GetValueOrDefault(by) : null, row.CreatedDate))],
            ticket.ProjectId,
            projectName,
            ticket.ApprovalNote,
            ticket.ApprovalDecidedAt,
            requester is null ? null : new RequesterCard(requester.Id, requester.DisplayName, requester.EmployeeCode, requester.Designation, agent ? requester.OfficialEmail : null, requester.ManagerEmployeeId is { } boss ? names.GetValueOrDefault(boss) : null),
            recent);
    }

    private async Task<List<TicketItem>> ItemsAsync(List<Ticket> tickets, CancellationToken cancellationToken)
    {
        if (tickets.Count == 0)
        {
            return [];
        }

        Dictionary<Guid, string> categories = await dbContext.HelpdeskCategories.AsNoTracking().ToDictionaryAsync(row => row.Id, row => row.Name, cancellationToken);
        List<Guid> typeIds = [.. tickets.Where(row => row.RequestTypeId != null).Select(row => row.RequestTypeId!.Value).Distinct()];
        Dictionary<Guid, string> types = typeIds.Count == 0 ? [] : await dbContext.HelpdeskRequestTypes.AsNoTracking().Where(row => typeIds.Contains(row.Id)).ToDictionaryAsync(row => row.Id, row => row.Name, cancellationToken);
        Dictionary<Guid, string> teams = await dbContext.HelpdeskTeams.AsNoTracking().ToDictionaryAsync(row => row.Id, row => row.Name, cancellationToken);
        Dictionary<Guid, string> names = await NamesAsync(
            tickets.Select(row => row.RequesterEmployeeId)
                .Concat(tickets.Where(row => row.AssigneeEmployeeId != null).Select(row => row.AssigneeEmployeeId!.Value))
                .Concat(tickets.Where(row => row.ApproverEmployeeId != null).Select(row => row.ApproverEmployeeId!.Value))
                .Concat(tickets.Where(row => row.RaisedByEmployeeId != null).Select(row => row.RaisedByEmployeeId!.Value)),
            cancellationToken);
        return [.. tickets.Select(row => new TicketItem(
            row.Id, row.Number, row.RequesterEmployeeId, names.GetValueOrDefault(row.RequesterEmployeeId), row.CategoryId, categories.GetValueOrDefault(row.CategoryId) ?? string.Empty,
            row.Subject, row.Priority, row.Status, row.AssigneeEmployeeId, row.AssigneeEmployeeId is { } assignee ? names.GetValueOrDefault(assignee) : null, row.IsConfidential,
            row.CreatedDate, row.ResponseDueAt, row.ResolutionDueAt, row.FirstRespondedAt, row.ResolvedAt, row.ResponseBreached, row.ResolutionBreached, row.SatisfactionRating,
            row.RequestTypeId, row.RequestTypeId is { } type ? types.GetValueOrDefault(type) : null,
            row.TeamId, row.TeamId is { } team ? teams.GetValueOrDefault(team) : null,
            row.Approval, row.ApproverEmployeeId, row.ApproverEmployeeId is { } approver ? names.GetValueOrDefault(approver) : null,
            row.PausedAt,
            row.RaisedByEmployeeId, row.RaisedByEmployeeId is { } by ? names.GetValueOrDefault(by) : null))];
    }
}

/// <summary>Seeds an organisation's default desks, their starter request types, and starter knowledge articles.</summary>
public sealed class HelpdeskSeeder(AppDbContext dbContext)
{
    public async Task<int> SeedDefaultsAsync(CancellationToken cancellationToken = default)
    {
        Dictionary<string, Guid> codes = await dbContext.HelpdeskCategories.IgnoreQueryFilters([QueryFilters.SoftDelete]).ToDictionaryAsync(row => row.Code, row => row.Id, cancellationToken);
        int added = 0;
        foreach ((string code, string name, string description, int response, int resolution, bool confidential) in HelpdeskDefaults.Categories.Where(row => !codes.ContainsKey(row.Code)))
        {
            var category = HelpdeskCategory.Create(code, name, description, null, response, resolution, confidential);
            dbContext.HelpdeskCategories.Add(category);
            codes[code] = category.Id;
            added++;
        }

        HashSet<Guid> typed = [.. await dbContext.HelpdeskRequestTypes.IgnoreQueryFilters([QueryFilters.SoftDelete]).Select(row => row.CategoryId).Distinct().ToListAsync(cancellationToken)];
        int order = 0;
        foreach ((string category, string name, HelpdeskApproval approval, RequestField[] fields) in HelpdeskDefaults.RequestTypes)
        {
            order++;
            if (codes.TryGetValue(category, out Guid categoryId) && !typed.Contains(categoryId))
            {
                dbContext.HelpdeskRequestTypes.Add(HelpdeskRequestType.Create(categoryId, name, null, null, approval, null, null, fields, order));
                added++;
            }
        }

        if (!await dbContext.KnowledgeArticles.IgnoreQueryFilters([QueryFilters.SoftDelete]).AnyAsync(cancellationToken))
        {
            foreach ((string category, string title, string body, string tags) in HelpdeskDefaults.Articles)
            {
                dbContext.KnowledgeArticles.Add(KnowledgeArticle.Write(codes.GetValueOrDefault(category), title, body, tags, publish: true));
                added++;
            }
        }

        await dbContext.SaveChangesAsync(cancellationToken);
        return added;
    }
}
