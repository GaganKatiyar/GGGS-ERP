using Gggs.BuildingBlocks.Application;
using Gggs.BuildingBlocks.Domain.Exceptions;
using Gggs.Data;
using Gggs.Modules.Employee.Contracts;
using Gggs.Modules.Helpdesk.Domain;
using Gggs.Modules.Helpdesk.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace Gggs.Modules.Helpdesk.Application;

public sealed record RequestTypeItem(
    Guid Id,
    Guid CategoryId,
    string Name,
    string? Description,
    Guid? TeamId,
    string? TeamName,
    HelpdeskApproval Approval,
    int? ResponseHours,
    int? ResolutionHours,
    int EffectiveResponseHours,
    int EffectiveResolutionHours,
    IReadOnlyList<RequestField> Fields,
    int SortOrder,
    bool IsActive);

public sealed record CategoryItem(
    Guid Id,
    string Code,
    string Name,
    string? Description,
    Guid? OwnerEmployeeId,
    string? OwnerName,
    int ResponseHours,
    int ResolutionHours,
    bool IsConfidential,
    bool IsActive,
    Guid? DefaultTeamId = null,
    string? DefaultTeamName = null,
    string? Color = null,
    string? Icon = null,
    IReadOnlyList<RequestTypeItem>? RequestTypes = null,
    int OpenTickets = 0);

public sealed record CategoryBody(
    string Code,
    string Name,
    string? Description,
    Guid? OwnerEmployeeId,
    int ResponseHours,
    int ResolutionHours,
    bool IsConfidential,
    bool IsActive = true,
    Guid? DefaultTeamId = null,
    string? Color = null,
    string? Icon = null);

public sealed record RequestTypeBody(
    string Name,
    string? Description,
    Guid? TeamId,
    HelpdeskApproval Approval,
    int? ResponseHours,
    int? ResolutionHours,
    IReadOnlyList<RequestField>? Fields,
    int SortOrder = 0,
    bool IsActive = true);

public sealed record TeamMemberItem(Guid EmployeeId, string? Name, int OpenTickets);

public sealed record TeamItem(
    Guid Id,
    string Name,
    Guid? LeadEmployeeId,
    string? LeadName,
    TeamAssignment Assignment,
    IReadOnlyList<TeamMemberItem> Members,
    IReadOnlyList<string> Desks,
    bool IsActive);

public sealed record TeamBody(string Name, Guid? LeadEmployeeId, TeamAssignment Assignment, IReadOnlyList<Guid> MemberEmployeeIds, bool IsActive = true);

/// <summary>
/// Helpdesk set-up: desks (categories) with their owner, default team and targets; the request types
/// under each desk; and the resolver teams that work them.
/// </summary>
internal sealed class HelpdeskSetupService(AppDbContext dbContext, IEmployeeDirectory employees)
{
    // ----- Desks --------------------------------------------------------------------------------

    public async Task<IReadOnlyList<CategoryItem>> CategoriesAsync(CancellationToken cancellationToken)
    {
        List<HelpdeskCategory> rows = await dbContext.HelpdeskCategories.AsNoTracking().OrderBy(row => row.Name).ToListAsync(cancellationToken);
        List<HelpdeskRequestType> types = await dbContext.HelpdeskRequestTypes.AsNoTracking().OrderBy(row => row.SortOrder).ThenBy(row => row.Name).ToListAsync(cancellationToken);
        Dictionary<Guid, string> teams = await dbContext.HelpdeskTeams.AsNoTracking().ToDictionaryAsync(row => row.Id, row => row.Name, cancellationToken);
        Dictionary<Guid, int> open = await dbContext.Tickets.AsNoTracking()
            .Where(row => row.Status == TicketStatus.Open || row.Status == TicketStatus.InProgress || row.Status == TicketStatus.WaitingOnRequester || row.Status == TicketStatus.PendingApproval)
            .GroupBy(row => row.CategoryId)
            .Select(group => new { group.Key, Count = group.Count() })
            .ToDictionaryAsync(row => row.Key, row => row.Count, cancellationToken);
        Dictionary<Guid, string> names = await NamesAsync(rows.Where(row => row.OwnerEmployeeId != null).Select(row => row.OwnerEmployeeId!.Value), cancellationToken);
        return [.. rows.Select(row => new CategoryItem(
            row.Id, row.Code, row.Name, row.Description, row.OwnerEmployeeId,
            row.OwnerEmployeeId is { } owner ? names.GetValueOrDefault(owner) : null,
            row.ResponseHours, row.ResolutionHours, row.IsConfidential, row.IsActive,
            row.DefaultTeamId, row.DefaultTeamId is { } team ? teams.GetValueOrDefault(team) : null,
            row.Color, row.Icon,
            [.. types.Where(type => type.CategoryId == row.Id).Select(type => TypeItem(type, row, teams))],
            open.GetValueOrDefault(row.Id)))];
    }

