using Gggs.BuildingBlocks.Domain.Exceptions;
using Gggs.Data;
using Gggs.Modules.Crm.Domain;
using Gggs.Modules.Crm.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace Gggs.Modules.Crm.Application;

/// <summary>Customer tickets with SLA clocks, and the competitor cards reps see on deals.</summary>
internal sealed class SuccessService(AppDbContext dbContext, CrmAccess access, CrmReader reader, CompanyService companies)
{
    // ----- Tickets ------------------------------------------------------------------------------

    public async Task<IReadOnlyList<TicketRow>> TicketsAsync(bool openOnly, Guid? companyId, CancellationToken cancellationToken)
    {
        IQueryable<CrmTicket> rows = dbContext.CrmTickets.AsNoTracking();
        if (openOnly)
        {
            rows = rows.Where(row => row.Status == TicketStatus.New || row.Status == TicketStatus.Open || row.Status == TicketStatus.WaitingOnCustomer);
        }

        if (companyId is { } company)
        {
            rows = rows.Where(row => row.CompanyId == company);
        }

        List<CrmTicket> tickets = await rows.OrderBy(row => row.Status).ThenBy(row => row.ResolveDueAt).Take(500).ToListAsync(cancellationToken);
        return await reader.TicketRowsAsync(tickets, cancellationToken);
    }

    /// <summary>Raises a ticket; its deadlines come from the SLA policy for its priority.</summary>
    public async Task<TicketRow> RaiseAsync(TicketBody body, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(body);
        await access.SettingsAsync(cancellationToken);
        await companies.VisibleAsync(body.CompanyId, tracked: false, cancellationToken);
        await access.RequireEmployeeAsync(body.AssigneeEmployeeId, cancellationToken);
        CrmSlaPolicy policy = await dbContext.CrmSlaPolicies.AsNoTracking().FirstOrDefaultAsync(row => row.Priority == body.Priority, cancellationToken)
            ?? throw new DomainRuleException("CRM_SLA_MISSING", "There is no SLA policy for that priority.");
        DateTime now = access.Now;
        DateTime local = await access.LocalAsync(now, cancellationToken);
        DateTime responseDue = await access.UtcAsync(CrmSlaPolicy.AddWorkingMinutes(local, policy.FirstResponseMinutes, policy.BusinessHoursOnly), cancellationToken);
        DateTime resolveDue = await access.UtcAsync(CrmSlaPolicy.AddWorkingMinutes(local, policy.ResolutionMinutes, policy.BusinessHoursOnly), cancellationToken);
        int number = (await dbContext.CrmTickets.MaxAsync(row => (int?)row.Number, cancellationToken) ?? 1000) + 1;
        CrmTicket ticket = CrmTicket.Raise(number, body.CompanyId, body.Subject, body.Description, body.ContactName, body.Priority, body.AssigneeEmployeeId, now, responseDue, resolveDue);
        dbContext.CrmTickets.Add(ticket);
        dbContext.CrmActivities.Add(CrmActivity.Log(ActivityKind.Update, $"Ticket {CrmReader.TicketCode(number)} raised: {ticket.Subject}", null, null, body.CompanyId, access.Me, now));
        await dbContext.SaveChangesAsync(cancellationToken);
        return (await reader.TicketRowsAsync([ticket], cancellationToken))[0];
    }

    public async Task<TicketRow> UpdateAsync(Guid id, TicketBody body, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(body);
        await access.RequireEmployeeAsync(body.AssigneeEmployeeId, cancellationToken);
        CrmTicket ticket = await dbContext.CrmTickets.FirstOrDefaultAsync(row => row.Id == id, cancellationToken) ?? throw new NotFoundException(nameof(CrmTicket), id);
        ticket.Update(body.Subject, body.Description, body.ContactName, body.Priority, body.AssigneeEmployeeId);
        await dbContext.SaveChangesAsync(cancellationToken);
        return (await reader.TicketRowsAsync([ticket], cancellationToken))[0];
    }

    public async Task<TicketRow> MoveAsync(Guid id, TicketStatus status, CancellationToken cancellationToken)
    {
        CrmTicket ticket = await dbContext.CrmTickets.FirstOrDefaultAsync(row => row.Id == id, cancellationToken) ?? throw new NotFoundException(nameof(CrmTicket), id);
        ticket.Move(status, access.Now);
        await dbContext.SaveChangesAsync(cancellationToken);
        return (await reader.TicketRowsAsync([ticket], cancellationToken))[0];
    }

    // ----- Competitors --------------------------------------------------------------------------

    public async Task<IReadOnlyList<CompetitorItem>> CompetitorsAsync(CancellationToken cancellationToken)
    {
        List<CrmCompetitor> competitors = await dbContext.CrmCompetitors.AsNoTracking().OrderBy(row => row.Name).ToListAsync(cancellationToken);
        Dictionary<Guid, CrmStage> stages = (await access.StagesAsync(cancellationToken)).ToDictionary(row => row.Id);
        List<CrmDeal> deals = await dbContext.CrmDeals.AsNoTracking().Where(row => row.CompetitorIdsJson != "[]").ToListAsync(cancellationToken);
        return
        [
            .. competitors.Select(competitor =>
            {
                List<CrmDeal> against = [.. deals.Where(deal => deal.CompetitorIds.Contains(competitor.Id))];
                return new CompetitorItem(
                    competitor.Id, competitor.Name, competitor.Website, competitor.Strengths, competitor.Weaknesses, competitor.HowToWin,
                    against.Count(deal => stages.GetValueOrDefault(deal.StageId)?.Kind == StageKind.Won),
                    against.Count(deal => stages.GetValueOrDefault(deal.StageId)?.Kind == StageKind.Lost),
                    [.. against.Where(deal => stages.GetValueOrDefault(deal.StageId)?.Kind == StageKind.Open).Select(deal => new NamedItem(deal.Id, deal.Name))]);
            }),
        ];
    }

    public async Task<IReadOnlyList<CompetitorItem>> SaveCompetitorAsync(Guid? id, CompetitorBody body, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(body);
        CrmCompetitor competitor;
        if (id is { } existing)
        {
            competitor = await dbContext.CrmCompetitors.FirstOrDefaultAsync(row => row.Id == existing, cancellationToken) ?? throw new NotFoundException(nameof(CrmCompetitor), existing);
            competitor.Update(body.Name, body.Website, body.Strengths, body.Weaknesses, body.HowToWin);
        }
        else
        {
            competitor = CrmCompetitor.Create(body.Name, body.Website, body.Strengths, body.Weaknesses, body.HowToWin);
            dbContext.CrmCompetitors.Add(competitor);
        }

        if (await dbContext.CrmCompetitors.AnyAsync(row => row.Id != competitor.Id && row.Name == competitor.Name, cancellationToken))
        {
            throw new DomainRuleException("CRM_COMPETITOR_NAME", "Another competitor has that name.");
        }

        await dbContext.SaveChangesAsync(cancellationToken);
        return await CompetitorsAsync(cancellationToken);
    }
}
