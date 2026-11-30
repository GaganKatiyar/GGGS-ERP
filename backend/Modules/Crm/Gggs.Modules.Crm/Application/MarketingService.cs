using Gggs.BuildingBlocks.Domain.Exceptions;
using Gggs.Data;
using Gggs.Modules.Crm.Domain;
using Gggs.Modules.Crm.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace Gggs.Modules.Crm.Application;

/// <summary>Campaigns and what they brought in, saved audiences, sequences of touches, and the suppression list.</summary>
internal sealed class MarketingService(AppDbContext dbContext, CrmAccess access, CrmReader reader)
{
    // ----- Campaigns ----------------------------------------------------------------------------

    public async Task<CampaignList> CampaignsAsync(CancellationToken cancellationToken)
    {
        CrmSettings settings = await access.SettingsAsync(cancellationToken);
        List<CrmCampaign> campaigns = await dbContext.CrmCampaigns.AsNoTracking().OrderByDescending(row => row.StartOn ?? DateOnly.MaxValue).ThenBy(row => row.Name).ToListAsync(cancellationToken);
        return new CampaignList(await RowsAsync(campaigns, cancellationToken), settings.Currency);
    }

    public async Task<CampaignDetail> CampaignAsync(Guid id, CancellationToken cancellationToken)
    {
        CrmSettings settings = await access.SettingsAsync(cancellationToken);
        CrmCampaign campaign = await dbContext.CrmCampaigns.AsNoTracking().FirstOrDefaultAsync(row => row.Id == id, cancellationToken) ?? throw new NotFoundException(nameof(CrmCampaign), id);
        List<CrmLead> leads = await dbContext.CrmLeads.AsNoTracking().Where(row => row.CampaignId == id).OrderByDescending(row => row.CreatedDate).Take(200).ToListAsync(cancellationToken);
        List<CrmDeal> deals = await DealsOfAsync([id], cancellationToken);
        return new CampaignDetail((await RowsAsync([campaign], cancellationToken))[0], await reader.LeadRowsAsync(leads, cancellationToken), await reader.DealRowsAsync(deals, cancellationToken), settings.Currency);
    }

    public async Task<CampaignDetail> SaveCampaignAsync(Guid? id, CampaignBody body, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(body);
        await access.RequireEmployeeAsync(body.OwnerEmployeeId, cancellationToken);
        var details = new CampaignDetails(body.Name, body.Type, body.Status, body.OwnerEmployeeId ?? access.Me, body.StartOn, body.EndOn, body.Budget, body.Reached, body.Opened, body.Clicked, body.Description);
        CrmCampaign campaign;
        if (id is { } existing)
        {
            campaign = await dbContext.CrmCampaigns.FirstOrDefaultAsync(row => row.Id == existing, cancellationToken) ?? throw new NotFoundException(nameof(CrmCampaign), existing);
            campaign.Update(details);
        }
        else
        {
            campaign = CrmCampaign.Create(details);
            dbContext.CrmCampaigns.Add(campaign);
        }

        await dbContext.SaveChangesAsync(cancellationToken);
        return await CampaignAsync(campaign.Id, cancellationToken);
    }

    /// <summary>A campaign's deals: those that name it, and those qualified from its leads.</summary>
    private async Task<List<CrmDeal>> DealsOfAsync(List<Guid> campaignIds, CancellationToken cancellationToken)
    {
        List<Guid> fromLeads = await dbContext.CrmLeads.AsNoTracking().Where(row => row.CampaignId != null && campaignIds.Contains(row.CampaignId.Value) && row.DealId != null)
            .Select(row => row.DealId!.Value).ToListAsync(cancellationToken);
        return await dbContext.CrmDeals.AsNoTracking().Where(row => (row.CampaignId != null && campaignIds.Contains(row.CampaignId.Value)) || fromLeads.Contains(row.Id)).ToListAsync(cancellationToken);
    }

