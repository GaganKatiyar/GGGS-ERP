using System.Globalization;
using Gggs.BuildingBlocks.Domain.Exceptions;
using Gggs.BuildingBlocks.Security;
using Gggs.Data;
using Gggs.Modules.Crm.Contracts;
using Gggs.Modules.Crm.Domain;
using Gggs.Modules.Crm.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace Gggs.Modules.Crm.Application;

/// <summary>The pipeline: deals, their activity and tasks, the home page, forecast and scoreboard, and the hand-off to Sales.</summary>
internal sealed class DealService(AppDbContext dbContext, CrmAccess access, CrmReader reader, CompanyService companies) : ICrmDealLinks
{
    // ----- Deals --------------------------------------------------------------------------------

    public async Task<DealList> ListAsync(DealQuery query, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        CrmSettings settings = await access.SettingsAsync(cancellationToken);
        List<CrmStage> stages = await access.StagesAsync(cancellationToken);
        IQueryable<CrmDeal> rows = await ScopedAsync(cancellationToken);
        if (query.OwnerId is { } owner)
        {
            rows = rows.Where(row => row.OwnerEmployeeId == owner);
        }

        if (query.StageId is { } stage)
        {
            rows = rows.Where(row => row.StageId == stage);
        }

        if (query.CompanyId is { } company)
        {
            rows = rows.Where(row => row.CompanyId == company);
        }

        if (query.Open == true)
        {
            List<Guid> open = [.. stages.Where(item => item.Kind == StageKind.Open).Select(item => item.Id)];
            rows = rows.Where(row => open.Contains(row.StageId));
        }

        if (!string.IsNullOrWhiteSpace(query.Q))
        {
            string term = query.Q.Trim();
            List<Guid> matching = await dbContext.CrmCompanies.AsNoTracking().Where(row => row.Name.Contains(term)).Select(row => row.Id).ToListAsync(cancellationToken);
            rows = rows.Where(row => row.Name.Contains(term) || matching.Contains(row.CompanyId));
        }

        // Closed deals only from the last year, so the board's Won and Lost columns stay current.
        DateOnly since = (await access.TodayAsync(cancellationToken)).AddYears(-1);
        List<Guid> closed = [.. stages.Where(item => item.Kind != StageKind.Open).Select(item => item.Id)];
        rows = rows.Where(row => !closed.Contains(row.StageId) || row.ClosedOn == null || row.ClosedOn >= since);
        List<CrmDeal> deals = await rows.OrderBy(row => row.CloseOn).Take(1000).ToListAsync(cancellationToken);
        Dictionary<Guid, int> counts = deals.GroupBy(row => row.StageId).ToDictionary(group => group.Key, group => group.Count());
        return new DealList(
            await reader.DealRowsAsync(deals, cancellationToken),
            [.. stages.Select(item => new StageItem(item.Id, item.Name, item.Probability, item.Colour, item.SortOrder, item.Kind, counts.GetValueOrDefault(item.Id)))],
            settings.Currency);
    }

