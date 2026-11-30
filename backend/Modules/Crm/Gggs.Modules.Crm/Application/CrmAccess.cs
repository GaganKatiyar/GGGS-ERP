using Gggs.BuildingBlocks.Application;
using Gggs.BuildingBlocks.Domain.Exceptions;
using Gggs.BuildingBlocks.MultiTenancy;
using Gggs.Data;
using Gggs.Modules.Client.Contracts;
using Gggs.Modules.Crm.Domain;
using Gggs.Modules.Crm.Infrastructure;
using Gggs.Modules.Employee.Contracts;
using Gggs.Modules.MasterData.Contracts;
using Microsoft.EntityFrameworkCore;

namespace Gggs.Modules.Crm.Application;

/// <summary>
/// Whose records a grant reaches: null owners means everyone. Records nobody owns yet (a fresh
/// prospect, an inbound lead) are visible to anyone who may see that kind of record at all.
/// </summary>
internal sealed record CrmScope(List<Guid>? Owners)
{
    public bool All => Owners is null;

    public bool Sees(Guid? owner) => Owners is null || owner is null || Owners.Contains(owner.Value);
}

/// <summary>What every CRM service needs: who is asking, their scope, the date, names and the organisation's set-up.</summary>
internal sealed class CrmAccess(
    AppDbContext dbContext,
    IEmployeeDirectory employees,
    IClientDirectory clients,
    ICurrencyRates rates,
    ICurrentUser currentUser,
    ITenantClock clock,
    TimeProvider timeProvider)
{
    private CrmSettings? settings;
    private List<CrmStage>? stages;
    private readonly Dictionary<string, decimal?> rateCache = new(StringComparer.OrdinalIgnoreCase);

    public Guid? Me => currentUser.EmployeeId;

    public DateTime Now => timeProvider.GetUtcNow().UtcDateTime;

    public Guid MeOrThrow() => currentUser.EmployeeId ?? throw new DomainRuleException("CRM_NO_EMPLOYEE", "Your account is not linked to an employee record.");

    public Task<DateOnly> TodayAsync(CancellationToken cancellationToken) => clock.TodayAsync(cancellationToken);

    public Task<DateTime> LocalAsync(DateTime utc, CancellationToken cancellationToken) => clock.ToLocalAsync(utc, cancellationToken);

    public async Task<DateTime> UtcAsync(DateTime local, CancellationToken cancellationToken)
        => await clock.ToUtcAsync(DateOnly.FromDateTime(local), TimeOnly.FromDateTime(local), cancellationToken);

    /// <summary>The owners the caller's grant of <paramref name="permission"/> reaches; always including themselves.</summary>
    public async Task<CrmScope> ScopeAsync(string permission, CancellationToken cancellationToken)
    {
        IReadOnlyCollection<Guid>? ids = await employees.InScopeIdsAsync(permission, cancellationToken);
        if (ids is null)
        {
            return new CrmScope(null);
        }

        List<Guid> owners = [.. ids];
        if (Me is { } me && !owners.Contains(me))
        {
            owners.Add(me);
        }

        return new CrmScope(owners);
    }

    public async Task<Dictionary<Guid, string>> NamesAsync(IEnumerable<Guid?> ids, CancellationToken cancellationToken)
    {
        List<Guid> wanted = [.. ids.Where(id => id is not null).Select(id => id!.Value).Distinct()];
        return wanted.Count == 0
            ? []
            : (await employees.GetManyAsync(wanted, cancellationToken)).ToDictionary(person => person.Id, person => person.DisplayName);
    }

    public async Task RequireEmployeeAsync(Guid? employeeId, CancellationToken cancellationToken)
    {
        if (employeeId is { } id && !await employees.IsActiveAsync(id, cancellationToken))
        {
            throw new DomainRuleException("CRM_EMPLOYEE", "Pick a current employee.");
        }
    }

    /// <summary>The organisation's settings, creating the CRM's defaults the first time it is opened.</summary>
    public async Task<CrmSettings> SettingsAsync(CancellationToken cancellationToken)
    {
        if (settings is not null)
        {
            return settings;
        }

        settings = await dbContext.CrmSettings.FirstOrDefaultAsync(cancellationToken);
        if (settings is null)
        {
            settings = CrmSettings.Default();
            dbContext.CrmSettings.Add(settings);
            if (!await dbContext.CrmStages.AnyAsync(cancellationToken))
            {
                dbContext.CrmStages.AddRange(CrmDefaults.Stages());
            }

            if (!await dbContext.CrmScoringRules.AnyAsync(cancellationToken))
            {
                dbContext.CrmScoringRules.AddRange(CrmDefaults.Rules());
            }

            if (!await dbContext.CrmSlaPolicies.AnyAsync(cancellationToken))
            {
                dbContext.CrmSlaPolicies.AddRange(CrmDefaults.SlaPolicies());
            }

            await dbContext.SaveChangesAsync(cancellationToken);
            await SyncCustomersAsync(cancellationToken);
        }

        return settings;
    }

    /// <summary>The pipeline stages in order: the open ones, then Won, then Lost.</summary>
    public async Task<List<CrmStage>> StagesAsync(CancellationToken cancellationToken)
    {
        if (stages is not null)
        {
            return stages;
        }

        await SettingsAsync(cancellationToken);
        stages = [.. (await dbContext.CrmStages.AsNoTracking().ToListAsync(cancellationToken)).OrderBy(stage => stage.Kind).ThenBy(stage => stage.SortOrder)];
        return stages;
    }

    public void ForgetStages() => stages = null;

    public async Task<CrmStage> StageOfKindAsync(StageKind kind, CancellationToken cancellationToken)
        => (await StagesAsync(cancellationToken)).FirstOrDefault(stage => stage.Kind == kind)
           ?? throw new DomainRuleException("CRM_STAGE_MISSING", $"The pipeline has no {kind} stage.");

    /// <summary>
    /// Every ERP customer has a company here: customers created outside the CRM (a booking without a
    /// deal, Customers itself) are added, matched by name to an unlinked company where there is one.
    /// </summary>
    public async Task SyncCustomersAsync(CancellationToken cancellationToken)
    {
        IReadOnlyList<ClientSummary> active = await clients.ListActiveAsync(cancellationToken);
        if (active.Count == 0)
        {
            return;
        }

        List<CrmCompany> companies = await dbContext.CrmCompanies.ToListAsync(cancellationToken);
        HashSet<Guid> linked = [.. companies.Where(company => company.ClientId is not null).Select(company => company.ClientId!.Value)];
        bool changed = false;
        foreach (ClientSummary client in active.Where(client => !linked.Contains(client.Id)))
        {
            string key = CrmText.NameKey(client.Name);
            CrmCompany? match = companies.FirstOrDefault(company => company.ClientId is null && company.NameKey == key);
            if (match is not null)
            {
                match.LinkCustomer(client.Id);
            }
            else
            {
                CrmCompany company = CrmCompany.ForCustomer(client.Id, client.Name, client.AccountManagerEmployeeId);
                dbContext.CrmCompanies.Add(company);
                companies.Add(company);
            }

            changed = true;
        }

        if (changed)
        {
            await dbContext.SaveChangesAsync(cancellationToken);
        }
    }

    /// <summary>An amount in the organisation's CRM currency; unchanged when no rate is known.</summary>
    public async Task<decimal> InHomeCurrencyAsync(decimal amount, string currency, CancellationToken cancellationToken)
    {
        string home = (await SettingsAsync(cancellationToken)).Currency;
        if (amount == 0 || string.Equals(currency, home, StringComparison.OrdinalIgnoreCase))
        {
            return amount;
        }

        if (!rateCache.TryGetValue(currency, out decimal? rate))
        {
            rate = (await rates.ConvertAsync(1_000_000m, currency, home, await TodayAsync(cancellationToken), cancellationToken))?.Amount / 1_000_000m;
            rateCache[currency] = rate;
        }

        return rate is { } known ? decimal.Round(amount * known, 2) : amount;
    }

    public async Task<decimal> SumAsync(IEnumerable<CrmDeal> deals, CancellationToken cancellationToken)
    {
        decimal total = 0;
        foreach (CrmDeal deal in deals)
        {
            total += await InHomeCurrencyAsync(deal.Amount, deal.Currency, cancellationToken);
        }

        return total;
    }

    /// <summary>A lead's score and the rules that made it.</summary>
    public static (int Score, List<ScoreLine> Lines) Score(CrmLead lead, CrmCompany? company, IReadOnlyList<CrmScoringRule> rules)
    {
        ArgumentNullException.ThrowIfNull(lead);
        ArgumentNullException.ThrowIfNull(rules);
        List<ScoreLine> lines = [];
        IReadOnlyList<string> signals = lead.Signals;
        foreach (CrmScoringRule rule in rules.Where(rule => rule.Enabled).OrderBy(rule => rule.SortOrder))
        {
            bool matches = rule.Kind switch
            {
                ScoringRuleKind.TitleContains => lead.Title is { } title && rule.Words().Any(word => title.Contains(word, StringComparison.OrdinalIgnoreCase)),
                ScoringRuleKind.CompanySizeAtLeast => company?.EmployeeCount is { } size && int.TryParse(rule.Value, out int minimum) && size >= minimum,
                ScoringRuleKind.SourceIs => lead.Source is { } source && rule.Words().Contains(source.Trim().ToLowerInvariant()),
                ScoringRuleKind.FreeEmailDomain => CrmText.IsFreeMail(lead.Email),
                ScoringRuleKind.InTerritory => company?.TerritoryId is not null,
                ScoringRuleKind.Signal => signals.Contains(rule.Value.Trim().ToLowerInvariant()),
                _ => false,
            };
            if (matches)
            {
                lines.Add(new ScoreLine(rule.Label, rule.Points));
            }
        }

        return (Math.Clamp(lines.Sum(line => line.Points), 0, 100), lines);
    }

    /// <summary>The first territory that lists the company's city or country.</summary>
    public static Guid? TerritoryFor(IReadOnlyList<CrmTerritory> territories, string? city, string? country)
        => territories.FirstOrDefault(territory => territory.CoversPlace(city, country))?.Id;
}

