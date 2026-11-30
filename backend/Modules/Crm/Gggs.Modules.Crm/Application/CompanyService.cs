using Gggs.BuildingBlocks.Domain.Exceptions;
using Gggs.BuildingBlocks.Security;
using Gggs.Data;
using Gggs.Modules.Crm.Domain;
using Gggs.Modules.Crm.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace Gggs.Modules.Crm.Application;

/// <summary>Companies and contacts: the prospect database, duplicates, imports and the health of customers.</summary>
internal sealed class CompanyService(AppDbContext dbContext, CrmAccess access, CrmReader reader)
{
    private const int ImportRowLimit = 5000;

    public async Task<CompanyList> ListAsync(CompanyQuery query, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        CrmSettings settings = await access.SettingsAsync(cancellationToken);
        await access.SyncCustomersAsync(cancellationToken);
        IQueryable<CrmCompany> rows = await ScopedAsync(cancellationToken);
        List<CountOf<LifecycleStage>> counts = [.. (await rows.GroupBy(row => row.Lifecycle).Select(group => new { group.Key, Count = group.Count() }).ToListAsync(cancellationToken))
            .Select(row => new CountOf<LifecycleStage>(row.Key, row.Count)).OrderBy(row => row.Key)];
        if (query.Lifecycle is { } lifecycle)
        {
            rows = rows.Where(row => row.Lifecycle == lifecycle);
        }

        if (query.OwnerId is { } owner)
        {
            rows = rows.Where(row => row.OwnerEmployeeId == owner);
        }

        if (query.TerritoryId is { } territory)
        {
            rows = rows.Where(row => row.TerritoryId == territory);
        }

        if (!string.IsNullOrWhiteSpace(query.Q))
        {
            string term = query.Q.Trim();
            rows = rows.Where(row => row.Name.Contains(term) || (row.Domain != null && row.Domain.Contains(term)) || (row.City != null && row.City.Contains(term)));
        }

        List<CrmCompany> page = await rows.OrderBy(row => row.Name).Take(500).ToListAsync(cancellationToken);
        return new CompanyList(await reader.CompanyRowsAsync(page, cancellationToken), counts, counts.Sum(row => row.Count), settings.Currency);
    }

    public async Task<CompanyDetail> GetAsync(Guid id, CancellationToken cancellationToken)
    {
        CrmCompany company = await VisibleAsync(id, tracked: false, cancellationToken);
        List<ContactItem> contacts = [.. (await dbContext.CrmContacts.AsNoTracking().Where(row => row.CompanyId == id).OrderBy(row => row.Name).ToListAsync(cancellationToken)).Select(CrmReader.Contact)];
        List<CrmDeal> deals = await dbContext.CrmDeals.AsNoTracking().Where(row => row.CompanyId == id).OrderByDescending(row => row.CloseOn).ToListAsync(cancellationToken);
        List<CrmLead> leads = await dbContext.CrmLeads.AsNoTracking().Where(row => row.CompanyId == id).OrderByDescending(row => row.CreatedDate).Take(50).ToListAsync(cancellationToken);
        List<CrmTicket> tickets = await dbContext.CrmTickets.AsNoTracking().Where(row => row.CompanyId == id).OrderByDescending(row => row.OpenedAt).Take(50).ToListAsync(cancellationToken);
        List<Guid> dealIds = [.. deals.Select(deal => deal.Id)];
        List<CrmActivity> activities = await dbContext.CrmActivities.AsNoTracking()
            .Where(row => row.CompanyId == id || (row.DealId != null && dealIds.Contains(row.DealId.Value)))
            .OrderByDescending(row => row.At).Take(60).ToListAsync(cancellationToken);
        CompanyRow row = (await reader.CompanyRowsAsync([company], cancellationToken))[0];
        HealthItem? health = company.Lifecycle == LifecycleStage.Customer ? (await HealthOfAsync([company], cancellationToken)).FirstOrDefault() : null;
        return new CompanyDetail(
            row, company.Country, company.EmployeeCount, company.Phone, company.LinkedIn, company.Source, company.Notes, company.RenewalOn, contacts,
            await reader.DealRowsAsync(deals, cancellationToken), await reader.LeadRowsAsync(leads, cancellationToken),
            await reader.TicketRowsAsync(tickets, cancellationToken), await reader.ActivitiesAsync(activities, cancellationToken), health);
    }