    public async Task<DealDetail> GetAsync(Guid id, CancellationToken cancellationToken)
    {
        CrmDeal deal = await VisibleAsync(id, tracked: false, cancellationToken);
        CrmCompany company = await dbContext.CrmCompanies.AsNoTracking().FirstAsync(row => row.Id == deal.CompanyId, cancellationToken);
        DealRow row = (await reader.DealRowsAsync([deal], cancellationToken))[0];
        List<Guid> competitorIds = [.. deal.CompetitorIds];
        List<CompetitorCard> competitors = await dbContext.CrmCompetitors.AsNoTracking().Where(item => competitorIds.Contains(item.Id))
            .Select(item => new CompetitorCard(item.Id, item.Name, item.HowToWin)).ToListAsync(cancellationToken);
        string? campaign = deal.CampaignId is { } campaignId ? await dbContext.CrmCampaigns.AsNoTracking().Where(item => item.Id == campaignId).Select(item => item.Name).FirstOrDefaultAsync(cancellationToken) : null;
        string? territory = company.TerritoryId is { } territoryId ? await dbContext.CrmTerritories.AsNoTracking().Where(item => item.Id == territoryId).Select(item => item.Name).FirstOrDefaultAsync(cancellationToken) : null;
        List<ContactItem> contacts = [.. (await dbContext.CrmContacts.AsNoTracking().Where(item => item.CompanyId == deal.CompanyId).OrderBy(item => item.Name).ToListAsync(cancellationToken)).Select(CrmReader.Contact)];
        List<CrmActivity> activities = await dbContext.CrmActivities.AsNoTracking().Where(item => item.DealId == id).OrderByDescending(item => item.At).Take(100).ToListAsync(cancellationToken);
        List<CrmPresalesRequest> presales = await dbContext.CrmPresalesRequests.AsNoTracking().Where(item => item.DealId == id).OrderByDescending(item => item.CreatedDate).ToListAsync(cancellationToken);
        List<CrmEstimate> estimates = await dbContext.CrmEstimates.AsNoTracking().Where(item => item.DealId == id).OrderByDescending(item => item.Version).ToListAsync(cancellationToken);
        List<CrmProposal> proposals = await dbContext.CrmProposals.AsNoTracking().Where(item => item.DealId == id).OrderByDescending(item => item.Version).ToListAsync(cancellationToken);
        CrmHandover? handover = await dbContext.CrmHandovers.AsNoTracking().FirstOrDefaultAsync(item => item.DealId == id, cancellationToken);
        return new DealDetail(
            row, deal.ContactId, deal.NextStep, deal.Source, deal.Description, deal.CampaignId, campaign, deal.LeadId, competitors, deal.LostToCompetitorId,
            deal.ClosedOn, deal.ClientId, deal.ProjectId, company.Lifecycle, territory, contacts, await reader.ActivitiesAsync(activities, cancellationToken),
            await reader.PresalesRowsAsync(presales, cancellationToken), await reader.EstimateRowsAsync(estimates, cancellationToken),
            await reader.ProposalRowsAsync(proposals, cancellationToken), handover is null ? null : (await reader.HandoverRowsAsync([handover], cancellationToken))[0]);
    }

    /// <summary>Creates a deal without saving; the caller saves it with whatever else it changes.</summary>
    public async Task<CrmDeal> AddAsync(DealBody body, Guid? leadId, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(body);
        CrmSettings settings = await access.SettingsAsync(cancellationToken);
        List<CrmStage> stages = await access.StagesAsync(cancellationToken);
        CrmStage stage = body.StageId is { } stageId
            ? stages.FirstOrDefault(item => item.Id == stageId && item.Kind == StageKind.Open) ?? throw new DomainRuleException("CRM_DEAL_STAGE", "New deals start in an open stage.")
            : stages.First(item => item.Kind == StageKind.Open);
        CrmCompany company = await companies.VisibleAsync(body.CompanyId, tracked: true, cancellationToken);
        await access.RequireEmployeeAsync(body.OwnerEmployeeId, cancellationToken);
        Guid owner = body.OwnerEmployeeId ?? access.MeOrThrow();
        CrmDeal deal = CrmDeal.Create(Details(body, settings.Currency), stage.Id, owner, leadId, access.Now);
        dbContext.CrmDeals.Add(deal);
        company.Advance(LifecycleStage.Opportunity);
        company.Assign(company.OwnerEmployeeId ?? owner);
        dbContext.CrmActivities.Add(CrmActivity.Log(ActivityKind.Update, $"Deal created in {stage.Name}", deal.Id, leadId, null, access.Me, access.Now));
        return deal;
    }