    private async Task<List<CampaignRow>> RowsAsync(List<CrmCampaign> campaigns, CancellationToken cancellationToken)
    {
        List<Guid> ids = [.. campaigns.Select(row => row.Id)];
        var leads = await dbContext.CrmLeads.AsNoTracking().Where(row => row.CampaignId != null && ids.Contains(row.CampaignId.Value))
            .Select(row => new { CampaignId = row.CampaignId!.Value, row.DealId }).ToListAsync(cancellationToken);
        List<CrmDeal> deals = await DealsOfAsync(ids, cancellationToken);
        Dictionary<Guid, Guid> dealCampaign = [];
        foreach (var lead in leads.Where(row => row.DealId is not null))
        {
            dealCampaign.TryAdd(lead.DealId!.Value, lead.CampaignId);
        }

        foreach (CrmDeal deal in deals.Where(row => row.CampaignId is not null))
        {
            dealCampaign[deal.Id] = deal.CampaignId!.Value;
        }

        Dictionary<Guid, CrmStage> stages = (await access.StagesAsync(cancellationToken)).ToDictionary(row => row.Id);
        Dictionary<Guid, string> names = await access.NamesAsync(campaigns.Select(row => row.OwnerEmployeeId), cancellationToken);
        List<CampaignRow> rows = [];
        foreach (CrmCampaign campaign in campaigns)
        {
            List<CrmDeal> mine = [.. deals.Where(deal => dealCampaign.GetValueOrDefault(deal.Id) == campaign.Id)];
            List<CrmDeal> won = [.. mine.Where(deal => stages.GetValueOrDefault(deal.StageId)?.Kind == StageKind.Won)];
            decimal pipeline = await access.SumAsync(mine.Where(deal => stages.GetValueOrDefault(deal.StageId)?.Kind != StageKind.Lost), cancellationToken);
            rows.Add(new CampaignRow(
                campaign.Id, campaign.Name, campaign.Type, campaign.Status, campaign.OwnerEmployeeId, campaign.OwnerEmployeeId is { } owner ? names.GetValueOrDefault(owner) : null,
                campaign.StartOn, campaign.EndOn, campaign.Budget, campaign.Reached, campaign.Opened, campaign.Clicked,
                leads.Count(row => row.CampaignId == campaign.Id), mine.Count, won.Count, pipeline, await access.SumAsync(won, cancellationToken), campaign.Description));
        }

        return rows;
    }

    // ----- Audiences ----------------------------------------------------------------------------

    public async Task<IReadOnlyList<AudienceItem>> AudiencesAsync(CancellationToken cancellationToken)
    {
        List<CrmAudience> audiences = await dbContext.CrmAudiences.AsNoTracking().OrderBy(row => row.Name).ToListAsync(cancellationToken);
        List<AudienceItem> items = [];
        foreach (CrmAudience audience in audiences)
        {
            items.Add(new AudienceItem(audience.Id, audience.Name, audience.Description, audience.Filter, (await MembersOfAsync(audience.Filter, int.MaxValue, cancellationToken)).Count));
        }

        return items;
    }

    public async Task<IReadOnlyList<AudienceMember>> MembersAsync(Guid id, CancellationToken cancellationToken)
    {
        CrmAudience audience = await dbContext.CrmAudiences.AsNoTracking().FirstOrDefaultAsync(row => row.Id == id, cancellationToken) ?? throw new NotFoundException(nameof(CrmAudience), id);
        return await MembersOfAsync(audience.Filter, 1000, cancellationToken);
    }

    public async Task<AudienceItem> SaveAudienceAsync(Guid? id, AudienceBody body, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(body);
        CrmAudience audience;
        if (id is { } existing)
        {
            audience = await dbContext.CrmAudiences.FirstOrDefaultAsync(row => row.Id == existing, cancellationToken) ?? throw new NotFoundException(nameof(CrmAudience), existing);
            audience.Update(body.Name, body.Description, body.Filter);
        }
        else
        {
            audience = CrmAudience.Create(body.Name, body.Description, body.Filter);
            dbContext.CrmAudiences.Add(audience);
        }

        await dbContext.SaveChangesAsync(cancellationToken);
        return new AudienceItem(audience.Id, audience.Name, audience.Description, audience.Filter, (await MembersOfAsync(audience.Filter, int.MaxValue, cancellationToken)).Count);
    }

    public async Task DeleteAudienceAsync(Guid id, CancellationToken cancellationToken)
    {
        CrmAudience audience = await dbContext.CrmAudiences.FirstOrDefaultAsync(row => row.Id == id, cancellationToken) ?? throw new NotFoundException(nameof(CrmAudience), id);
        dbContext.CrmAudiences.Remove(audience);
        await dbContext.SaveChangesAsync(cancellationToken);
    }

