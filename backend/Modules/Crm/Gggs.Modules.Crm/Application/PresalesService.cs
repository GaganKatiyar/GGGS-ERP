using System.Globalization;
using Gggs.BuildingBlocks.Domain.Exceptions;
using Gggs.BuildingBlocks.Security;
using Gggs.Data;
using Gggs.Modules.Crm.Domain;
using Gggs.Modules.Crm.Infrastructure;
using Gggs.Modules.Workflow.Contracts;
using Microsoft.EntityFrameworkCore;

namespace Gggs.Modules.Crm.Application;

/// <summary>
/// Presales requests, estimates, proposals and handovers. Estimate sign-off and discounts above the
/// limit go through Workflow, so they land in the same Approvals inbox as leave and expenses.
/// </summary>
internal sealed class PresalesService(AppDbContext dbContext, CrmAccess access, CrmReader reader, DealService deals, IWorkflowStarter workflow)
{
    public const string EstimateSubjectType = "crm.estimate";
    public const string ProposalSubjectType = "crm.proposal";

    public static WorkflowSubject EstimateSubject { get; } = new(
        EstimateSubjectType,
        "Approve a CRM estimate",
        "crm",
        [
            new WorkflowSubjectField("price", "Price", WorkflowFieldType.Number),
            new WorkflowSubjectField("hours", "Hours", WorkflowFieldType.Number),
            new WorkflowSubjectField("margin", "Margin %", WorkflowFieldType.Number),
        ]);

    public static WorkflowSubject ProposalSubject { get; } = new(
        ProposalSubjectType,
        "Approve a proposal discount",
        "crm",
        [
            new WorkflowSubjectField("discount", "Discount %", WorkflowFieldType.Number),
            new WorkflowSubjectField("net", "Value after discount", WorkflowFieldType.Number),
        ]);

    // ----- Presales requests --------------------------------------------------------------------

    public async Task<IReadOnlyList<PresalesRow>> RequestsAsync(CancellationToken cancellationToken)
    {
        List<Guid> visible = await VisibleDealIdsAsync(cancellationToken);
        Guid? me = access.Me;
        List<CrmPresalesRequest> list = await dbContext.CrmPresalesRequests.AsNoTracking().Where(row => visible.Contains(row.DealId) || row.OwnerEmployeeId == me)
            .OrderBy(row => row.Status == PresalesStatus.Completed || row.Status == PresalesStatus.Cancelled).ThenBy(row => row.DueOn).Take(500).ToListAsync(cancellationToken);
        return await reader.PresalesRowsAsync(list, cancellationToken);
    }

    public async Task<PresalesDetail> RequestAsync(Guid id, CancellationToken cancellationToken)
    {
        CrmPresalesRequest request = await VisibleRequestAsync(id, tracked: false, cancellationToken);
        List<CrmEstimate> estimates = await dbContext.CrmEstimates.AsNoTracking().Where(row => row.DealId == request.DealId).OrderByDescending(row => row.Version).ToListAsync(cancellationToken);
        string? requestedBy = request.RequestedByEmployeeId is { } by ? (await access.NamesAsync([by], cancellationToken)).GetValueOrDefault(by) : null;
        return new PresalesDetail((await reader.PresalesRowsAsync([request], cancellationToken))[0], request.Requirements, request.RequestedByEmployeeId, requestedBy,
            await reader.EstimateRowsAsync(estimates, cancellationToken));
    }

    public async Task<PresalesDetail> SaveRequestAsync(Guid? id, PresalesBody body, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(body);
        await access.RequireEmployeeAsync(body.OwnerEmployeeId, cancellationToken);
        CrmPresalesRequest request;
        if (id is { } existing)
        {
            request = await VisibleRequestAsync(existing, tracked: true, cancellationToken);
            request.Update(body.Title, body.Requirements, body.Priority, body.OwnerEmployeeId, body.DueOn);
        }
        else
        {
            await deals.VisibleAsync(body.DealId, tracked: false, cancellationToken);
            request = CrmPresalesRequest.Create(body.DealId, body.Title, body.Requirements, body.Priority, body.OwnerEmployeeId, body.DueOn, access.Me);
            dbContext.CrmPresalesRequests.Add(request);
            dbContext.CrmActivities.Add(CrmActivity.Log(ActivityKind.Update, $"Asked presales for help: {request.Title}", body.DealId, null, null, access.Me, access.Now));
            if (body.OwnerEmployeeId is { } owner)
            {
                dbContext.CrmActivities.Add(CrmActivity.NewTask($"Presales request: {request.Title}", body.DealId, null, null, owner, body.DueOn ?? await access.TodayAsync(cancellationToken), access.Me, access.Now));
            }
        }

        await dbContext.SaveChangesAsync(cancellationToken);
        return await RequestAsync(request.Id, cancellationToken);
    }