    public async Task<DealDetail> SaveAsync(Guid? id, DealBody body, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(body);
        if (id is not { } existing)
        {
            CrmDeal created = await AddAsync(body, null, cancellationToken);
            await dbContext.SaveChangesAsync(cancellationToken);
            return await GetAsync(created.Id, cancellationToken);
        }

        await access.SettingsAsync(cancellationToken);
        CrmDeal deal = await VisibleAsync(existing, tracked: true, cancellationToken);
        await companies.VisibleAsync(body.CompanyId, tracked: false, cancellationToken);
        deal.Update(Details(body, deal.Currency));
        if (body.OwnerEmployeeId is { } owner && owner != deal.OwnerEmployeeId)
        {
            await access.RequireEmployeeAsync(owner, cancellationToken);
            deal.Reassign(owner);
        }

        await dbContext.SaveChangesAsync(cancellationToken);
        return await GetAsync(deal.Id, cancellationToken);
    }

    public async Task<DealDetail> MoveAsync(Guid id, Guid stageId, CancellationToken cancellationToken)
    {
        CrmDeal deal = await VisibleAsync(id, tracked: true, cancellationToken);
        CrmStage stage = (await access.StagesAsync(cancellationToken)).FirstOrDefault(item => item.Id == stageId) ?? throw new NotFoundException(nameof(CrmStage), stageId);
        if (stage.Kind == StageKind.Won)
        {
            return await WinAsync(id, cancellationToken);
        }

        if (deal.StageId != stage.Id)
        {
            deal.MoveTo(stage, access.Now);
            dbContext.CrmActivities.Add(CrmActivity.Log(ActivityKind.Update, $"Moved to {stage.Name}", deal.Id, null, null, access.Me, access.Now));
            await dbContext.SaveChangesAsync(cancellationToken);
        }

        return await GetAsync(id, cancellationToken);
    }

    /// <summary>Won: the company becomes a customer and the handover to delivery starts. The booking comes next, in Sales.</summary>
    public async Task<DealDetail> WinAsync(Guid id, CancellationToken cancellationToken)
    {
        CrmDeal deal = await VisibleAsync(id, tracked: true, cancellationToken);
        CrmStage won = await access.StageOfKindAsync(StageKind.Won, cancellationToken);
        if (deal.StageId != won.Id)
        {
            deal.Win(won, await access.TodayAsync(cancellationToken), access.Now);
            CrmCompany company = await dbContext.CrmCompanies.FirstAsync(row => row.Id == deal.CompanyId, cancellationToken);
            company.SetLifecycle(LifecycleStage.Customer);
            if (!await dbContext.CrmHandovers.AnyAsync(row => row.DealId == id, cancellationToken))
            {
                dbContext.CrmHandovers.Add(CrmHandover.Start(id));
            }

            dbContext.CrmActivities.Add(CrmActivity.Log(ActivityKind.Update, "Marked the deal won", deal.Id, null, null, access.Me, access.Now));
            await dbContext.SaveChangesAsync(cancellationToken);
        }

        return await GetAsync(id, cancellationToken);
    }

    public async Task<DealDetail> LoseAsync(Guid id, LoseBody body, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(body);
        CrmDeal deal = await VisibleAsync(id, tracked: true, cancellationToken);
        CrmStage lost = await access.StageOfKindAsync(StageKind.Lost, cancellationToken);
        if (body.CompetitorId is { } competitor && !await dbContext.CrmCompetitors.AnyAsync(row => row.Id == competitor, cancellationToken))
        {
            throw new NotFoundException(nameof(CrmCompetitor), competitor);
        }

        deal.Lose(lost, body.Reason, body.CompetitorId, await access.TodayAsync(cancellationToken), access.Now);
        dbContext.CrmActivities.Add(CrmActivity.Log(ActivityKind.Update, $"Marked the deal lost: {deal.LostReason}", deal.Id, null, null, access.Me, access.Now));
        await dbContext.SaveChangesAsync(cancellationToken);
        return await GetAsync(id, cancellationToken);
    }