    public async Task<CompanyDetail> SaveAsync(Guid? id, CompanyBody body, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(body);
        await access.SettingsAsync(cancellationToken);
        await access.RequireEmployeeAsync(body.OwnerEmployeeId, cancellationToken);
        var details = new CompanyDetails(body.Name, body.Website, body.Industry, body.City, body.Country, body.EmployeeCount, body.Phone, body.LinkedIn, body.Source, body.Notes, body.RenewalOn);
        CrmCompany company;
        if (id is { } existing)
        {
            company = await VisibleAsync(existing, tracked: true, cancellationToken);
            company.Update(details);
            company.SetLifecycle(company.ClientId is not null && body.Lifecycle < LifecycleStage.Customer ? LifecycleStage.Customer : body.Lifecycle);
        }
        else
        {
            company = CrmCompany.Create(details, body.Lifecycle, body.OwnerEmployeeId ?? access.Me);
            if (company.Domain is { } domain && await dbContext.CrmCompanies.AnyAsync(row => row.Domain == domain, cancellationToken))
            {
                throw new DomainRuleException("CRM_COMPANY_DUPLICATE", $"A company already uses {domain}. Open it from the prospect database instead.");
            }

            dbContext.CrmCompanies.Add(company);
        }

        company.Assign(body.OwnerEmployeeId ?? company.OwnerEmployeeId);
        List<CrmTerritory> territories = await dbContext.CrmTerritories.AsNoTracking().ToListAsync(cancellationToken);
        company.PlaceIn(body.TerritoryId is { } territory && territories.Any(row => row.Id == territory) ? territory : CrmAccess.TerritoryFor(territories, company.City, company.Country));
        await dbContext.SaveChangesAsync(cancellationToken);
        return await GetAsync(company.Id, cancellationToken);
    }

    public async Task<ContactItem> SaveContactAsync(Guid companyId, Guid? contactId, ContactBody body, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(body);
        await VisibleAsync(companyId, tracked: false, cancellationToken);
        CrmContact contact;
        if (contactId is { } existing)
        {
            contact = await dbContext.CrmContacts.FirstOrDefaultAsync(row => row.Id == existing && row.CompanyId == companyId, cancellationToken) ?? throw new NotFoundException(nameof(CrmContact), existing);
            contact.Update(body.Name, body.Title, body.Email, body.Phone, body.LinkedIn);
        }
        else
        {
            contact = CrmContact.Create(companyId, body.Name, body.Title, body.Email, body.Phone, body.LinkedIn);
            dbContext.CrmContacts.Add(contact);
        }

        await dbContext.SaveChangesAsync(cancellationToken);
        return CrmReader.Contact(contact);
    }

    public async Task DeleteContactAsync(Guid companyId, Guid contactId, CancellationToken cancellationToken)
    {
        await VisibleAsync(companyId, tracked: false, cancellationToken);
        CrmContact contact = await dbContext.CrmContacts.FirstOrDefaultAsync(row => row.Id == contactId && row.CompanyId == companyId, cancellationToken) ?? throw new NotFoundException(nameof(CrmContact), contactId);
        dbContext.CrmContacts.Remove(contact);
        await dbContext.SaveChangesAsync(cancellationToken);
    }

    // ----- Duplicates ---------------------------------------------------------------------------

    /// <summary>Companies sharing a website, or the same name when neither has a website.</summary>
    public async Task<IReadOnlyList<DuplicatePair>> DuplicatesAsync(CancellationToken cancellationToken)
    {
        List<CrmCompany> companies = await dbContext.CrmCompanies.AsNoTracking().ToListAsync(cancellationToken);
        List<(string Reason, CrmCompany First, CrmCompany Second)> pairs = [];
        foreach (IGrouping<string, CrmCompany> group in companies.Where(row => row.Domain is not null).GroupBy(row => row.Domain!).Where(group => group.Count() > 1))
        {
            List<CrmCompany> same = [.. group.OrderBy(row => row.CreatedDate)];
            pairs.AddRange(same.Skip(1).Select(other => ($"Same website: {group.Key}", same[0], other)));
        }

        foreach (IGrouping<string, CrmCompany> group in companies.Where(row => row.Domain is null && row.NameKey.Length > 0).GroupBy(row => row.NameKey).Where(group => group.Count() > 1))
        {
            List<CrmCompany> same = [.. group.OrderBy(row => row.CreatedDate)];
            pairs.AddRange(same.Skip(1).Select(other => ("Same name, neither has a website", same[0], other)));
        }

        List<CrmCompany> involved = [.. pairs.SelectMany(pair => new[] { pair.First, pair.Second }).DistinctBy(row => row.Id)];
        Dictionary<Guid, CompanyRow> rows = (await reader.CompanyRowsAsync(involved, cancellationToken)).ToDictionary(row => row.Id);
        return [.. pairs.Take(100).Select(pair => new DuplicatePair(pair.Reason, rows[pair.First.Id], rows[pair.Second.Id]))];
    }