    public async Task<PresalesDetail> RequestStatusAsync(Guid id, PresalesStatus status, CancellationToken cancellationToken)
    {
        CrmPresalesRequest request = await VisibleRequestAsync(id, tracked: true, cancellationToken);
        request.SetStatus(status);
        await dbContext.SaveChangesAsync(cancellationToken);
        return await RequestAsync(id, cancellationToken);
    }

    // ----- Estimates ----------------------------------------------------------------------------

    public async Task<IReadOnlyList<EstimateRow>> EstimatesAsync(CancellationToken cancellationToken)
    {
        List<Guid> visible = await VisibleDealIdsAsync(cancellationToken);
        List<CrmEstimate> rows = await dbContext.CrmEstimates.AsNoTracking().Where(row => visible.Contains(row.DealId) && row.Status != EstimateStatus.Superseded)
            .OrderByDescending(row => row.ModifiedDate ?? row.CreatedDate).Take(500).ToListAsync(cancellationToken);
        return await reader.EstimateRowsAsync(rows, cancellationToken);
    }

    public async Task<EstimateDetail> EstimateAsync(Guid id, CancellationToken cancellationToken)
    {
        CrmEstimate estimate = await VisibleEstimateAsync(id, tracked: false, cancellationToken);
        return new EstimateDetail((await reader.EstimateRowsAsync([estimate], cancellationToken))[0], estimate.Lines, estimate.Cost, estimate.ContingencyPercent, estimate.MarginPercent, estimate.Assumptions);
    }

    public async Task<EstimateDetail> SaveEstimateAsync(Guid? id, EstimateBody body, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(body);
        CrmEstimate estimate;
        if (id is { } existing)
        {
            estimate = await VisibleEstimateAsync(existing, tracked: true, cancellationToken);
            estimate.Update(body.Lines ?? [], body.ContingencyPercent, body.MarginPercent, body.Assumptions);
        }
        else
        {
            await deals.VisibleAsync(body.DealId, tracked: false, cancellationToken);
            int version = (await dbContext.CrmEstimates.Where(row => row.DealId == body.DealId).MaxAsync(row => (int?)row.Version, cancellationToken) ?? 0) + 1;
            foreach (CrmEstimate older in await dbContext.CrmEstimates.Where(row => row.DealId == body.DealId && row.Status != EstimateStatus.Superseded).ToListAsync(cancellationToken))
            {
                older.Supersede();
            }

            estimate = CrmEstimate.Create(body.DealId, version, body.Lines ?? [], body.ContingencyPercent, body.MarginPercent, body.Assumptions);
            dbContext.CrmEstimates.Add(estimate);
        }

        await dbContext.SaveChangesAsync(cancellationToken);
        return await EstimateAsync(estimate.Id, cancellationToken);
    }

    /// <summary>A new draft version from this one, which it supersedes.</summary>
    public async Task<EstimateDetail> ReviseEstimateAsync(Guid id, CancellationToken cancellationToken)
    {
        CrmEstimate current = await VisibleEstimateAsync(id, tracked: false, cancellationToken);
        return await SaveEstimateAsync(null, new EstimateBody(current.DealId, current.Lines, current.ContingencyPercent, current.MarginPercent, current.Assumptions), cancellationToken);
    }