    /// <summary>What Add booking fills in: the customer (an existing ERP customer, or the company's details), contacts, value and the estimate's roles.</summary>
    public async Task<BookingPrefill> BookingPrefillAsync(Guid id, CancellationToken cancellationToken)
    {
        CrmDeal deal = await VisibleAsync(id, tracked: false, cancellationToken);
        CrmCompany company = await dbContext.CrmCompanies.AsNoTracking().FirstAsync(row => row.Id == deal.CompanyId, cancellationToken);
        List<CrmContact> contacts = await dbContext.CrmContacts.AsNoTracking().Where(row => row.CompanyId == company.Id).OrderBy(row => row.Name).Take(5).ToListAsync(cancellationToken);
        if (deal.ContactId is { } primary)
        {
            contacts = [.. contacts.OrderByDescending(row => row.Id == primary)];
        }

        CrmProposal? proposal = await dbContext.CrmProposals.AsNoTracking().Where(row => row.DealId == id && (row.Status == ProposalStatus.Accepted || row.Status == ProposalStatus.Sent || row.Status == ProposalStatus.Approved))
            .OrderByDescending(row => row.Status == ProposalStatus.Accepted).ThenByDescending(row => row.Version).FirstOrDefaultAsync(cancellationToken);
        CrmEstimate? estimate = await dbContext.CrmEstimates.AsNoTracking().Where(row => row.DealId == id && row.Status != EstimateStatus.Superseded)
            .OrderByDescending(row => row.Status == EstimateStatus.Approved).ThenByDescending(row => row.Version).FirstOrDefaultAsync(cancellationToken);
        CrmHandover? handover = await dbContext.CrmHandovers.AsNoTracking().FirstOrDefaultAsync(row => row.DealId == id, cancellationToken);
        return new BookingPrefill(
            deal.Id, deal.Name, company.ClientId, company.Name, company.Domain, company.City, company.Phone,
            [.. contacts.Select(row => new PrefillContact(row.Name, row.Title, row.Email))],
            deal.Name, proposal?.NetAmount ?? deal.Amount, proposal?.Currency ?? deal.Currency, deal.OwnerEmployeeId,
            handover?.NotesToDelivery ?? deal.Description,
            estimate is null ? [] : [.. estimate.Lines.Select(line => new PrefillRate(line.Role, line.Rate, line.Hours))]);
    }

    // ----- ICrmDealLinks (Sales) ----------------------------------------------------------------

    public async Task BookingRecordedAsync(Guid dealId, Guid bookingId, string bookingReference, CancellationToken cancellationToken = default)
    {
        CrmDeal? deal = await dbContext.CrmDeals.FirstOrDefaultAsync(row => row.Id == dealId, cancellationToken);
        if (deal is null)
        {
            return;
        }

        CrmStage won = await access.StageOfKindAsync(StageKind.Won, cancellationToken);
        if (deal.StageId != won.Id)
        {
            deal.Win(won, await access.TodayAsync(cancellationToken), access.Now);
            if (!await dbContext.CrmHandovers.AnyAsync(row => row.DealId == dealId, cancellationToken))
            {
                dbContext.CrmHandovers.Add(CrmHandover.Start(dealId));
            }
        }

        deal.RecordBooking(bookingId, bookingReference);
        dbContext.CrmActivities.Add(CrmActivity.Log(ActivityKind.Update, $"Booking {bookingReference} recorded in Sales", deal.Id, null, null, access.Me, access.Now));
    }

    public async Task BookingApprovedAsync(Guid bookingId, Guid clientId, Guid projectId, CancellationToken cancellationToken = default)
    {
        CrmDeal? deal = await dbContext.CrmDeals.FirstOrDefaultAsync(row => row.BookingId == bookingId, cancellationToken);
        if (deal is null)
        {
            return;
        }

        deal.BookingApproved(clientId, projectId);
        CrmCompany company = await dbContext.CrmCompanies.FirstAsync(row => row.Id == deal.CompanyId, cancellationToken);
        CrmCompany? already = await dbContext.CrmCompanies.FirstOrDefaultAsync(row => row.ClientId == clientId && row.Id != company.Id, cancellationToken);
        if (already is null)
        {
            company.LinkCustomer(clientId);
        }

        if (await dbContext.CrmHandovers.FirstOrDefaultAsync(row => row.DealId == deal.Id, cancellationToken) is { } handover)
        {
            handover.MarkBookingApproved();
        }

        dbContext.CrmActivities.Add(CrmActivity.Log(ActivityKind.Update, $"Booking {deal.BookingReference} approved: customer and project created", deal.Id, null, null, null, access.Now));
    }

