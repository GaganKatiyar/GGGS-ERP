using Gggs.BuildingBlocks.Domain.Exceptions;
using Gggs.BuildingBlocks.Security;
using Gggs.Data;
using Gggs.Modules.Crm.Domain;
using Gggs.Modules.Crm.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace Gggs.Modules.Crm.Application;

/// <summary>Leads: the inbound queue, working them, scoring, sequences, and qualifying them into deals.</summary>
internal sealed class LeadService(AppDbContext dbContext, CrmAccess access, CrmReader reader, CompanyService companies, DealService deals, IPermissionProvider permissions)
{
    public async Task<LeadList> ListAsync(LeadQuery query, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        CrmSettings settings = await access.SettingsAsync(cancellationToken);
        IQueryable<CrmLead> rows = await ScopedAsync(cancellationToken);
        List<CountOf<LeadStatus>> counts = [.. (await rows.Where(row => row.OwnerEmployeeId != null).GroupBy(row => row.Status).Select(group => new { group.Key, Count = group.Count() }).ToListAsync(cancellationToken))
            .Select(row => new CountOf<LeadStatus>(row.Key, row.Count)).OrderBy(row => row.Key)];
        int inbound = await rows.CountAsync(row => row.OwnerEmployeeId == null && row.Status == LeadStatus.New, cancellationToken);
        if (query.Inbound == true)
        {
            rows = rows.Where(row => row.OwnerEmployeeId == null && row.Status == LeadStatus.New);
        }
        else
        {
            rows = rows.Where(row => row.OwnerEmployeeId != null);
            if (query.Status is { } status)
            {
                rows = rows.Where(row => row.Status == status);
            }
        }

        if (query.OwnerId is { } owner)
        {
            rows = rows.Where(row => row.OwnerEmployeeId == owner);
        }

        if (!string.IsNullOrWhiteSpace(query.Q))
        {
            string term = query.Q.Trim();
            rows = rows.Where(row => row.Name.Contains(term) || (row.Email != null && row.Email.Contains(term)) || (row.CompanyName != null && row.CompanyName.Contains(term)));
        }

        List<CrmLead> leads = await rows.OrderByDescending(row => row.CreatedDate).Take(500).ToListAsync(cancellationToken);
        return new LeadList(await reader.LeadRowsAsync(leads, cancellationToken), counts, inbound, settings.HotThreshold);
    }

    public async Task<LeadDetail> GetAsync(Guid id, CancellationToken cancellationToken)
    {
        CrmLead lead = await VisibleAsync(id, tracked: false, cancellationToken);
        CrmCompany? company = lead.CompanyId is { } companyId ? await dbContext.CrmCompanies.AsNoTracking().FirstOrDefaultAsync(row => row.Id == companyId, cancellationToken) : null;
        (_, List<ScoreLine> lines) = CrmAccess.Score(lead, company, await reader.RulesAsync(cancellationToken));
        List<CrmActivity> activities = await dbContext.CrmActivities.AsNoTracking().Where(row => row.LeadId == id).OrderByDescending(row => row.At).Take(100).ToListAsync(cancellationToken);
        List<CrmSequenceEnrollment> enrollments = await dbContext.CrmSequenceEnrollments.AsNoTracking().Where(row => row.LeadId == id).OrderByDescending(row => row.StartedOn).ToListAsync(cancellationToken);
        List<Guid> sequenceIds = [.. enrollments.Select(row => row.SequenceId).Distinct()];
        Dictionary<Guid, CrmSequence> sequences = await dbContext.CrmSequences.AsNoTracking().Where(row => sequenceIds.Contains(row.Id)).ToDictionaryAsync(row => row.Id, cancellationToken);
        string? dealName = lead.DealId is { } dealId ? await dbContext.CrmDeals.AsNoTracking().Where(row => row.Id == dealId).Select(row => row.Name).FirstOrDefaultAsync(cancellationToken) : null;
        List<CrmSuppression> suppressions = await dbContext.CrmSuppressions.AsNoTracking().ToListAsync(cancellationToken);
        return new LeadDetail(
            (await reader.LeadRowsAsync([lead], cancellationToken))[0], lead.Phone, lead.Signals, lines, await reader.ActivitiesAsync(activities, cancellationToken),
            [.. enrollments.Select(row => new EnrollmentItem(row.Id, row.SequenceId, sequences.GetValueOrDefault(row.SequenceId)?.Name ?? "Sequence", row.Status, row.NextStep,
                sequences.GetValueOrDefault(row.SequenceId)?.Steps.Count ?? 0, row.StartedOn))],
            lead.DisqualifyReason, dealName, suppressions.Any(row => row.Blocks(lead.Email)));
    }

