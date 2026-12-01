using Gggs.BuildingBlocks.Domain.Exceptions;
using Gggs.Data;
using Gggs.Modules.Crm.Domain;
using Gggs.Modules.Crm.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace Gggs.Modules.Crm.Application;

/// <summary>CRM settings: pipeline stages, lead scoring, targets, and the options forms pick from.</summary>
internal sealed class SetupService(AppDbContext dbContext, CrmAccess access, CrmReader reader)
{
    public async Task<CrmOptions> OptionsAsync(CancellationToken cancellationToken)
    {
        CrmSettings settings = await access.SettingsAsync(cancellationToken);
        List<NamedItem> campaigns = await dbContext.CrmCampaigns.AsNoTracking().OrderByDescending(row => row.StartOn).Select(row => new NamedItem(row.Id, row.Name)).ToListAsync(cancellationToken);
        List<NamedItem> sequences = await dbContext.CrmSequences.AsNoTracking().Where(row => row.IsActive).OrderBy(row => row.Name).Select(row => new NamedItem(row.Id, row.Name)).ToListAsync(cancellationToken);
        List<SignalOption> signals = await dbContext.CrmScoringRules.AsNoTracking().Where(row => row.Kind == ScoringRuleKind.Signal && row.Enabled).OrderBy(row => row.SortOrder)
            .Select(row => new SignalOption(row.Value, row.Label)).ToListAsync(cancellationToken);
        List<string> industries = await dbContext.CrmCompanies.AsNoTracking().Where(row => row.Industry != null).Select(row => row.Industry!).Distinct().OrderBy(row => row).Take(200).ToListAsync(cancellationToken);
        return new CrmOptions(
            View(settings), await StagesAsync(cancellationToken), campaigns, sequences, signals,
            industries, CrmDefaults.Sources, CrmDefaults.LostReasons);
    }

    // ----- Settings -----------------------------------------------------------------------------

    public static CrmSettingsView View(CrmSettings settings) => new(settings.HotThreshold, settings.DiscountLimitPercent, settings.Currency, settings.FiscalYearStartMonth);

    public async Task<CrmSettingsView> SaveSettingsAsync(CrmSettingsView body, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(body);
        await access.SettingsAsync(cancellationToken);
        CrmSettings settings = await dbContext.CrmSettings.FirstAsync(cancellationToken);
        settings.Update(body.HotThreshold, body.DiscountLimitPercent, body.Currency, body.FiscalYearStartMonth);
        await dbContext.SaveChangesAsync(cancellationToken);
        return View(settings);
    }

    // ----- Stages -------------------------------------------------------------------------------

    public async Task<IReadOnlyList<StageItem>> StagesAsync(CancellationToken cancellationToken)
    {
        List<CrmStage> stages = await access.StagesAsync(cancellationToken);
        Dictionary<Guid, int> counts = await dbContext.CrmDeals.AsNoTracking().GroupBy(row => row.StageId).Select(group => new { group.Key, Count = group.Count() })
            .ToDictionaryAsync(row => row.Key, row => row.Count, cancellationToken);
        return [.. stages.Select(stage => new StageItem(stage.Id, stage.Name, stage.Probability, stage.Colour, stage.SortOrder, stage.Kind, counts.GetValueOrDefault(stage.Id)))];
    }