    // ----- Activity and tasks -------------------------------------------------------------------

    public async Task<ActivityItem> LogAsync(ActivityBody body, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(body);
        Guid? companyId = body.CompanyId;
        if (body.DealId is { } dealId)
        {
            companyId = (await VisibleAsync(dealId, tracked: false, cancellationToken)).CompanyId;
        }
        else if (body.LeadId is { } leadId)
        {
            CrmLead lead = await dbContext.CrmLeads.AsNoTracking().FirstOrDefaultAsync(row => row.Id == leadId, cancellationToken) ?? throw new NotFoundException(nameof(CrmLead), leadId);
            companyId ??= lead.CompanyId;
        }
        else if (companyId is { } id)
        {
            await companies.VisibleAsync(id, tracked: false, cancellationToken);
        }

        CrmActivity activity;
        if (body.Kind == ActivityKind.Task)
        {
            await access.RequireEmployeeAsync(body.AssigneeEmployeeId, cancellationToken);
            activity = CrmActivity.NewTask(body.Text, body.DealId, body.LeadId, body.DealId is null ? companyId : null, body.AssigneeEmployeeId ?? access.MeOrThrow(),
                body.DueOn ?? await access.TodayAsync(cancellationToken), access.Me, access.Now);
        }
        else
        {
            activity = CrmActivity.Log(body.Kind, body.Text, body.DealId, body.LeadId, body.DealId is null ? companyId : null, access.Me, access.Now);
        }

        dbContext.CrmActivities.Add(activity);
        await dbContext.SaveChangesAsync(cancellationToken);
        return (await reader.ActivitiesAsync([activity], cancellationToken))[0];
    }

    public async Task<ActivityItem> CompleteAsync(Guid id, bool done, CancellationToken cancellationToken)
    {
        CrmActivity activity = await dbContext.CrmActivities.FirstOrDefaultAsync(row => row.Id == id, cancellationToken) ?? throw new NotFoundException(nameof(CrmActivity), id);
        if (activity.AssigneeEmployeeId != access.Me && activity.ByEmployeeId != access.Me)
        {
            CrmScope scope = await access.ScopeAsync(Permissions.Crm.DealView, cancellationToken);
            if (!scope.Sees(activity.AssigneeEmployeeId))
            {
                throw new NotFoundException(nameof(CrmActivity), id);
            }
        }

        activity.Complete(done, access.Now);
        await dbContext.SaveChangesAsync(cancellationToken);
        return (await reader.ActivitiesAsync([activity], cancellationToken))[0];
    }

    /// <summary>My open tasks, and the ones I finished today.</summary>
    public async Task<IReadOnlyList<ActivityItem>> MyTasksAsync(CancellationToken cancellationToken)
    {
        Guid? me = access.Me;
        if (me is null)
        {
            return [];
        }

        DateTime startOfDay = access.Now.Date;
        List<CrmActivity> tasks = await dbContext.CrmActivities.AsNoTracking()
            .Where(row => row.Kind == ActivityKind.Task && row.AssigneeEmployeeId == me && (!row.Done || row.DoneAt >= startOfDay))
            .OrderBy(row => row.Done).ThenBy(row => row.DueOn).Take(100).ToListAsync(cancellationToken);
        return await reader.ActivitiesAsync(tasks, cancellationToken);
    }

    /// <summary>Everything that happened to the deals I can see, newest first.</summary>
    public async Task<IReadOnlyList<ActivityItem>> FeedAsync(CancellationToken cancellationToken)
    {
        List<Guid> visible = await (await ScopedAsync(cancellationToken)).Select(row => row.Id).ToListAsync(cancellationToken);
        List<CrmActivity> rows = await dbContext.CrmActivities.AsNoTracking().Where(row => row.DealId != null && visible.Contains(row.DealId.Value) && row.Kind != ActivityKind.Task)
            .OrderByDescending(row => row.At).Take(150).ToListAsync(cancellationToken);
        return await reader.ActivitiesAsync(rows, cancellationToken);
    }