    public async Task<IReadOnlyList<CategoryItem>> SaveCategoryAsync(Guid? id, CategoryBody body, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(body);
        string code = (body.Code ?? string.Empty).Trim().ToUpperInvariant();
        if (await dbContext.HelpdeskCategories.AnyAsync(row => row.Code == code && row.Id != id, cancellationToken))
        {
            throw new DomainRuleException("HELPDESK_CATEGORY_CODE", $"A desk already uses the code {code}.");
        }

        if (body.OwnerEmployeeId is { } owner && !await employees.IsActiveAsync(owner, cancellationToken))
        {
            throw new DomainRuleException("HELPDESK_OWNER", "The owner must be an active employee.");
        }

        await EnsureTeamAsync(body.DefaultTeamId, cancellationToken);
        HelpdeskCategory category;
        if (id is { } existing)
        {
            category = await dbContext.HelpdeskCategories.FirstOrDefaultAsync(row => row.Id == existing, cancellationToken) ?? throw new NotFoundException(nameof(HelpdeskCategory), existing);
            category.Update(code, body.Name, body.Description, body.OwnerEmployeeId, body.ResponseHours, body.ResolutionHours, body.IsConfidential, body.IsActive);
        }
        else
        {
            category = HelpdeskCategory.Create(code, body.Name, body.Description, body.OwnerEmployeeId, body.ResponseHours, body.ResolutionHours, body.IsConfidential);
            dbContext.HelpdeskCategories.Add(category);
        }

        category.Style(body.DefaultTeamId, body.Color, body.Icon);
        await dbContext.SaveChangesAsync(cancellationToken);
        return await CategoriesAsync(cancellationToken);
    }

    // ----- Request types ------------------------------------------------------------------------

    public async Task<IReadOnlyList<CategoryItem>> SaveRequestTypeAsync(Guid categoryId, Guid? id, RequestTypeBody body, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(body);
        if (!await dbContext.HelpdeskCategories.AnyAsync(row => row.Id == categoryId, cancellationToken))
        {
            throw new NotFoundException(nameof(HelpdeskCategory), categoryId);
        }

        string name = (body.Name ?? string.Empty).Trim();
        if (await dbContext.HelpdeskRequestTypes.AnyAsync(row => row.CategoryId == categoryId && row.Name == name && row.Id != id, cancellationToken))
        {
            throw new DomainRuleException("HELPDESK_REQUEST_TYPE_NAME", $"The desk already has a request type called {name}.");
        }

        await EnsureTeamAsync(body.TeamId, cancellationToken);
        if (id is { } existing)
        {
            HelpdeskRequestType type = await dbContext.HelpdeskRequestTypes.FirstOrDefaultAsync(row => row.Id == existing && row.CategoryId == categoryId, cancellationToken)
                ?? throw new NotFoundException(nameof(HelpdeskRequestType), existing);
            type.Update(name, body.Description, body.TeamId, body.Approval, body.ResponseHours, body.ResolutionHours, body.Fields, body.SortOrder, body.IsActive);
        }
        else
        {
            int order = body.SortOrder > 0 ? body.SortOrder : (await dbContext.HelpdeskRequestTypes.Where(row => row.CategoryId == categoryId).MaxAsync(row => (int?)row.SortOrder, cancellationToken) ?? 0) + 1;
            dbContext.HelpdeskRequestTypes.Add(HelpdeskRequestType.Create(categoryId, name, body.Description, body.TeamId, body.Approval, body.ResponseHours, body.ResolutionHours, body.Fields, order));
        }

        await dbContext.SaveChangesAsync(cancellationToken);
        return await CategoriesAsync(cancellationToken);
    }

    // ----- Teams --------------------------------------------------------------------------------