    /// <summary>Keeps one company and moves everything of the other onto it: contacts, leads, deals, activity and tickets.</summary>
    public async Task<CompanyDetail> MergeAsync(Guid keepId, Guid otherId, CancellationToken cancellationToken)
    {
        if (keepId == otherId)
        {
            throw new DomainRuleException("CRM_MERGE_SAME", "Pick two different companies.");
        }

        CrmCompany keep = await VisibleAsync(keepId, tracked: true, cancellationToken);
        CrmCompany other = await VisibleAsync(otherId, tracked: true, cancellationToken);
        if (keep.ClientId is not null && other.ClientId is not null && keep.ClientId != other.ClientId)
        {
            throw new DomainRuleException("CRM_MERGE_CUSTOMERS", "Both companies are different ERP customers; merge them in Customers first.");
        }

        if (other.ClientId is { } clientId)
        {
            keep.LinkCustomer(clientId);
        }

        keep.Complete(new CompanyDetails(keep.Name, other.Domain, other.Industry, other.City, other.Country, other.EmployeeCount, other.Phone, other.LinkedIn, null, null, null));
        keep.Advance(other.Lifecycle);
        keep.Assign(keep.OwnerEmployeeId ?? other.OwnerEmployeeId);
        foreach (CrmContact contact in await dbContext.CrmContacts.Where(row => row.CompanyId == otherId).ToListAsync(cancellationToken))
        {
            contact.MoveTo(keepId);
        }

        foreach (CrmLead lead in await dbContext.CrmLeads.Where(row => row.CompanyId == otherId).ToListAsync(cancellationToken))
        {
            lead.LinkCompany(keepId);
        }

        foreach (CrmDeal deal in await dbContext.CrmDeals.Where(row => row.CompanyId == otherId).ToListAsync(cancellationToken))
        {
            deal.Update(new DealDetails(deal.Name, keepId, deal.ContactId, deal.Amount, deal.Currency, deal.CloseOn, deal.NextStep, deal.Source, deal.Description, deal.CampaignId, deal.CompetitorIds));
        }

        foreach (CrmActivity activity in await dbContext.CrmActivities.Where(row => row.CompanyId == otherId).ToListAsync(cancellationToken))
        {
            activity.MoveTo(null, null, keepId);
        }

        foreach (CrmTicket ticket in await dbContext.CrmTickets.Where(row => row.CompanyId == otherId).ToListAsync(cancellationToken))
        {
            ticket.MoveTo(keepId);
        }

        dbContext.CrmCompanies.Remove(other);
        await dbContext.SaveChangesAsync(cancellationToken);
        return await GetAsync(keepId, cancellationToken);
    }

    // ----- Import -------------------------------------------------------------------------------

    public static readonly IReadOnlyList<NamedField> ImportFields =
    [
        new("company", "Company name"), new("website", "Website or domain"), new("industry", "Industry"), new("city", "City"), new("country", "Country"),
        new("employees", "Company size"), new("phone", "Company phone"), new("linkedin", "Company LinkedIn"),
        new("contact", "Contact full name"), new("firstName", "Contact first name"), new("lastName", "Contact last name"), new("title", "Job title"),
        new("email", "Email"), new("contactPhone", "Contact phone"),
    ];