    /// <summary>
    /// The whole pipeline at once, in order: open stages may be renamed, reordered, added and removed
    /// (if no deal sits in them); Won and Lost stay, though they may be renamed and recoloured.
    /// </summary>
    public async Task<IReadOnlyList<StageItem>> SaveStagesAsync(IReadOnlyList<StageBody> body, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(body);
        await access.SettingsAsync(cancellationToken);
        List<CrmStage> existing = await dbContext.CrmStages.ToListAsync(cancellationToken);
        List<StageBody> open = [.. body.Where(row => row.Kind == StageKind.Open)];
        if (open.Count is 0 or > 15)
        {
            throw new DomainRuleException("CRM_STAGES", "Keep 1 to 15 open stages.");
        }

        if (open.Select(row => row.Name.Trim().ToLowerInvariant()).Distinct().Count() != open.Count)
        {
            throw new DomainRuleException("CRM_STAGES", "Two stages have the same name.");
        }

        HashSet<Guid> kept = [];
        int order = 1;
        foreach (StageBody row in open)
        {
            CrmStage? stage = row.Id is { } id ? existing.FirstOrDefault(item => item.Id == id && item.Kind == StageKind.Open) : null;
            if (stage is null)
            {
                stage = CrmStage.Create(row.Name, row.Probability, row.Colour, order, StageKind.Open);
                dbContext.CrmStages.Add(stage);
            }
            else
            {
                stage.Update(row.Name, row.Probability, row.Colour);
                stage.Reorder(order);
            }

            kept.Add(stage.Id);
            order++;
        }

        foreach (StageKind closed in new[] { StageKind.Won, StageKind.Lost })
        {
            CrmStage stage = existing.First(item => item.Kind == closed);
            if (body.FirstOrDefault(row => row.Kind == closed) is { } row)
            {
                stage.Update(row.Name, stage.Probability, row.Colour);
            }
        }

        List<CrmStage> removed = [.. existing.Where(stage => stage.Kind == StageKind.Open && !kept.Contains(stage.Id))];
        if (removed.Count > 0)
        {
            List<Guid> removedIds = [.. removed.Select(stage => stage.Id)];
            if (await dbContext.CrmDeals.AnyAsync(row => removedIds.Contains(row.StageId), cancellationToken))
            {
                throw new DomainRuleException("CRM_STAGE_IN_USE", "Move the deals out of a stage before removing it.");
            }

            dbContext.CrmStages.RemoveRange(removed);
        }

        await dbContext.SaveChangesAsync(cancellationToken);
        access.ForgetStages();
        return await StagesAsync(cancellationToken);
    }

    // ----- Lead scoring -------------------------------------------------------------------------

    public async Task<ScoringView> ScoringAsync(CancellationToken cancellationToken)
    {
        CrmSettings settings = await access.SettingsAsync(cancellationToken);
        List<CrmScoringRule> rules = await reader.RulesAsync(cancellationToken);
        return new ScoringView(settings.HotThreshold, [.. rules.Select(rule => new ScoringRuleItem(rule.Id, rule.Kind, rule.Label, rule.Value, rule.Points, rule.Enabled))]);
    }

    public async Task<ScoringView> SaveScoringAsync(ScoringView body, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(body);
        await access.SettingsAsync(cancellationToken);
        if (body.Rules.Count > 40)
        {
            throw new DomainRuleException("CRM_SCORING", "Keep it to 40 rules.");
        }

        CrmSettings settings = await dbContext.CrmSettings.FirstAsync(cancellationToken);
        settings.Update(body.HotThreshold, settings.DiscountLimitPercent, settings.Currency, settings.FiscalYearStartMonth);
        List<CrmScoringRule> existing = await dbContext.CrmScoringRules.ToListAsync(cancellationToken);
        HashSet<Guid> kept = [];
        int order = 1;
        foreach (ScoringRuleItem row in body.Rules)
        {
            CrmScoringRule? rule = row.Id is { } id ? existing.FirstOrDefault(item => item.Id == id) : null;
            if (rule is null)
            {
                rule = CrmScoringRule.Create(row.Kind, row.Label, row.Value, row.Points, row.Enabled, order);
                dbContext.CrmScoringRules.Add(rule);
            }
            else
            {
                rule.Update(row.Kind, row.Label, row.Value, row.Points, row.Enabled);
                rule.Reorder(order);
            }

            kept.Add(rule.Id);
            order++;
        }

        dbContext.CrmScoringRules.RemoveRange(existing.Where(rule => !kept.Contains(rule.Id)));
        await dbContext.SaveChangesAsync(cancellationToken);
        return await ScoringAsync(cancellationToken);
    }

    // ----- Targets ------------------------------------------------------------------------------

    public async Task SaveTargetAsync(TargetBody body, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(body);
        await access.RequireEmployeeAsync(body.OwnerEmployeeId, cancellationToken);
        CrmTarget? target = await dbContext.CrmTargets.FirstOrDefaultAsync(row => row.OwnerEmployeeId == body.OwnerEmployeeId && row.Year == body.Year && row.Quarter == body.Quarter, cancellationToken);
        if (target is null)
        {
            dbContext.CrmTargets.Add(CrmTarget.Create(body.OwnerEmployeeId, body.Year, body.Quarter, body.Amount));
        }
        else
        {
            target.Set(body.Amount);
        }

        await dbContext.SaveChangesAsync(cancellationToken);
    }
}