    public async Task<EstimateDetail> SubmitEstimateAsync(Guid id, CancellationToken cancellationToken)
    {
        CrmEstimate estimate = await VisibleEstimateAsync(id, tracked: true, cancellationToken);
        CrmDeal deal = await deals.VisibleAsync(estimate.DealId, tracked: false, cancellationToken);
        string company = await CompanyNameAsync(deal.CompanyId, cancellationToken);
        estimate.Submit();
        await dbContext.SaveChangesAsync(cancellationToken);
        WorkflowStartResult started = await workflow.StartAsync(
            new WorkflowStartRequest
            {
                SubjectType = EstimateSubjectType,
                SubjectId = estimate.Id,
                Title = $"Estimate v{estimate.Version} for {company}: {deal.Name} ({deal.Currency} {estimate.Price:N0})",
                RequesterEmployeeId = access.Me,
                OwnerEmployeeId = deal.OwnerEmployeeId,
                Link = $"/crm/presales/estimates/{estimate.Id}",
                Fields = new Dictionary<string, string>
                {
                    ["price"] = estimate.Price.ToString(CultureInfo.InvariantCulture),
                    ["hours"] = estimate.Hours.ToString(CultureInfo.InvariantCulture),
                    ["margin"] = estimate.MarginPercent.ToString(CultureInfo.InvariantCulture),
                },
            },
            cancellationToken);
        if (started.Outcome == WorkflowStartOutcome.Pending)
        {
            estimate.AwaitApproval(started.InstanceId!.Value);
        }
        else
        {
            estimate.Decide(approved: true);
        }

        dbContext.CrmActivities.Add(CrmActivity.Log(ActivityKind.Update, started.Outcome == WorkflowStartOutcome.Pending ? $"Estimate v{estimate.Version} sent for approval" : $"Estimate v{estimate.Version} approved", deal.Id, null, null, access.Me, access.Now));
        await dbContext.SaveChangesAsync(cancellationToken);
        return await EstimateAsync(id, cancellationToken);
    }

    // ----- Proposals ----------------------------------------------------------------------------

    public async Task<IReadOnlyList<ProposalRow>> ProposalsAsync(CancellationToken cancellationToken)
    {
        List<Guid> visible = await VisibleDealIdsAsync(cancellationToken);
        List<CrmProposal> rows = await dbContext.CrmProposals.AsNoTracking().Where(row => visible.Contains(row.DealId))
            .OrderByDescending(row => row.ModifiedDate ?? row.CreatedDate).Take(500).ToListAsync(cancellationToken);
        return await reader.ProposalRowsAsync(rows, cancellationToken);
    }

    public async Task<ProposalDetail> ProposalAsync(Guid id, CancellationToken cancellationToken)
    {
        CrmProposal proposal = await VisibleProposalAsync(id, tracked: false, cancellationToken);
        CrmDeal deal = await deals.VisibleAsync(proposal.DealId, tracked: false, cancellationToken);
        CrmEstimate? estimate = proposal.EstimateId is { } estimateId ? await dbContext.CrmEstimates.AsNoTracking().FirstOrDefaultAsync(row => row.Id == estimateId, cancellationToken) : null;
        string? city = await dbContext.CrmCompanies.AsNoTracking().Where(row => row.Id == deal.CompanyId).Select(row => row.City).FirstOrDefaultAsync(cancellationToken);
        List<ContactItem> contacts = [.. (await dbContext.CrmContacts.AsNoTracking().Where(row => row.CompanyId == deal.CompanyId).OrderBy(row => row.Name).Take(10).ToListAsync(cancellationToken)).Select(CrmReader.Contact)];
        List<CrmEstimate> estimates = await dbContext.CrmEstimates.AsNoTracking().Where(row => row.DealId == deal.Id && row.Status != EstimateStatus.Superseded).ToListAsync(cancellationToken);
        return new ProposalDetail(
            (await reader.ProposalRowsAsync([proposal], cancellationToken))[0], proposal.EstimateId, proposal.Scope, proposal.Terms, estimate?.Lines ?? [],
            (await access.SettingsAsync(cancellationToken)).DiscountLimitPercent, proposal.SentOn, city, contacts, await reader.EstimateRowsAsync(estimates, cancellationToken));
    }