    /// <summary>A new lead, matched to a company by email domain or name where one exists. Without an owner it waits in the inbound queue.</summary>
    public async Task<LeadDetail> SaveAsync(Guid? id, LeadBody body, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(body);
        await access.SettingsAsync(cancellationToken);
        await access.RequireEmployeeAsync(body.OwnerEmployeeId, cancellationToken);
        if (body.CompanyId is { } companyId)
        {
            await companies.VisibleAsync(companyId, tracked: false, cancellationToken);
        }

        if (body.CampaignId is { } campaignId && !await dbContext.CrmCampaigns.AnyAsync(row => row.Id == campaignId, cancellationToken))
        {
            throw new NotFoundException(nameof(CrmCampaign), campaignId);
        }

        Guid? matched = body.CompanyId ?? await MatchCompanyAsync(body.Email, body.CompanyName, cancellationToken);
        var details = new LeadDetails(body.Name, body.Title, body.Email, body.Phone, matched, body.CompanyName, body.Source, body.CampaignId, body.Message);
        CrmLead lead;
        if (id is { } existing)
        {
            lead = await VisibleAsync(existing, tracked: true, cancellationToken);
            lead.Update(details);
            if (body.OwnerEmployeeId is { } owner && owner != lead.OwnerEmployeeId && !lead.IsClosed)
            {
                lead.Assign(owner);
            }
        }
        else
        {
            lead = CrmLead.Create(details, body.OwnerEmployeeId);
            dbContext.CrmLeads.Add(lead);
        }

        if (lead.CompanyId is { } linked && await dbContext.CrmCompanies.FirstOrDefaultAsync(row => row.Id == linked, cancellationToken) is { } company)
        {
            company.Advance(LifecycleStage.Lead);
        }

        await dbContext.SaveChangesAsync(cancellationToken);
        return await GetAsync(lead.Id, cancellationToken);
    }

    public async Task<LeadDetail> AssignAsync(Guid id, Guid ownerEmployeeId, CancellationToken cancellationToken)
    {
        CrmLead lead = await VisibleAsync(id, tracked: true, cancellationToken);
        bool self = ownerEmployeeId == access.Me;
        bool canAssign = (await permissions.GetCurrentAsync(cancellationToken)).Has(Permissions.Crm.LeadAssign);
        if (!canAssign && !(self && lead.OwnerEmployeeId is null))
        {
            throw new ForbiddenException("CRM_LEAD_ASSIGN", "You can claim an unowned lead for yourself; handing leads to others needs the assign permission.");
        }

        await access.RequireEmployeeAsync(ownerEmployeeId, cancellationToken);
        lead.Assign(ownerEmployeeId);
        string name = (await access.NamesAsync([ownerEmployeeId], cancellationToken)).GetValueOrDefault(ownerEmployeeId) ?? "a colleague";
        dbContext.CrmActivities.Add(CrmActivity.Log(ActivityKind.Update, self ? "Claimed the lead" : $"Assigned to {name}", null, lead.Id, lead.CompanyId, access.Me, access.Now));
        await dbContext.SaveChangesAsync(cancellationToken);
        return await GetAsync(id, cancellationToken);
    }

    public async Task<LeadDetail> StatusAsync(Guid id, LeadStatus status, CancellationToken cancellationToken)
    {
        CrmLead lead = await VisibleAsync(id, tracked: true, cancellationToken);
        if (lead.Status != status)
        {
            lead.SetStatus(status);
            dbContext.CrmActivities.Add(CrmActivity.Log(ActivityKind.Update, $"Status set to {Label(status)}", null, lead.Id, lead.CompanyId, access.Me, access.Now));
            await dbContext.SaveChangesAsync(cancellationToken);
        }

        return await GetAsync(id, cancellationToken);
    }

    public async Task<LeadDetail> SignalsAsync(Guid id, IReadOnlyList<string> signals, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(signals);
        CrmLead lead = await VisibleAsync(id, tracked: true, cancellationToken);
        lead.SetSignals(signals);
        await dbContext.SaveChangesAsync(cancellationToken);
        return await GetAsync(id, cancellationToken);
    }