    // ----- Home, forecast and scoreboard --------------------------------------------------------

    public async Task<CrmHome> HomeAsync(CancellationToken cancellationToken)
    {
        CrmSettings settings = await access.SettingsAsync(cancellationToken);
        List<CrmStage> stages = await access.StagesAsync(cancellationToken);
        DateOnly today = await access.TodayAsync(cancellationToken);
        (int year, int quarter) = settings.QuarterOf(today);
        (DateOnly first, DateOnly last) = settings.QuarterRange(year, quarter);
        List<CrmDeal> deals = await (await ScopedAsync(cancellationToken)).ToListAsync(cancellationToken);
        Dictionary<Guid, CrmStage> byId = stages.ToDictionary(stage => stage.Id);
        List<CrmDeal> open = [.. deals.Where(deal => byId.GetValueOrDefault(deal.StageId)?.Kind == StageKind.Open)];
        List<CrmDeal> won = [.. deals.Where(deal => byId.GetValueOrDefault(deal.StageId)?.Kind == StageKind.Won)];
        List<CrmDeal> lost = [.. deals.Where(deal => byId.GetValueOrDefault(deal.StageId)?.Kind == StageKind.Lost)];
        List<CrmDeal> wonQuarter = [.. won.Where(deal => deal.ClosedOn >= first && deal.ClosedOn <= last)];
        DateOnly yearAgo = today.AddYears(-1);
        int wonYear = won.Count(deal => deal.ClosedOn >= yearAgo), lostYear = lost.Count(deal => deal.ClosedOn >= yearAgo);
        decimal weighted = 0;
        foreach (CrmDeal deal in open)
        {
            weighted += await access.InHomeCurrencyAsync(deal.Amount, deal.Currency, cancellationToken) * byId[deal.StageId].Probability / 100m;
        }

        List<StageTotal> totals = [];
        foreach (CrmStage stage in stages.Where(stage => stage.Kind == StageKind.Open))
        {
            List<CrmDeal> here = [.. open.Where(deal => deal.StageId == stage.Id)];
            totals.Add(new StageTotal(stage.Id, stage.Name, stage.Colour, stage.Probability, here.Count, await access.SumAsync(here, cancellationToken)));
        }

        CrmScope leadScope = await access.ScopeAsync(Permissions.Crm.LeadView, cancellationToken);
        IQueryable<CrmLead> leads = dbContext.CrmLeads.AsNoTracking();
        if (leadScope.Owners is { } owners)
        {
            leads = leads.Where(row => row.OwnerEmployeeId == null || owners.Contains(row.OwnerEmployeeId.Value));
        }

        int inbound = await leads.CountAsync(row => row.OwnerEmployeeId == null && row.Status == LeadStatus.New, cancellationToken);
        int toWork = await leads.CountAsync(row => row.OwnerEmployeeId == access.Me && (row.Status == LeadStatus.New || row.Status == LeadStatus.AttemptedContact), cancellationToken);
        List<CrmDeal> closing = [.. open.Where(deal => deal.CloseOn <= today.AddDays(30)).OrderBy(deal => deal.CloseOn).Take(10)];
        List<Guid> ids = [.. deals.Select(deal => deal.Id)];
        List<CrmActivity> recent = await dbContext.CrmActivities.AsNoTracking().Where(row => row.DealId != null && ids.Contains(row.DealId.Value) && row.Kind != ActivityKind.Task)
            .OrderByDescending(row => row.At).Take(8).ToListAsync(cancellationToken);
        return new CrmHome(
            settings.Currency, QuarterLabel(settings, year, quarter), await access.SumAsync(open, cancellationToken), open.Count, decimal.Round(weighted, 0),
            await access.SumAsync(wonQuarter, cancellationToken), wonQuarter.Count, wonYear + lostYear == 0 ? 0 : (int)Math.Round(100.0 * wonYear / (wonYear + lostYear)),
            toWork, inbound, totals, await MyTasksAsync(cancellationToken), await reader.DealRowsAsync(closing, cancellationToken), await reader.ActivitiesAsync(recent, cancellationToken));
    }