    private static readonly Dictionary<string, string> HeaderMap = new(StringComparer.OrdinalIgnoreCase)
    {
        ["company"] = "company", ["companyname"] = "company", ["company name"] = "company", ["organization"] = "company", ["organisation"] = "company", ["account"] = "company", ["account name"] = "company",
        ["website"] = "website", ["domain"] = "website", ["company website"] = "website", ["url"] = "website", ["company domain"] = "website",
        ["industry"] = "industry", ["sector"] = "industry",
        ["city"] = "city", ["hq city"] = "city", ["company city"] = "city", ["location"] = "city",
        ["country"] = "country", ["hq country"] = "country", ["company country"] = "country",
        ["employees"] = "employees", ["# employees"] = "employees", ["company size"] = "employees", ["employee count"] = "employees", ["size"] = "employees",
        ["company phone"] = "phone", ["phone number"] = "phone",
        ["company linkedin"] = "linkedin", ["company linkedin url"] = "linkedin",
        ["name"] = "contact", ["full name"] = "contact", ["contact"] = "contact", ["contact name"] = "contact",
        ["first name"] = "firstName", ["firstname"] = "firstName", ["last name"] = "lastName", ["lastname"] = "lastName", ["surname"] = "lastName",
        ["title"] = "title", ["job title"] = "title", ["designation"] = "title", ["position"] = "title",
        ["email"] = "email", ["email address"] = "email", ["work email"] = "email", ["e-mail"] = "email",
        ["phone"] = "contactPhone", ["mobile"] = "contactPhone", ["mobile phone"] = "contactPhone", ["direct phone"] = "contactPhone", ["contact phone"] = "contactPhone",
    };

    public static ImportPreview Preview(string csv)
    {
        List<List<string>> rows = Csv.Parse(csv);
        if (rows.Count == 0)
        {
            throw new DomainRuleException("CRM_IMPORT_EMPTY", "The file is empty.");
        }

        List<string> headers = rows[0];
        List<string>? first = rows.Count > 1 ? rows[1] : null;
        return new ImportPreview(
            rows.Count - 1,
            [.. headers.Select((header, index) => new ImportColumn(header, HeaderMap.GetValueOrDefault(header.Trim()), first is not null && index < first.Count ? first[index] : null))],
            ImportFields);
    }