    public async Task<LeadDetail> DisqualifyAsync(Guid id, string reason, CancellationToken cancellationToken)
    {
        CrmLead lead = await VisibleAsync(id, tracked: true, cancellationToken);
        lead.Disqualify(reason);
        foreach (CrmSequenceEnrollment enrollment in await dbContext.CrmSequenceEnrollments.Where(row => row.LeadId == id && row.Status == EnrollmentStatus.Active).ToListAsync(cancellationToken))
        {
            enrollment.End(EnrollmentStatus.Stopped);
        }

        dbContext.CrmActivities.Add(CrmActivity.Log(ActivityKind.Update, $"Disqualified: {lead.DisqualifyReason}", null, lead.Id, lead.CompanyId, access.Me, access.Now));
        await dbContext.SaveChangesAsync(cancellationToken);
        return await GetAsync(id, cancellationToken);
    }

    /// <summary>
    /// Qualifies the lead into a deal: the lead's company is found or created, the deal opens in the
    /// first stage, the lead's activity follows it, and its sequences stop.
    /// </summary>
    public async Task<DealDetail> QualifyAsync(Guid id, DealBody body, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(body);
        CrmLead lead = await VisibleAsync(id, tracked: true, cancellationToken);
        if (lead.IsClosed)
        {
            throw new DomainRuleException("CRM_LEAD_CLOSED", "This lead is closed.");
        }

        Guid companyId = body.CompanyId != Guid.Empty ? body.CompanyId : lead.CompanyId ?? Guid.Empty;
        if (companyId == Guid.Empty)
        {
            string name = lead.CompanyName ?? throw new DomainRuleException("CRM_LEAD_COMPANY", "Say which company the deal is with.");
            CrmCompany company = CrmCompany.Create(new CompanyDetails(name, lead.Email is { } email && !CrmText.IsFreeMail(email) ? email : null, null, null, null, null, null, null, lead.Source, null, null), LifecycleStage.Opportunity, lead.OwnerEmployeeId);
            dbContext.CrmCompanies.Add(company);
            await dbContext.SaveChangesAsync(cancellationToken);
            companyId = company.Id;
        }

        if (lead.CompanyId is null)
        {
            lead.LinkCompany(companyId);
        }

        if (lead.Email is not null && lead.CompanyId == companyId && !await dbContext.CrmContacts.AnyAsync(row => row.CompanyId == companyId && row.Email == lead.Email, cancellationToken))
        {
            dbContext.CrmContacts.Add(CrmContact.Create(companyId, lead.Name, lead.Title, lead.Email, lead.Phone, null));
        }

        CrmDeal deal = await deals.AddAsync(body with
        {
            CompanyId = companyId,
            OwnerEmployeeId = body.OwnerEmployeeId ?? lead.OwnerEmployeeId,
            Source = body.Source ?? lead.Source,
            CampaignId = body.CampaignId ?? lead.CampaignId,
        }, lead.Id, cancellationToken);
        lead.Convert(deal.Id);
        foreach (CrmActivity activity in await dbContext.CrmActivities.Where(row => row.LeadId == id && row.DealId == null).ToListAsync(cancellationToken))
        {
            activity.MoveTo(deal.Id, null, null);
        }

        foreach (CrmSequenceEnrollment enrollment in await dbContext.CrmSequenceEnrollments.Where(row => row.LeadId == id && row.Status == EnrollmentStatus.Active).ToListAsync(cancellationToken))
        {
            enrollment.End(EnrollmentStatus.Stopped);
        }

        dbContext.CrmActivities.Add(CrmActivity.Log(ActivityKind.Update, $"Qualified into the deal {deal.Name}", null, lead.Id, companyId, access.Me, access.Now));
        await dbContext.SaveChangesAsync(cancellationToken);
        return await deals.GetAsync(deal.Id, cancellationToken);
    }