    /// <summary>
    /// The quarter's forecast by owner: won so far; commit (open deals at 70% or more closing in the
    /// quarter); best case (50% or more); and the whole open pipeline closing in it.
    /// </summary>
    public async Task<ForecastView> ForecastAsync(int? year, int? quarter, CancellationToken cancellationToken)
    {
        CrmSettings settings = await access.SettingsAsync(cancellationToken);
        (int thisYear, int thisQuarter) = settings.QuarterOf(await access.TodayAsync(cancellationToken));
        int y = year ?? thisYear, q = quarter is >= 1 and <= 4 ? quarter.Value : thisQuarter;
        (DateOnly first, DateOnly last) = settings.QuarterRange(y, q);
        Dictionary<Guid, CrmStage> stages = (await access.StagesAsync(cancellationToken)).ToDictionary(stage => stage.Id);
        List<CrmDeal> deals = await (await ScopedAsync(cancellationToken)).ToListAsync(cancellationToken);
        CrmScope scope = await access.ScopeAsync(Permissions.Crm.DealView, cancellationToken);
        List<CrmTarget> targets = await dbContext.CrmTargets.AsNoTracking().Where(row => row.Year == y && row.Quarter == q).ToListAsync(cancellationToken);
        targets = [.. targets.Where(row => scope.Sees(row.OwnerEmployeeId))];
        List<Guid> owners = [.. deals.Select(deal => deal.OwnerEmployeeId).Concat(targets.Select(row => row.OwnerEmployeeId)).Distinct()];
        Dictionary<Guid, string> names = await access.NamesAsync(owners.Select(id => (Guid?)id), cancellationToken);
        List<ForecastRow> rows = [];
        foreach (Guid owner in owners)
        {
            List<CrmDeal> mine = [.. deals.Where(deal => deal.OwnerEmployeeId == owner)];
            List<CrmDeal> openInQuarter = [.. mine.Where(deal => stages.GetValueOrDefault(deal.StageId)?.Kind == StageKind.Open && deal.CloseOn >= first && deal.CloseOn <= last)];
            decimal won = await access.SumAsync(mine.Where(deal => stages.GetValueOrDefault(deal.StageId)?.Kind == StageKind.Won && deal.ClosedOn >= first && deal.ClosedOn <= last), cancellationToken);
            decimal commit = await access.SumAsync(openInQuarter.Where(deal => stages[deal.StageId].Probability >= 70), cancellationToken);
            decimal best = await access.SumAsync(openInQuarter.Where(deal => stages[deal.StageId].Probability >= 50), cancellationToken);
            decimal pipeline = await access.SumAsync(openInQuarter, cancellationToken);
            decimal target = targets.Where(row => row.OwnerEmployeeId == owner).Sum(row => row.Amount);
            if (target + won + pipeline > 0)
            {
                rows.Add(new ForecastRow(owner, names.GetValueOrDefault(owner) ?? "Former employee", target, won, commit, best, pipeline));
            }
        }

        return new ForecastView(y, q, QuarterLabel(settings, y, q), first, last, settings.Currency, [.. rows.OrderByDescending(row => row.Won + row.Commit)]);
    }