    /// <summary>
    /// Checks every row against the companies already here (by website, then by name for companies
    /// without one) and, unless it is a dry run, adds the new companies and contacts in one go - a bad
    /// file never half-imports.
    /// </summary>
    public async Task<ImportResult> ImportAsync(string csv, IReadOnlyDictionary<string, string?> mapping, bool apply, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(mapping);
        await access.SettingsAsync(cancellationToken);
        List<List<string>> rows = Csv.Parse(csv);
        if (rows.Count < 2)
        {
            throw new DomainRuleException("CRM_IMPORT_EMPTY", "The file has no rows under its header.");
        }

        if (rows.Count - 1 > ImportRowLimit)
        {
            throw new DomainRuleException("CRM_IMPORT_SIZE", $"Import up to {ImportRowLimit:N0} rows at a time; split the file.");
        }

        List<string> headers = rows[0];
        Dictionary<string, int> column = [];
        foreach ((string header, string? field) in mapping)
        {
            int index = headers.FindIndex(item => string.Equals(item.Trim(), header.Trim(), StringComparison.OrdinalIgnoreCase));
            if (index >= 0 && !string.IsNullOrWhiteSpace(field) && ImportFields.Any(item => item.Key == field))
            {
                column.TryAdd(field, index);
            }
        }

        if (!column.ContainsKey("company"))
        {
            throw new DomainRuleException("CRM_IMPORT_MAPPING", "Match a column to Company name.");
        }

        List<CrmCompany> existing = await dbContext.CrmCompanies.ToListAsync(cancellationToken);
        Dictionary<string, CrmCompany> byDomain = existing.Where(row => row.Domain is not null).GroupBy(row => row.Domain!).ToDictionary(group => group.Key, group => group.First());
        Dictionary<string, CrmCompany> byName = existing.Where(row => row.Domain is null).GroupBy(row => row.NameKey).ToDictionary(group => group.Key, group => group.First());
        HashSet<string> emails = [.. await dbContext.CrmContacts.AsNoTracking().Where(row => row.Email != null).Select(row => row.Email!).ToListAsync(cancellationToken)];
        List<CrmTerritory> territories = await dbContext.CrmTerritories.AsNoTracking().ToListAsync(cancellationToken);
        Dictionary<string, int> seenInFile = new(StringComparer.OrdinalIgnoreCase);
        List<ImportRowReport> report = [];
        int created = 0, matched = 0, repeated = 0, errors = 0, contacts = 0;
        HashSet<Guid> createdIds = [];

        for (int index = 1; index < rows.Count; index++)
        {
            List<string> row = rows[index];
            int line = index + 1;
            string? Value(string field) => column.TryGetValue(field, out int at) && at < row.Count && !string.IsNullOrWhiteSpace(row[at]) ? row[at].Trim() : null;
            if (row.All(string.IsNullOrWhiteSpace))
            {
                continue;
            }

            string? name = Value("company");
            if (name is null)
            {
                errors++;
                report.Add(new ImportRowReport(line, "Error", "Company name is empty."));
                continue;
            }

            string? email = Value("email");
            if (email is not null && !email.Contains('@', StringComparison.Ordinal))
            {
                errors++;
                report.Add(new ImportRowReport(line, "Error", $"\"{email}\" is not an email address."));
                continue;
            }

            int? size = int.TryParse(Value("employees")?.Replace(",", string.Empty, StringComparison.Ordinal).Split('-')[0].Trim().TrimEnd('+'), out int parsed) ? parsed : null;
            var details = new CompanyDetails(name, Value("website") ?? (email is not null && !CrmText.IsFreeMail(email) ? email : null), Value("industry"), Value("city"), Value("country"), size, Value("phone"), Value("linkedin"), "Prospect import", null, null);
            string? domain = CrmText.Domain(details.Website);
            string key = domain ?? "name:" + CrmText.NameKey(name);
            CrmCompany? company = domain is not null ? byDomain.GetValueOrDefault(domain) : byName.GetValueOrDefault(CrmText.NameKey(name));
            string outcome;
            if (seenInFile.TryGetValue(key, out int firstLine))
            {
                repeated++;
                outcome = "Repeated";
                report.Add(new ImportRowReport(line, outcome, $"Same company as line {firstLine}; its contact is added there."));
            }
            else if (company is not null && !createdIds.Contains(company.Id))
            {
                matched++;
                outcome = "Matched";
                company.Complete(details);
                report.Add(new ImportRowReport(line, outcome, domain is not null ? $"Already here as {company.Name} (same website {domain})." : $"Already here as {company.Name} (same name; no website to compare)."));
            }
            else
            {
                created++;
                outcome = "New";
                company = CrmCompany.Create(details, LifecycleStage.Raw, null);
                company.PlaceIn(CrmAccess.TerritoryFor(territories, company.City, company.Country));
                dbContext.CrmCompanies.Add(company);
                createdIds.Add(company.Id);
                if (company.Domain is { } newDomain)
                {
                    byDomain[newDomain] = company;
                }
                else
                {
                    byName[company.NameKey] = company;
                }
            }

            seenInFile.TryAdd(key, line);
            company ??= domain is not null ? byDomain.GetValueOrDefault(domain) : byName.GetValueOrDefault(CrmText.NameKey(name));
            string? person = Value("contact") ?? string.Join(' ', new[] { Value("firstName"), Value("lastName") }.Where(part => part is not null)).Trim();
            if (company is not null && !string.IsNullOrWhiteSpace(person))
            {
                string? normalised = email?.Trim().ToLowerInvariant();
                if (normalised is not null && emails.Contains(normalised))
                {
                    if (outcome != "New")
                    {
                        report.Add(new ImportRowReport(line, "Contact", $"{person} is already a contact ({normalised})."));
                    }
                }
                else
                {
                    try
                    {
                        dbContext.CrmContacts.Add(CrmContact.Create(company.Id, person, Value("title"), email, Value("contactPhone"), null));
                        contacts++;
                        if (normalised is not null)
                        {
                            emails.Add(normalised);
                        }
                    }
                    catch (DomainRuleException error)
                    {
                        report.Add(new ImportRowReport(line, "Warning", error.Message));
                    }
                }
            }

            if (email is not null && CrmText.IsFreeMail(email) && Value("website") is null)
            {
                report.Add(new ImportRowReport(line, "Warning", "Free email address and no website: matched on the company name only."));
            }
        }

        if (apply)
        {
            await dbContext.SaveChangesAsync(cancellationToken);
        }
        else
        {
            dbContext.ChangeTracker.Clear();
        }

        return new ImportResult(apply, rows.Count - 1, created, matched, repeated, errors, contacts, [.. report.OrderBy(row => row.Line).Take(500)]);
    }