    public async Task<LeadDetail> EnrollAsync(Guid id, Guid sequenceId, CancellationToken cancellationToken)
    {
        CrmLead lead = await VisibleAsync(id, tracked: false, cancellationToken);
        if (lead.IsClosed || lead.OwnerEmployeeId is null)
        {
            throw new DomainRuleException("CRM_ENROLL", "Only an open lead with an owner can go through a sequence.");
        }

        CrmSequence sequence = await dbContext.CrmSequences.AsNoTracking().FirstOrDefaultAsync(row => row.Id == sequenceId && row.IsActive, cancellationToken) ?? throw new NotFoundException(nameof(CrmSequence), sequenceId);
        if ((await dbContext.CrmSuppressions.AsNoTracking().ToListAsync(cancellationToken)).Any(row => row.Blocks(lead.Email)))
        {
            throw new DomainRuleException("CRM_SUPPRESSED", "This lead is on the suppression list.");
        }

        if (await dbContext.CrmSequenceEnrollments.AnyAsync(row => row.LeadId == id && row.Status == EnrollmentStatus.Active, cancellationToken))
        {
            throw new DomainRuleException("CRM_ENROLLED", "The lead is already in a sequence; stop it first.");
        }

        DateOnly today = await access.TodayAsync(cancellationToken);
        var enrollment = CrmSequenceEnrollment.Start(sequenceId, id, today);
        dbContext.CrmSequenceEnrollments.Add(enrollment);
        MarketingService.CreateDueTasks(dbContext, enrollment, sequence, lead, today, access.Now);
        dbContext.CrmActivities.Add(CrmActivity.Log(ActivityKind.Update, $"Added to the sequence {sequence.Name}", null, id, lead.CompanyId, access.Me, access.Now));
        await dbContext.SaveChangesAsync(cancellationToken);
        return await GetAsync(id, cancellationToken);
    }

    /// <summary>The lead replied, or the rep stopped it: its active sequence ends.</summary>
    public async Task<LeadDetail> EndSequenceAsync(Guid id, bool replied, CancellationToken cancellationToken)
    {
        CrmLead lead = await VisibleAsync(id, tracked: false, cancellationToken);
        foreach (CrmSequenceEnrollment enrollment in await dbContext.CrmSequenceEnrollments.Where(row => row.LeadId == id && row.Status == EnrollmentStatus.Active).ToListAsync(cancellationToken))
        {
            enrollment.End(replied ? EnrollmentStatus.Replied : EnrollmentStatus.Stopped);
        }

        dbContext.CrmActivities.Add(CrmActivity.Log(ActivityKind.Update, replied ? "Replied; the sequence stopped" : "Sequence stopped", null, id, lead.CompanyId, access.Me, access.Now));
        await dbContext.SaveChangesAsync(cancellationToken);
        return await GetAsync(id, cancellationToken);
    }

    // ----- Internals ----------------------------------------------------------------------------

    public static string Label(LeadStatus status) => status switch
    {
        LeadStatus.AttemptedContact => "Attempted contact",
        _ => status.ToString(),
    };

    private async Task<Guid?> MatchCompanyAsync(string? email, string? companyName, CancellationToken cancellationToken)
    {
        if (CrmText.Domain(email) is { } domain && !CrmText.IsFreeMail(email))
        {
            Guid? byDomain = await dbContext.CrmCompanies.AsNoTracking().Where(row => row.Domain == domain).Select(row => (Guid?)row.Id).FirstOrDefaultAsync(cancellationToken);
            if (byDomain is not null)
            {
                return byDomain;
            }
        }

        if (!string.IsNullOrWhiteSpace(companyName))
        {
            string key = CrmText.NameKey(companyName);
            return await dbContext.CrmCompanies.AsNoTracking().Where(row => row.NameKey == key).Select(row => (Guid?)row.Id).FirstOrDefaultAsync(cancellationToken);
        }

        return null;
    }

    private async Task<IQueryable<CrmLead>> ScopedAsync(CancellationToken cancellationToken)
    {
        CrmScope scope = await access.ScopeAsync(Permissions.Crm.LeadView, cancellationToken);
        IQueryable<CrmLead> rows = dbContext.CrmLeads.AsNoTracking();
        return scope.Owners is { } owners ? rows.Where(row => row.OwnerEmployeeId == null || owners.Contains(row.OwnerEmployeeId.Value)) : rows;
    }

    private async Task<CrmLead> VisibleAsync(Guid id, bool tracked, CancellationToken cancellationToken)
    {
        IQueryable<CrmLead> rows = tracked ? dbContext.CrmLeads : dbContext.CrmLeads.AsNoTracking();
        CrmLead lead = await rows.FirstOrDefaultAsync(row => row.Id == id, cancellationToken) ?? throw new NotFoundException(nameof(CrmLead), id);
        CrmScope scope = await access.ScopeAsync(Permissions.Crm.LeadView, cancellationToken);
        return scope.Sees(lead.OwnerEmployeeId) ? lead : throw new NotFoundException(nameof(CrmLead), id);
    }
}