    public async Task<ProposalDetail> SaveProposalAsync(Guid? id, ProposalBody body, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(body);
        CrmDeal deal = await deals.VisibleAsync(body.DealId, tracked: false, cancellationToken);
        decimal gross = body.GrossAmount;
        if (body.EstimateId is { } estimateId)
        {
            CrmEstimate estimate = await dbContext.CrmEstimates.AsNoTracking().FirstOrDefaultAsync(row => row.Id == estimateId && row.DealId == deal.Id, cancellationToken)
                ?? throw new DomainRuleException("CRM_PROPOSAL_ESTIMATE", "Pick an estimate of this deal.");
            gross = estimate.Price;
        }

        var details = new ProposalDetails(body.Title, body.EstimateId, gross, string.IsNullOrWhiteSpace(body.Currency) ? deal.Currency : body.Currency, body.DiscountPercent, body.ValidUntil, body.Scope, body.Terms);
        CrmProposal proposal;
        if (id is { } existing)
        {
            proposal = await VisibleProposalAsync(existing, tracked: true, cancellationToken);
            proposal.Update(details);
        }
        else
        {
            int version = (await dbContext.CrmProposals.Where(row => row.DealId == deal.Id).MaxAsync(row => (int?)row.Version, cancellationToken) ?? 0) + 1;
            proposal = CrmProposal.Create(deal.Id, version, details);
            dbContext.CrmProposals.Add(proposal);
        }

        await dbContext.SaveChangesAsync(cancellationToken);
        return await ProposalAsync(proposal.Id, cancellationToken);
    }

    /// <summary>A new draft version, copied from this one.</summary>
    public async Task<ProposalDetail> ReviseProposalAsync(Guid id, CancellationToken cancellationToken)
    {
        CrmProposal current = await VisibleProposalAsync(id, tracked: false, cancellationToken);
        DateOnly today = await access.TodayAsync(cancellationToken);
        return await SaveProposalAsync(null, new ProposalBody(current.DealId, current.Title, current.EstimateId, current.GrossAmount, current.Currency, current.DiscountPercent,
            current.ValidUntil < today ? today.AddDays(30) : current.ValidUntil, current.Scope, current.Terms), cancellationToken);
    }

    /// <summary>Within the discount limit it is approved at once; above it, approvers decide in Approvals.</summary>
    public async Task<ProposalDetail> SubmitProposalAsync(Guid id, CancellationToken cancellationToken)
    {
        CrmProposal proposal = await VisibleProposalAsync(id, tracked: true, cancellationToken);
        CrmDeal deal = await deals.VisibleAsync(proposal.DealId, tracked: false, cancellationToken);
        decimal limit = (await access.SettingsAsync(cancellationToken)).DiscountLimitPercent;
        bool needsApproval = proposal.DiscountPercent > limit;
        proposal.Submit(needsApproval);
        await dbContext.SaveChangesAsync(cancellationToken);
        if (needsApproval)
        {
            string company = await CompanyNameAsync(deal.CompanyId, cancellationToken);
            WorkflowStartResult started = await workflow.StartAsync(
                new WorkflowStartRequest
                {
                    SubjectType = ProposalSubjectType,
                    SubjectId = proposal.Id,
                    Title = $"{proposal.DiscountPercent:0.##}% discount for {company}: {deal.Name} ({proposal.Currency} {proposal.NetAmount:N0} after discount)",
                    RequesterEmployeeId = access.Me,
                    OwnerEmployeeId = deal.OwnerEmployeeId,
                    Link = $"/crm/proposals/{proposal.Id}",
                    Fields = new Dictionary<string, string>
                    {
                        ["discount"] = proposal.DiscountPercent.ToString(CultureInfo.InvariantCulture),
                        ["net"] = proposal.NetAmount.ToString(CultureInfo.InvariantCulture),
                    },
                },
                cancellationToken);
            if (started.Outcome == WorkflowStartOutcome.Pending)
            {
                proposal.AwaitApproval(started.InstanceId!.Value);
            }
            else
            {
                proposal.Decide(approved: true);
            }
        }

        dbContext.CrmActivities.Add(CrmActivity.Log(ActivityKind.Update, proposal.Status == ProposalStatus.InReview ? $"Proposal v{proposal.Version} discount sent for approval" : $"Proposal v{proposal.Version} approved", deal.Id, null, null, access.Me, access.Now));
        await dbContext.SaveChangesAsync(cancellationToken);
        return await ProposalAsync(id, cancellationToken);
    }