    // ----- Health -------------------------------------------------------------------------------

    public async Task<IReadOnlyList<HealthItem>> HealthAsync(CancellationToken cancellationToken)
    {
        IQueryable<CrmCompany> rows = await ScopedAsync(cancellationToken, Permissions.Crm.SuccessView);
        List<CrmCompany> customers = await rows.Where(row => row.Lifecycle == LifecycleStage.Customer).OrderBy(row => row.Name).Take(500).ToListAsync(cancellationToken);
        return [.. (await HealthOfAsync(customers, cancellationToken)).OrderBy(row => row.Score)];
    }

    /// <summary>
    /// A customer's health out of 100: open tickets, missed SLAs in the last 90 days, how long since
    /// anyone spoke to them, and a renewal coming up all take points off.
    /// </summary>
    private async Task<List<HealthItem>> HealthOfAsync(IReadOnlyList<CrmCompany> customers, CancellationToken cancellationToken)
    {
        CrmSettings settings = await access.SettingsAsync(cancellationToken);
        DateOnly today = await access.TodayAsync(cancellationToken);
        DateTime now = access.Now;
        List<Guid> ids = [.. customers.Select(row => row.Id)];
        List<CrmTicket> tickets = await dbContext.CrmTickets.AsNoTracking().Where(row => ids.Contains(row.CompanyId) && row.OpenedAt >= now.AddDays(-90)).ToListAsync(cancellationToken);
        CrmStage won = await access.StageOfKindAsync(StageKind.Won, cancellationToken);
        DateOnly yearAgo = today.AddYears(-1);
        List<CrmDeal> wonDeals = await dbContext.CrmDeals.AsNoTracking().Where(row => ids.Contains(row.CompanyId) && row.StageId == won.Id && row.ClosedOn >= yearAgo).ToListAsync(cancellationToken);
        List<Guid> dealIds = await dbContext.CrmDeals.AsNoTracking().Where(row => ids.Contains(row.CompanyId)).Select(row => row.Id).ToListAsync(cancellationToken);
        var lastByCompany = await dbContext.CrmActivities.AsNoTracking().Where(row => row.Kind != ActivityKind.Update && row.CompanyId != null && ids.Contains(row.CompanyId.Value))
            .GroupBy(row => row.CompanyId!.Value).Select(group => new { group.Key, Last = group.Max(row => row.At) }).ToListAsync(cancellationToken);
        Dictionary<Guid, Guid> dealCompany = await dbContext.CrmDeals.AsNoTracking().Where(row => ids.Contains(row.CompanyId)).ToDictionaryAsync(row => row.Id, row => row.CompanyId, cancellationToken);
        var lastByDeal = await dbContext.CrmActivities.AsNoTracking().Where(row => row.Kind != ActivityKind.Update && row.DealId != null && dealIds.Contains(row.DealId.Value))
            .GroupBy(row => row.DealId!.Value).Select(group => new { group.Key, Last = group.Max(row => row.At) }).ToListAsync(cancellationToken);
        Dictionary<Guid, DateTime> last = lastByCompany.ToDictionary(row => row.Key, row => row.Last);
        foreach (var row in lastByDeal)
        {
            Guid company = dealCompany[row.Key];
            if (!last.TryGetValue(company, out DateTime seen) || row.Last > seen)
            {
                last[company] = row.Last;
            }
        }

        Dictionary<Guid, string> names = await access.NamesAsync(customers.Select(row => row.OwnerEmployeeId), cancellationToken);
        List<HealthItem> items = [];
        foreach (CrmCompany company in customers)
        {
            List<CrmTicket> mine = [.. tickets.Where(row => row.CompanyId == company.Id)];
            int open = mine.Count(row => row.IsOpen);
            int breaches = mine.Count(row => row.Breached(now));
            DateOnly? lastOn = last.TryGetValue(company.Id, out DateTime at) ? DateOnly.FromDateTime(at) : null;
            List<string> signals = [];
            int score = 100;
            if (open > 0)
            {
                score -= Math.Min(30, open * 10);
                signals.Add(open == 1 ? "1 open ticket" : $"{open} open tickets");
            }

            if (breaches > 0)
            {
                score -= Math.Min(30, breaches * 15);
                signals.Add(breaches == 1 ? "1 missed SLA in 90 days" : $"{breaches} missed SLAs in 90 days");
            }

            if (lastOn is null || lastOn < today.AddDays(-60))
            {
                score -= 20;
                signals.Add(lastOn is null ? "No activity logged" : $"No contact since {lastOn:d MMM yyyy}");
            }

            if (company.RenewalOn is { } renewal && renewal <= today.AddDays(90))
            {
                score -= 10;
                signals.Add(renewal < today ? "Renewal date has passed" : $"Renews {renewal:d MMM yyyy}");
            }

            if (signals.Count == 0)
            {
                signals.Add("No warning signs");
            }

            decimal arr = await access.SumAsync(wonDeals.Where(row => row.CompanyId == company.Id), cancellationToken);
            items.Add(new HealthItem(company.Id, company.Name, Math.Clamp(score, 0, 100), arr, settings.Currency, company.RenewalOn, open, breaches, lastOn, signals,
                company.OwnerEmployeeId, company.OwnerEmployeeId is { } owner ? names.GetValueOrDefault(owner) : null));
        }

        return items;
    }

