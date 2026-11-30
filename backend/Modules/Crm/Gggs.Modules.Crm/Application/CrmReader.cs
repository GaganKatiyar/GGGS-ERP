using Gggs.Data;
using Gggs.Modules.Crm.Domain;
using Gggs.Modules.Crm.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace Gggs.Modules.Crm.Application;

/// <summary>Turns CRM rows into what the screens show: names of companies, stages and people resolved in a few queries.</summary>
internal sealed class CrmReader(AppDbContext dbContext, CrmAccess access)
{
    public static ContactItem Contact(CrmContact contact) => new(contact.Id, contact.CompanyId, contact.Name, contact.Title, contact.Email, contact.Phone, contact.LinkedIn);

    public static string TicketCode(int number) => $"T-{number}";

    public async Task<Dictionary<Guid, CrmCompany>> CompaniesAsync(IEnumerable<Guid?> ids, CancellationToken cancellationToken)
    {
        List<Guid> wanted = [.. ids.Where(id => id is not null).Select(id => id!.Value).Distinct()];
        return wanted.Count == 0 ? [] : await dbContext.CrmCompanies.AsNoTracking().Where(row => wanted.Contains(row.Id)).ToDictionaryAsync(row => row.Id, cancellationToken);
    }

    public async Task<Dictionary<Guid, CrmDeal>> DealsAsync(IEnumerable<Guid?> ids, CancellationToken cancellationToken)
    {
        List<Guid> wanted = [.. ids.Where(id => id is not null).Select(id => id!.Value).Distinct()];
        return wanted.Count == 0 ? [] : await dbContext.CrmDeals.AsNoTracking().Where(row => wanted.Contains(row.Id)).ToDictionaryAsync(row => row.Id, cancellationToken);
    }

    public async Task<List<DealRow>> DealRowsAsync(IReadOnlyList<CrmDeal> deals, CancellationToken cancellationToken)
    {
        Dictionary<Guid, CrmCompany> companies = await CompaniesAsync(deals.Select(deal => (Guid?)deal.CompanyId), cancellationToken);
        Dictionary<Guid, CrmStage> stages = (await access.StagesAsync(cancellationToken)).ToDictionary(stage => stage.Id);
        Dictionary<Guid, string> names = await access.NamesAsync(deals.Select(deal => (Guid?)deal.OwnerEmployeeId), cancellationToken);
        DateTime now = access.Now;
        return
        [
            .. deals.Select(deal =>
            {
                CrmStage? stage = stages.GetValueOrDefault(deal.StageId);
                return new DealRow(
                    deal.Id, deal.Name, deal.CompanyId, companies.GetValueOrDefault(deal.CompanyId)?.Name ?? "Unknown company",
                    deal.StageId, stage?.Name ?? "Unknown stage", stage?.Kind ?? StageKind.Open, stage?.Probability ?? 0,
                    deal.Amount, deal.Currency, deal.CloseOn, deal.OwnerEmployeeId, names.GetValueOrDefault(deal.OwnerEmployeeId),
                    Math.Max(0, (int)(now - deal.StageChangedAt).TotalDays), deal.LostReason, deal.BookingId, deal.BookingReference);
            }),
        ];
    }