    public async Task<ProposalDetail> SendProposalAsync(Guid id, CancellationToken cancellationToken)
    {
        CrmProposal proposal = await VisibleProposalAsync(id, tracked: true, cancellationToken);
        proposal.MarkSent(await access.TodayAsync(cancellationToken));
        dbContext.CrmActivities.Add(CrmActivity.Log(ActivityKind.Update, $"Proposal v{proposal.Version} sent to the customer", proposal.DealId, null, null, access.Me, access.Now));
        await dbContext.SaveChangesAsync(cancellationToken);
        return await ProposalAsync(id, cancellationToken);
    }

    public async Task<ProposalDetail> AnswerProposalAsync(Guid id, bool accepted, CancellationToken cancellationToken)
    {
        CrmProposal proposal = await VisibleProposalAsync(id, tracked: true, cancellationToken);
        proposal.Answer(accepted);
        dbContext.CrmActivities.Add(CrmActivity.Log(ActivityKind.Update, accepted ? $"The customer accepted proposal v{proposal.Version}" : $"The customer declined proposal v{proposal.Version}", proposal.DealId, null, null, access.Me, access.Now));
        await dbContext.SaveChangesAsync(cancellationToken);
        return await ProposalAsync(id, cancellationToken);
    }

    /// <summary>Workflow finished: the estimate or discount was approved or rejected.</summary>
    public async Task DecideAsync(string subjectType, Guid subjectId, bool approved, CancellationToken cancellationToken)
    {
        if (subjectType == EstimateSubjectType && await dbContext.CrmEstimates.FirstOrDefaultAsync(row => row.Id == subjectId, cancellationToken) is { } estimate)
        {
            estimate.Decide(approved);
            dbContext.CrmActivities.Add(CrmActivity.Log(ActivityKind.Update, $"Estimate v{estimate.Version} {(approved ? "approved" : "rejected")} in Approvals", estimate.DealId, null, null, null, access.Now));
        }
        else if (subjectType == ProposalSubjectType && await dbContext.CrmProposals.FirstOrDefaultAsync(row => row.Id == subjectId, cancellationToken) is { } proposal)
        {
            proposal.Decide(approved);
            dbContext.CrmActivities.Add(CrmActivity.Log(ActivityKind.Update, $"Proposal v{proposal.Version} discount {(approved ? "approved" : "rejected; back to draft")} in Approvals", proposal.DealId, null, null, null, access.Now));
        }
        else
        {
            return;
        }

        await dbContext.SaveChangesAsync(cancellationToken);
    }

    // ----- Handovers ----------------------------------------------------------------------------

    public async Task<IReadOnlyList<HandoverRow>> HandoversAsync(CancellationToken cancellationToken)
    {
        List<Guid> visible = await VisibleDealIdsAsync(cancellationToken);
        List<CrmHandover> rows = await dbContext.CrmHandovers.AsNoTracking().Where(row => visible.Contains(row.DealId))
            .OrderBy(row => row.Status).ThenByDescending(row => row.CreatedDate).Take(500).ToListAsync(cancellationToken);
        return await reader.HandoverRowsAsync(rows, cancellationToken);
    }

    public async Task<HandoverDetail> HandoverAsync(Guid id, CancellationToken cancellationToken)
    {
        CrmHandover handover = await VisibleHandoverAsync(id, tracked: false, cancellationToken);
        CrmDeal deal = await deals.VisibleAsync(handover.DealId, tracked: false, cancellationToken);
        string? acceptedBy = handover.AcceptedByEmployeeId is { } by ? (await access.NamesAsync([by], cancellationToken)).GetValueOrDefault(by) : null;
        return new HandoverDetail((await reader.HandoverRowsAsync([handover], cancellationToken))[0], handover.Items, handover.NotesToDelivery, acceptedBy, handover.AcceptedAt, deal.OwnerEmployeeId);
    }

    public async Task<HandoverDetail> SaveHandoverAsync(Guid id, HandoverBody body, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(body);
        CrmHandover handover = await VisibleHandoverAsync(id, tracked: true, cancellationToken);
        CrmDeal deal = await deals.VisibleAsync(handover.DealId, tracked: false, cancellationToken);
        List<HandoverItem> items = [.. body.Items ?? []];

        // The booking line is ticked by the booking's approval, not by hand.
        int booking = items.FindIndex(item => item.Text.StartsWith("Booking approved", StringComparison.Ordinal));
        if (booking >= 0)
        {
            items[booking] = items[booking] with { Done = deal.ProjectId is not null };
        }

        handover.Update(items, body.KickoffOn, body.NotesToDelivery);
        await dbContext.SaveChangesAsync(cancellationToken);
        return await HandoverAsync(id, cancellationToken);
    }