/// <summary>What a new organisation's CRM starts with.</summary>
internal static class CrmDefaults
{
    public static IReadOnlyList<string> LostReasons { get; } = ["Price", "Lost to a competitor", "No decision", "Timing", "Scope did not fit", "No budget"];

    public static IReadOnlyList<string> Sources { get; } = ["Website", "Referral", "Partner", "Webinar", "Event", "Email campaign", "Cold call", "LinkedIn", "Advertising", "Prospect import", "Existing customer", "Other"];

    public static IEnumerable<CrmStage> Stages() =>
    [
        CrmStage.Create("Discovery", 10, "#64748B", 1, StageKind.Open),
        CrmStage.Create("Requirements", 25, "#0EA5E9", 2, StageKind.Open),
        CrmStage.Create("Solution & estimate", 40, "#6366F1", 3, StageKind.Open),
        CrmStage.Create("Proposal sent", 60, "#8B5CF6", 4, StageKind.Open),
        CrmStage.Create("Negotiation", 80, "#F59E0B", 5, StageKind.Open),
        CrmStage.Create("Won", 100, "#16A34A", 1, StageKind.Won),
        CrmStage.Create("Lost", 0, "#DC2626", 1, StageKind.Lost),
    ];

    public static IEnumerable<CrmScoringRule> Rules() =>
    [
        CrmScoringRule.Create(ScoringRuleKind.TitleContains, "Job title is Director, VP, Head or C-level", "director,vp,vice president,head,chief,cto,cio,ceo,cfo,coo,founder,owner", 20, true, 1),
        CrmScoringRule.Create(ScoringRuleKind.CompanySizeAtLeast, "Company has 200 or more employees", "200", 15, true, 2),
        CrmScoringRule.Create(ScoringRuleKind.Signal, "Visited the pricing or case-study pages", "pricing", 10, true, 3),
        CrmScoringRule.Create(ScoringRuleKind.Signal, "Opened 3 or more campaign emails", "emails", 10, true, 4),
        CrmScoringRule.Create(ScoringRuleKind.SourceIs, "Came from a webinar or event", "webinar,event", 15, true, 5),
        CrmScoringRule.Create(ScoringRuleKind.SourceIs, "Came through a referral or partner", "referral,partner", 20, true, 6),
        CrmScoringRule.Create(ScoringRuleKind.InTerritory, "Company is in one of our territories", null, 10, true, 7),
        CrmScoringRule.Create(ScoringRuleKind.FreeEmailDomain, "Uses a free email address", null, -25, true, 8),
    ];

    public static IEnumerable<CrmSlaPolicy> SlaPolicies() =>
    [
        CrmSlaPolicy.Create(TicketPriority.Urgent, 30, 4 * 60, businessHoursOnly: false),
        CrmSlaPolicy.Create(TicketPriority.High, 60, 9 * 60, businessHoursOnly: true),
        CrmSlaPolicy.Create(TicketPriority.Normal, 4 * 60, 3 * 9 * 60, businessHoursOnly: true),
        CrmSlaPolicy.Create(TicketPriority.Low, 9 * 60, 10 * 9 * 60, businessHoursOnly: true),
    ];
}