    public async Task<List<LeadRow>> LeadRowsAsync(IReadOnlyList<CrmLead> leads, CancellationToken cancellationToken)
    {
        Dictionary<Guid, CrmCompany> companies = await CompaniesAsync(leads.Select(lead => lead.CompanyId), cancellationToken);
        List<CrmScoringRule> rules = await RulesAsync(cancellationToken);
        int hot = (await access.SettingsAsync(cancellationToken)).HotThreshold;
        List<Guid> campaignIds = [.. leads.Where(lead => lead.CampaignId is not null).Select(lead => lead.CampaignId!.Value).Distinct()];
        Dictionary<Guid, string> campaigns = campaignIds.Count == 0 ? [] : await dbContext.CrmCampaigns.AsNoTracking().Where(row => campaignIds.Contains(row.Id)).ToDictionaryAsync(row => row.Id, row => row.Name, cancellationToken);
        Dictionary<Guid, string> names = await access.NamesAsync(leads.Select(lead => lead.OwnerEmployeeId), cancellationToken);
        return
        [
            .. leads.Select(lead =>
            {
                CrmCompany? company = lead.CompanyId is { } companyId ? companies.GetValueOrDefault(companyId) : null;
                int score = CrmAccess.Score(lead, company, rules).Score;
                return new LeadRow(
                    lead.Id, lead.Name, lead.Title, lead.Email, lead.CompanyId, company?.Name ?? lead.CompanyName, lead.Status, score, score >= hot,
                    lead.Source, lead.CampaignId, lead.CampaignId is { } campaignId ? campaigns.GetValueOrDefault(campaignId) : null,
                    lead.OwnerEmployeeId, lead.OwnerEmployeeId is { } owner ? names.GetValueOrDefault(owner) : null, lead.CreatedDate, lead.Message, lead.DealId);
            }),
        ];
    }

    public Task<List<CrmScoringRule>> RulesAsync(CancellationToken cancellationToken)
        => dbContext.CrmScoringRules.AsNoTracking().OrderBy(rule => rule.SortOrder).ToListAsync(cancellationToken);

    public async Task<List<ActivityItem>> ActivitiesAsync(IReadOnlyList<CrmActivity> activities, CancellationToken cancellationToken)
    {
        Dictionary<Guid, CrmDeal> deals = await DealsAsync(activities.Select(row => row.DealId), cancellationToken);
        List<Guid> leadIds = [.. activities.Where(row => row.LeadId is not null).Select(row => row.LeadId!.Value).Distinct()];
        Dictionary<Guid, string> leads = leadIds.Count == 0 ? [] : await dbContext.CrmLeads.AsNoTracking().Where(row => leadIds.Contains(row.Id)).ToDictionaryAsync(row => row.Id, row => row.Name, cancellationToken);
        Dictionary<Guid, CrmCompany> companies = await CompaniesAsync(activities.Select(row => row.CompanyId ?? (row.DealId is { } dealId ? deals.GetValueOrDefault(dealId)?.CompanyId : null)), cancellationToken);
        Dictionary<Guid, string> names = await access.NamesAsync(activities.SelectMany(row => new[] { row.ByEmployeeId, row.AssigneeEmployeeId }), cancellationToken);
        return
        [
            .. activities.Select(row =>
            {
                CrmDeal? deal = row.DealId is { } dealId ? deals.GetValueOrDefault(dealId) : null;
                Guid? companyId = row.CompanyId ?? deal?.CompanyId;
                return new ActivityItem(
                    row.Id, row.Kind, row.Text, row.DealId, deal?.Name, row.LeadId, row.LeadId is { } leadId ? leads.GetValueOrDefault(leadId) : null,
                    companyId, companyId is { } id ? companies.GetValueOrDefault(id)?.Name : null,
                    row.ByEmployeeId, row.ByEmployeeId is { } by ? names.GetValueOrDefault(by) : null, row.At,
                    row.AssigneeEmployeeId, row.AssigneeEmployeeId is { } assignee ? names.GetValueOrDefault(assignee) : null, row.DueOn, row.Done);
            }),
        ];
    }