    public async Task<HandoverDetail> AcceptHandoverAsync(Guid id, CancellationToken cancellationToken)
    {
        CrmHandover handover = await VisibleHandoverAsync(id, tracked: true, cancellationToken);
        CrmDeal deal = await deals.VisibleAsync(handover.DealId, tracked: false, cancellationToken);
        if (deal.ProjectId is null)
        {
            throw new DomainRuleException("CRM_HANDOVER_BOOKING", "Approve the deal's booking in Sales first; it creates the project delivery takes over.");
        }

        handover.Accept(access.Me, access.Now);
        dbContext.CrmActivities.Add(CrmActivity.Log(ActivityKind.Update, "Delivery accepted the handover", deal.Id, null, null, access.Me, access.Now));
        await dbContext.SaveChangesAsync(cancellationToken);
        return await HandoverAsync(id, cancellationToken);
    }

    // ----- Internals ----------------------------------------------------------------------------

    private async Task<List<Guid>> VisibleDealIdsAsync(CancellationToken cancellationToken)
        => await (await deals.ScopedAsync(cancellationToken)).Select(row => row.Id).ToListAsync(cancellationToken);

    private Task<string> CompanyNameAsync(Guid companyId, CancellationToken cancellationToken)
        => dbContext.CrmCompanies.AsNoTracking().Where(row => row.Id == companyId).Select(row => row.Name).FirstAsync(cancellationToken);

    /// <summary>A presales request is visible on a deal one can see, or when it is assigned to oneself.</summary>
    private async Task<CrmPresalesRequest> VisibleRequestAsync(Guid id, bool tracked, CancellationToken cancellationToken)
    {
        IQueryable<CrmPresalesRequest> rows = tracked ? dbContext.CrmPresalesRequests : dbContext.CrmPresalesRequests.AsNoTracking();
        CrmPresalesRequest request = await rows.FirstOrDefaultAsync(row => row.Id == id, cancellationToken) ?? throw new NotFoundException(nameof(CrmPresalesRequest), id);
        if (request.OwnerEmployeeId != access.Me)
        {
            await deals.VisibleAsync(request.DealId, tracked: false, cancellationToken);
        }

        return request;
    }

    private async Task<CrmEstimate> VisibleEstimateAsync(Guid id, bool tracked, CancellationToken cancellationToken)
    {
        IQueryable<CrmEstimate> rows = tracked ? dbContext.CrmEstimates : dbContext.CrmEstimates.AsNoTracking();
        CrmEstimate estimate = await rows.FirstOrDefaultAsync(row => row.Id == id, cancellationToken) ?? throw new NotFoundException(nameof(CrmEstimate), id);
        await deals.VisibleAsync(estimate.DealId, tracked: false, cancellationToken);
        return estimate;
    }

    private async Task<CrmProposal> VisibleProposalAsync(Guid id, bool tracked, CancellationToken cancellationToken)
    {
        IQueryable<CrmProposal> rows = tracked ? dbContext.CrmProposals : dbContext.CrmProposals.AsNoTracking();
        CrmProposal proposal = await rows.FirstOrDefaultAsync(row => row.Id == id, cancellationToken) ?? throw new NotFoundException(nameof(CrmProposal), id);
        await deals.VisibleAsync(proposal.DealId, tracked: false, cancellationToken);
        return proposal;
    }

    private async Task<CrmHandover> VisibleHandoverAsync(Guid id, bool tracked, CancellationToken cancellationToken)
    {
        IQueryable<CrmHandover> rows = tracked ? dbContext.CrmHandovers : dbContext.CrmHandovers.AsNoTracking();
        CrmHandover handover = await rows.FirstOrDefaultAsync(row => row.Id == id, cancellationToken) ?? throw new NotFoundException(nameof(CrmHandover), id);
        await deals.VisibleAsync(handover.DealId, tracked: false, cancellationToken);
        return handover;
    }
}