    public async Task<IReadOnlyList<TeamItem>> TeamsAsync(CancellationToken cancellationToken)
    {
        List<HelpdeskTeam> teams = await dbContext.HelpdeskTeams.AsNoTracking().OrderBy(row => row.Name).ToListAsync(cancellationToken);
        List<HelpdeskCategory> desks = await dbContext.HelpdeskCategories.AsNoTracking().ToListAsync(cancellationToken);
        List<HelpdeskRequestType> types = await dbContext.HelpdeskRequestTypes.AsNoTracking().Where(row => row.TeamId != null).ToListAsync(cancellationToken);
        Dictionary<Guid, int> load = await dbContext.Tickets.AsNoTracking()
            .Where(row => row.AssigneeEmployeeId != null && (row.Status == TicketStatus.Open || row.Status == TicketStatus.InProgress || row.Status == TicketStatus.WaitingOnRequester))
            .GroupBy(row => row.AssigneeEmployeeId!.Value)
            .Select(group => new { group.Key, Count = group.Count() })
            .ToDictionaryAsync(row => row.Key, row => row.Count, cancellationToken);
        Dictionary<Guid, string> names = await NamesAsync(teams.SelectMany(team => team.MemberEmployeeIds.Concat(team.LeadEmployeeId is { } lead ? [lead] : [])), cancellationToken);
        return [.. teams.Select(team => new TeamItem(
            team.Id,
            team.Name,
            team.LeadEmployeeId,
            team.LeadEmployeeId is { } lead ? names.GetValueOrDefault(lead) : null,
            team.Assignment,
            [.. team.MemberEmployeeIds.Select(member => new TeamMemberItem(member, names.GetValueOrDefault(member), load.GetValueOrDefault(member)))],
            [.. desks.Where(desk => desk.DefaultTeamId == team.Id || types.Any(type => type.TeamId == team.Id && type.CategoryId == desk.Id)).Select(desk => desk.Name).Order()],
            team.IsActive))];
    }

    public async Task<IReadOnlyList<TeamItem>> SaveTeamAsync(Guid? id, TeamBody body, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(body);
        string name = (body.Name ?? string.Empty).Trim();
        if (await dbContext.HelpdeskTeams.AnyAsync(row => row.Name == name && row.Id != id, cancellationToken))
        {
            throw new DomainRuleException("HELPDESK_TEAM_NAME", $"A team is already called {name}.");
        }

        foreach (Guid person in (body.MemberEmployeeIds ?? []).Concat(body.LeadEmployeeId is { } lead ? [lead] : []).Distinct())
        {
            if (!await employees.IsActiveAsync(person, cancellationToken))
            {
                throw new DomainRuleException("HELPDESK_TEAM_MEMBER", "Team members and the lead must be active employees.");
            }
        }

        if (id is { } existing)
        {
            HelpdeskTeam team = await dbContext.HelpdeskTeams.FirstOrDefaultAsync(row => row.Id == existing, cancellationToken) ?? throw new NotFoundException(nameof(HelpdeskTeam), existing);
            team.Update(name, body.LeadEmployeeId, body.Assignment, body.MemberEmployeeIds ?? [], body.IsActive);
        }
        else
        {
            dbContext.HelpdeskTeams.Add(HelpdeskTeam.Create(name, body.LeadEmployeeId, body.Assignment, body.MemberEmployeeIds ?? []));
        }

        await dbContext.SaveChangesAsync(cancellationToken);
        return await TeamsAsync(cancellationToken);
    }

    // ----- Internals ----------------------------------------------------------------------------

    private static RequestTypeItem TypeItem(HelpdeskRequestType type, HelpdeskCategory category, Dictionary<Guid, string> teams)
    {
        (int response, int resolution) = type.Targets(category);
        return new RequestTypeItem(
            type.Id, type.CategoryId, type.Name, type.Description, type.TeamId, type.TeamId is { } team ? teams.GetValueOrDefault(team) : null,
            type.Approval, type.ResponseHours, type.ResolutionHours, response, resolution, type.Fields, type.SortOrder, type.IsActive);
    }

    private async Task EnsureTeamAsync(Guid? teamId, CancellationToken cancellationToken)
    {
        if (teamId is { } team && !await dbContext.HelpdeskTeams.AnyAsync(row => row.Id == team, cancellationToken))
        {
            throw new DomainRuleException("HELPDESK_TEAM", "Choose one of the helpdesk teams.");
        }
    }

    private async Task<Dictionary<Guid, string>> NamesAsync(IEnumerable<Guid> ids, CancellationToken cancellationToken)
        => (await employees.GetManyAsync(ids.Distinct(), cancellationToken)).ToDictionary(person => person.Id, person => person.DisplayName);
}