    public async Task<List<PresalesRow>> PresalesRowsAsync(IReadOnlyList<CrmPresalesRequest> requests, CancellationToken cancellationToken)
    {
        Dictionary<Guid, CrmDeal> deals = await DealsAsync(requests.Select(row => (Guid?)row.DealId), cancellationToken);
        Dictionary<Guid, CrmCompany> companies = await CompaniesAsync(deals.Values.Select(deal => (Guid?)deal.CompanyId), cancellationToken);
        Dictionary<Guid, string> names = await access.NamesAsync(requests.Select(row => row.OwnerEmployeeId), cancellationToken);
        List<Guid> dealIds = [.. deals.Keys];
        Dictionary<Guid, Guid> latestEstimate = (await dbContext.CrmEstimates.AsNoTracking().Where(row => dealIds.Contains(row.DealId)).Select(row => new { row.DealId, row.Id, row.Version }).ToListAsync(cancellationToken))
            .GroupBy(row => row.DealId).ToDictionary(group => group.Key, group => group.OrderByDescending(row => row.Version).First().Id);
        return
        [
            .. requests.Select(row =>
            {
                CrmDeal? deal = deals.GetValueOrDefault(row.DealId);
                return new PresalesRow(
                    row.Id, row.DealId, deal?.Name ?? "Deal", deal is null ? string.Empty : companies.GetValueOrDefault(deal.CompanyId)?.Name ?? string.Empty,
                    row.Title, row.Status, row.Priority, row.OwnerEmployeeId, row.OwnerEmployeeId is { } owner ? names.GetValueOrDefault(owner) : null,
                    row.DueOn, latestEstimate.TryGetValue(row.DealId, out Guid estimate) ? estimate : null);
            }),
        ];
    }

    public async Task<List<EstimateRow>> EstimateRowsAsync(IReadOnlyList<CrmEstimate> estimates, CancellationToken cancellationToken)
    {
        Dictionary<Guid, CrmDeal> deals = await DealsAsync(estimates.Select(row => (Guid?)row.DealId), cancellationToken);
        Dictionary<Guid, CrmCompany> companies = await CompaniesAsync(deals.Values.Select(deal => (Guid?)deal.CompanyId), cancellationToken);
        return
        [
            .. estimates.Select(row =>
            {
                CrmDeal? deal = deals.GetValueOrDefault(row.DealId);
                return new EstimateRow(
                    row.Id, row.DealId, deal?.Name ?? "Deal", deal is null ? string.Empty : companies.GetValueOrDefault(deal.CompanyId)?.Name ?? string.Empty,
                    row.Version, row.Status, row.Hours, row.Price, deal?.Currency ?? "INR", row.WorkflowInstanceId, row.ModifiedDate ?? row.CreatedDate);
            }),
        ];
    }

    public async Task<List<ProposalRow>> ProposalRowsAsync(IReadOnlyList<CrmProposal> proposals, CancellationToken cancellationToken)
    {
        Dictionary<Guid, CrmDeal> deals = await DealsAsync(proposals.Select(row => (Guid?)row.DealId), cancellationToken);
        Dictionary<Guid, CrmCompany> companies = await CompaniesAsync(deals.Values.Select(deal => (Guid?)deal.CompanyId), cancellationToken);
        decimal limit = (await access.SettingsAsync(cancellationToken)).DiscountLimitPercent;
        return
        [
            .. proposals.Select(row =>
            {
                CrmDeal? deal = deals.GetValueOrDefault(row.DealId);
                return new ProposalRow(
                    row.Id, row.DealId, deal?.Name ?? "Deal", deal is null ? string.Empty : companies.GetValueOrDefault(deal.CompanyId)?.Name ?? string.Empty,
                    row.Version, row.Title, row.Status, row.GrossAmount, row.DiscountPercent, row.NetAmount, row.Currency, row.ValidUntil, row.WorkflowInstanceId,
                    row.DiscountPercent > limit);
            }),
        ];
    }