    /// <summary>Contacts with an email at companies the filter takes in, minus anyone suppressed.</summary>
    private async Task<List<AudienceMember>> MembersOfAsync(AudienceFilter filter, int take, CancellationToken cancellationToken)
    {
        IQueryable<CrmCompany> companies = dbContext.CrmCompanies.AsNoTracking();
        if (filter.Industries.Count > 0)
        {
            List<string> industries = [.. filter.Industries];
            companies = companies.Where(row => row.Industry != null && industries.Contains(row.Industry));
        }

        if (filter.Lifecycles.Count > 0)
        {
            List<LifecycleStage> lifecycles = [.. filter.Lifecycles];
            companies = companies.Where(row => lifecycles.Contains(row.Lifecycle));
        }

        if (filter.TerritoryIds.Count > 0)
        {
            List<Guid> territories = [.. filter.TerritoryIds];
            companies = companies.Where(row => row.TerritoryId != null && territories.Contains(row.TerritoryId.Value));
        }

        if (filter.City is { } city)
        {
            companies = companies.Where(row => row.City == city);
        }

        var rows = await dbContext.CrmContacts.AsNoTracking().Where(row => row.Email != null)
            .Join(companies, contact => contact.CompanyId, company => company.Id, (contact, company) => new { contact, company.Name })
            .OrderBy(row => row.Name).ThenBy(row => row.contact.Name).ToListAsync(cancellationToken);
        List<CrmSuppression> suppressed = await dbContext.CrmSuppressions.AsNoTracking().ToListAsync(cancellationToken);
        string[] words = filter.TitleContains is { } title ? title.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries) : [];
        return
        [
            .. rows.Where(row => words.Length == 0 || (row.contact.Title is { } contactTitle && words.Any(word => contactTitle.Contains(word, StringComparison.OrdinalIgnoreCase))))
                .Where(row => !suppressed.Any(item => item.Blocks(row.contact.Email)))
                .Take(take)
                .Select(row => new AudienceMember(row.contact.Id, row.contact.Name, row.contact.Title, row.contact.Email, row.contact.CompanyId, row.Name)),
        ];
    }

    // ----- Sequences ----------------------------------------------------------------------------

    public async Task<IReadOnlyList<SequenceItem>> SequencesAsync(CancellationToken cancellationToken)
    {
        List<CrmSequence> sequences = await dbContext.CrmSequences.AsNoTracking().OrderBy(row => row.Name).ToListAsync(cancellationToken);
        var counts = await dbContext.CrmSequenceEnrollments.AsNoTracking().GroupBy(row => new { row.SequenceId, row.Status })
            .Select(group => new { group.Key.SequenceId, group.Key.Status, Count = group.Count() }).ToListAsync(cancellationToken);
        return
        [
            .. sequences.Select(sequence =>
            {
                int Count(EnrollmentStatus status) => counts.Where(row => row.SequenceId == sequence.Id && row.Status == status).Sum(row => row.Count);
                int total = counts.Where(row => row.SequenceId == sequence.Id).Sum(row => row.Count);
                return new SequenceItem(sequence.Id, sequence.Name, sequence.Description, sequence.Steps, sequence.IsActive,
                    Count(EnrollmentStatus.Active), Count(EnrollmentStatus.Replied), Count(EnrollmentStatus.Finished),
                    total == 0 ? 0 : (int)Math.Round(100.0 * Count(EnrollmentStatus.Replied) / total));
            }),
        ];
    }

    public async Task<IReadOnlyList<SequenceItem>> SaveSequenceAsync(Guid? id, SequenceBody body, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(body);
        if (id is { } existing)
        {
            CrmSequence sequence = await dbContext.CrmSequences.FirstOrDefaultAsync(row => row.Id == existing, cancellationToken) ?? throw new NotFoundException(nameof(CrmSequence), existing);
            sequence.Update(body.Name, body.Description, body.Steps ?? [], body.Active);
        }
        else
        {
            dbContext.CrmSequences.Add(CrmSequence.Create(body.Name, body.Description, body.Steps ?? [], body.Active));
        }

        await dbContext.SaveChangesAsync(cancellationToken);
        return await SequencesAsync(cancellationToken);
    }

    /// <summary>The daily pass: due steps of every active enrollment become tasks for the lead's owner.</summary>
    public async Task<int> RunSequencesAsync(CancellationToken cancellationToken)
    {
        DateOnly today = await access.TodayAsync(cancellationToken);
        List<CrmSequenceEnrollment> active = await dbContext.CrmSequenceEnrollments.Where(row => row.Status == EnrollmentStatus.Active).ToListAsync(cancellationToken);
        if (active.Count == 0)
        {
            return 0;
        }

        List<Guid> sequenceIds = [.. active.Select(row => row.SequenceId).Distinct()];
        List<Guid> leadIds = [.. active.Select(row => row.LeadId).Distinct()];
        Dictionary<Guid, CrmSequence> sequences = await dbContext.CrmSequences.AsNoTracking().Where(row => sequenceIds.Contains(row.Id)).ToDictionaryAsync(row => row.Id, cancellationToken);
        Dictionary<Guid, CrmLead> leads = await dbContext.CrmLeads.AsNoTracking().Where(row => leadIds.Contains(row.Id)).ToDictionaryAsync(row => row.Id, cancellationToken);
        int created = 0;
        foreach (CrmSequenceEnrollment enrollment in active)
        {
            if (!sequences.TryGetValue(enrollment.SequenceId, out CrmSequence? sequence) || !leads.TryGetValue(enrollment.LeadId, out CrmLead? lead) || lead.IsClosed || lead.OwnerEmployeeId is null)
            {
                enrollment.End(EnrollmentStatus.Stopped);
                continue;
            }

            created += CreateDueTasks(dbContext, enrollment, sequence, lead, today, access.Now);
        }

        await dbContext.SaveChangesAsync(cancellationToken);
        return created;
    }

    /// <summary>Turns the enrollment's due steps into tasks for the lead's owner; saves nothing.</summary>
    public static int CreateDueTasks(AppDbContext dbContext, CrmSequenceEnrollment enrollment, CrmSequence sequence, CrmLead lead, DateOnly today, DateTime now)
    {
        ArgumentNullException.ThrowIfNull(dbContext);
        ArgumentNullException.ThrowIfNull(enrollment);
        ArgumentNullException.ThrowIfNull(sequence);
        ArgumentNullException.ThrowIfNull(lead);
        if (lead.OwnerEmployeeId is not { } owner)
        {
            return 0;
        }

        IReadOnlyList<SequenceStep> due = enrollment.TakeDue(sequence.Steps, today);
        foreach (SequenceStep step in due)
        {
            string what = step.Kind switch
            {
                SequenceStepKind.Email => "Email",
                SequenceStepKind.Call => "Call",
                SequenceStepKind.LinkedIn => "LinkedIn",
                _ => "Task",
            };
            dbContext.CrmActivities.Add(CrmActivity.NewTask($"{sequence.Name} · {what}: {step.Text}", null, lead.Id, lead.CompanyId, owner, today, null, now));
        }

        return due.Count;
    }

    // ----- Suppression --------------------------------------------------------------------------

    public async Task<IReadOnlyList<SuppressionItem>> SuppressionsAsync(CancellationToken cancellationToken)
        => [.. (await dbContext.CrmSuppressions.AsNoTracking().OrderByDescending(row => row.CreatedDate).ToListAsync(cancellationToken))
            .Select(row => new SuppressionItem(row.Id, row.Value, row.Reason, row.CreatedDate))];

    /// <summary>Adds an address or domain and stops the sequences of every lead it blocks.</summary>
    public async Task<IReadOnlyList<SuppressionItem>> SuppressAsync(SuppressionBody body, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(body);
        CrmSuppression suppression = CrmSuppression.Create(body.Value, body.Reason);
        if (await dbContext.CrmSuppressions.AnyAsync(row => row.Value == suppression.Value, cancellationToken))
        {
            throw new DomainRuleException("CRM_SUPPRESSION_EXISTS", $"{suppression.Value} is already on the list.");
        }

        dbContext.CrmSuppressions.Add(suppression);
        List<CrmSequenceEnrollment> active = await dbContext.CrmSequenceEnrollments.Where(row => row.Status == EnrollmentStatus.Active).ToListAsync(cancellationToken);
        List<Guid> leadIds = [.. active.Select(row => row.LeadId)];
        Dictionary<Guid, string?> emails = await dbContext.CrmLeads.AsNoTracking().Where(row => leadIds.Contains(row.Id)).ToDictionaryAsync(row => row.Id, row => row.Email, cancellationToken);
        foreach (CrmSequenceEnrollment enrollment in active.Where(row => suppression.Blocks(emails.GetValueOrDefault(row.LeadId))))
        {
            enrollment.End(EnrollmentStatus.Stopped);
        }

        await dbContext.SaveChangesAsync(cancellationToken);
        return await SuppressionsAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<SuppressionItem>> UnsuppressAsync(Guid id, CancellationToken cancellationToken)
    {
        CrmSuppression suppression = await dbContext.CrmSuppressions.FirstOrDefaultAsync(row => row.Id == id, cancellationToken) ?? throw new NotFoundException(nameof(CrmSuppression), id);
        dbContext.CrmSuppressions.Remove(suppression);
        await dbContext.SaveChangesAsync(cancellationToken);
        return await SuppressionsAsync(cancellationToken);
    }
}