    /// <summary>Who has won what this financial year.</summary>
    public async Task<Scoreboard> ScoreboardAsync(CancellationToken cancellationToken)
    {
        CrmSettings settings = await access.SettingsAsync(cancellationToken);
        DateOnly today = await access.TodayAsync(cancellationToken);
        (int year, _) = settings.QuarterOf(today);
        DateOnly first = settings.QuarterRange(year, 1).First;
        Dictionary<Guid, CrmStage> stages = (await access.StagesAsync(cancellationToken)).ToDictionary(stage => stage.Id);
        List<CrmDeal> deals = await (await ScopedAsync(cancellationToken)).ToListAsync(cancellationToken);
        List<Guid> owners = [.. deals.Select(deal => deal.OwnerEmployeeId).Distinct()];
        DateTime since = access.Now.AddDays(-30);
        Dictionary<Guid, int> activity = await dbContext.CrmActivities.AsNoTracking()
            .Where(row => row.At >= since && row.Kind != ActivityKind.Update && row.ByEmployeeId != null && owners.Contains(row.ByEmployeeId.Value))
            .GroupBy(row => row.ByEmployeeId!.Value).Select(group => new { group.Key, Count = group.Count() }).ToDictionaryAsync(row => row.Key, row => row.Count, cancellationToken);
        Dictionary<Guid, string> names = await access.NamesAsync(owners.Select(id => (Guid?)id), cancellationToken);
        List<ScoreboardRow> rows = [];
        foreach (Guid owner in owners)
        {
            List<CrmDeal> mine = [.. deals.Where(deal => deal.OwnerEmployeeId == owner)];
            List<CrmDeal> won = [.. mine.Where(deal => stages.GetValueOrDefault(deal.StageId)?.Kind == StageKind.Won && deal.ClosedOn >= first)];
            int lost = mine.Count(deal => stages.GetValueOrDefault(deal.StageId)?.Kind == StageKind.Lost && deal.ClosedOn >= first);
            rows.Add(new ScoreboardRow(
                owner, names.GetValueOrDefault(owner) ?? "Former employee", won.Count, await access.SumAsync(won, cancellationToken), lost,
                won.Count + lost == 0 ? 0 : (int)Math.Round(100.0 * won.Count / (won.Count + lost)),
                await access.SumAsync(mine.Where(deal => stages.GetValueOrDefault(deal.StageId)?.Kind == StageKind.Open), cancellationToken), activity.GetValueOrDefault(owner)));
        }

        return new Scoreboard($"FY {year}-{(year + 1) % 100:00}", settings.Currency, [.. rows.OrderByDescending(row => row.WonAmount).ThenByDescending(row => row.OpenAmount)]);
    }

    // ----- Internals ----------------------------------------------------------------------------

    public async Task<IQueryable<CrmDeal>> ScopedAsync(CancellationToken cancellationToken)
    {
        CrmScope scope = await access.ScopeAsync(Permissions.Crm.DealView, cancellationToken);
        IQueryable<CrmDeal> rows = dbContext.CrmDeals.AsNoTracking();
        return scope.Owners is { } owners ? rows.Where(row => owners.Contains(row.OwnerEmployeeId)) : rows;
    }

    public async Task<CrmDeal> VisibleAsync(Guid id, bool tracked, CancellationToken cancellationToken)
    {
        IQueryable<CrmDeal> rows = tracked ? dbContext.CrmDeals : dbContext.CrmDeals.AsNoTracking();
        CrmDeal deal = await rows.FirstOrDefaultAsync(row => row.Id == id, cancellationToken) ?? throw new NotFoundException(nameof(CrmDeal), id);
        CrmScope scope = await access.ScopeAsync(Permissions.Crm.DealView, cancellationToken);
        return scope.Sees(deal.OwnerEmployeeId) ? deal : throw new NotFoundException(nameof(CrmDeal), id);
    }

    private static DealDetails Details(DealBody body, string currency)
        => new(body.Name, body.CompanyId, body.ContactId, body.Amount, string.IsNullOrWhiteSpace(body.Currency) ? currency : body.Currency, body.CloseOn,
            body.NextStep, body.Source, body.Description, body.CampaignId, body.CompetitorIds);

    private static string QuarterLabel(CrmSettings settings, int year, int quarter)
    {
        (DateOnly first, DateOnly last) = settings.QuarterRange(year, quarter);
        string span = $"{first.ToString("MMM", CultureInfo.InvariantCulture)}–{last.ToString("MMM yyyy", CultureInfo.InvariantCulture)}";
        return settings.FiscalYearStartMonth == 1 ? $"Q{quarter} {year} ({span})" : $"Q{quarter} FY {year}-{(year + 1) % 100:00} ({span})";
    }
}