    public async Task<List<HandoverRow>> HandoverRowsAsync(IReadOnlyList<CrmHandover> handovers, CancellationToken cancellationToken)
    {
        Dictionary<Guid, CrmDeal> deals = await DealsAsync(handovers.Select(row => (Guid?)row.DealId), cancellationToken);
        Dictionary<Guid, CrmCompany> companies = await CompaniesAsync(deals.Values.Select(deal => (Guid?)deal.CompanyId), cancellationToken);
        return
        [
            .. handovers.Select(row =>
            {
                CrmDeal? deal = deals.GetValueOrDefault(row.DealId);
                IReadOnlyList<HandoverItem> items = row.Items;
                return new HandoverRow(
                    row.Id, row.DealId, deal?.Name ?? "Deal", deal is null ? string.Empty : companies.GetValueOrDefault(deal.CompanyId)?.Name ?? string.Empty,
                    row.Status, items.Count(item => item.Done), items.Count, row.KickoffOn, deal?.BookingId, deal?.BookingReference, deal?.ProjectId,
                    deal?.Amount ?? 0, deal?.Currency ?? "INR");
            }),
        ];
    }

    public async Task<List<TicketRow>> TicketRowsAsync(IReadOnlyList<CrmTicket> tickets, CancellationToken cancellationToken)
    {
        Dictionary<Guid, CrmCompany> companies = await CompaniesAsync(tickets.Select(row => (Guid?)row.CompanyId), cancellationToken);
        Dictionary<Guid, string> names = await access.NamesAsync(tickets.Select(row => row.AssigneeEmployeeId), cancellationToken);
        DateTime now = access.Now;
        return
        [
            .. tickets.Select(row => new TicketRow(
                row.Id, row.Number, TicketCode(row.Number), row.CompanyId, companies.GetValueOrDefault(row.CompanyId)?.Name ?? "Unknown company", row.ContactName,
                row.Subject, row.Description, row.Priority, row.Status, row.AssigneeEmployeeId,
                row.AssigneeEmployeeId is { } assignee ? names.GetValueOrDefault(assignee) : null,
                row.OpenedAt, row.ResponseDueAt, row.ResolveDueAt, row.FirstResponseAt, row.ResolvedAt, row.Breached(now))),
        ];
    }

    public async Task<List<CompanyRow>> CompanyRowsAsync(IReadOnlyList<CrmCompany> companies, CancellationToken cancellationToken)
    {
        List<Guid> ids = [.. companies.Select(company => company.Id)];
        Dictionary<Guid, int> contacts = await dbContext.CrmContacts.AsNoTracking().Where(row => ids.Contains(row.CompanyId))
            .GroupBy(row => row.CompanyId).Select(group => new { group.Key, Count = group.Count() }).ToDictionaryAsync(row => row.Key, row => row.Count, cancellationToken);
        HashSet<Guid> openStages = [.. (await access.StagesAsync(cancellationToken)).Where(stage => stage.Kind == StageKind.Open).Select(stage => stage.Id)];
        List<CrmDeal> open = await dbContext.CrmDeals.AsNoTracking().Where(row => ids.Contains(row.CompanyId) && openStages.Contains(row.StageId)).ToListAsync(cancellationToken);
        Dictionary<Guid, decimal> openAmount = [];
        foreach (CrmDeal deal in open)
        {
            openAmount[deal.CompanyId] = openAmount.GetValueOrDefault(deal.CompanyId) + await access.InHomeCurrencyAsync(deal.Amount, deal.Currency, cancellationToken);
        }

        Dictionary<Guid, string> territories = await dbContext.CrmTerritories.AsNoTracking().ToDictionaryAsync(row => row.Id, row => row.Name, cancellationToken);
        Dictionary<Guid, string> names = await access.NamesAsync(companies.Select(company => company.OwnerEmployeeId), cancellationToken);
        return
        [
            .. companies.Select(company => new CompanyRow(
                company.Id, company.Name, company.Domain, company.Industry, company.City, company.Lifecycle,
                company.OwnerEmployeeId, company.OwnerEmployeeId is { } owner ? names.GetValueOrDefault(owner) : null,
                company.TerritoryId, company.TerritoryId is { } territory ? territories.GetValueOrDefault(territory) : null,
                contacts.GetValueOrDefault(company.Id), open.Count(deal => deal.CompanyId == company.Id), openAmount.GetValueOrDefault(company.Id), company.ClientId)),
        ];
    }
}