    // ----- Internals ----------------------------------------------------------------------------

    public async Task<IQueryable<CrmCompany>> ScopedAsync(CancellationToken cancellationToken, string permission = Permissions.Crm.ProspectView)
    {
        CrmScope scope = await access.ScopeAsync(permission, cancellationToken);
        IQueryable<CrmCompany> rows = dbContext.CrmCompanies.AsNoTracking();
        return scope.Owners is { } owners ? rows.Where(row => row.OwnerEmployeeId == null || owners.Contains(row.OwnerEmployeeId.Value)) : rows;
    }

    public async Task<CrmCompany> VisibleAsync(Guid id, bool tracked, CancellationToken cancellationToken)
    {
        IQueryable<CrmCompany> rows = tracked ? dbContext.CrmCompanies : dbContext.CrmCompanies.AsNoTracking();
        CrmCompany company = await rows.FirstOrDefaultAsync(row => row.Id == id, cancellationToken) ?? throw new NotFoundException(nameof(CrmCompany), id);
        CrmScope scope = await access.ScopeAsync(Permissions.Crm.ProspectView, cancellationToken);
        return scope.Sees(company.OwnerEmployeeId) ? company : throw new NotFoundException(nameof(CrmCompany), id);
    }
}

/// <summary>A small RFC 4180 CSV reader: quoted fields, doubled quotes, commas and line breaks inside quotes.</summary>
internal static class Csv
{
    public static List<List<string>> Parse(string text)
    {
        List<List<string>> rows = [];
        List<string> row = [];
        var field = new System.Text.StringBuilder();
        bool quoted = false;
        string source = (text ?? string.Empty).TrimStart('﻿');
        char separator = Separator(source);
        for (int index = 0; index < source.Length; index++)
        {
            char c = source[index];
            if (quoted)
            {
                if (c == '"' && index + 1 < source.Length && source[index + 1] == '"')
                {
                    field.Append('"');
                    index++;
                }
                else if (c == '"')
                {
                    quoted = false;
                }
                else
                {
                    field.Append(c);
                }
            }
            else if (c == '"' && field.Length == 0)
            {
                quoted = true;
            }
            else if (c == separator)
            {
                row.Add(field.ToString());
                field.Clear();
            }
            else if (c is '\n' or '\r')
            {
                if (c == '\r' && index + 1 < source.Length && source[index + 1] == '\n')
                {
                    index++;
                }

                row.Add(field.ToString());
                field.Clear();
                rows.Add(row);
                row = [];
            }
            else
            {
                field.Append(c);
            }
        }

        if (field.Length > 0 || row.Count > 0)
        {
            row.Add(field.ToString());
            rows.Add(row);
        }

        return [.. rows.Where(item => item.Any(value => !string.IsNullOrWhiteSpace(value)))];
    }

    /// <summary>Comma, unless the header line has more semicolons or tabs (Excel in some locales).</summary>
    private static char Separator(string text)
    {
        int end = text.IndexOfAny(['\r', '\n']);
        string header = end >= 0 ? text[..end] : text;
        int commas = header.Count(c => c == ','), semicolons = header.Count(c => c == ';'), tabs = header.Count(c => c == '\t');
        return tabs > commas && tabs > semicolons ? '\t' : semicolons > commas ? ';' : ',';
    }
}
