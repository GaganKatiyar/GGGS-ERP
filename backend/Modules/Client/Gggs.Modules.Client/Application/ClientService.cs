using System.Linq.Expressions;
using Gggs.BuildingBlocks.Application;
using Gggs.BuildingBlocks.Domain.Exceptions;
using Gggs.Data;
using Gggs.Modules.Client.Contracts;
using Gggs.Modules.Client.Domain;
using Gggs.Modules.Client.Infrastructure;
using Gggs.Modules.Employee.Contracts;
using Gggs.Modules.MasterData.Contracts;
using Gggs.Modules.Organization.Contracts;
using Microsoft.EntityFrameworkCore;
using ClientEntity = Gggs.Modules.Client.Domain.Client;

namespace Gggs.Modules.Client.Application;

public sealed record ClientListQuery
{
    public string? Search { get; init; }

    public ClientStatus? Status { get; init; }

    public string? IndustryCode { get; init; }

    public Guid? AccountManagerEmployeeId { get; init; }

    public string? GeographyCode { get; init; }

    public CustomerBilling? Billing { get; init; }

    public Guid? BillingCompanyId { get; init; }

    public Guid? PartnerId { get; init; }

    public int? Page { get; init; }

    public int? PageSize { get; init; }

    public string? Sort { get; init; }

    public PageRequest ToPageRequest() => new() { Page = Page ?? 1, PageSize = PageSize ?? PageRequest.DefaultPageSize, Sort = Sort, Search = Search };
}

public sealed record ClientItem(
    Guid Id,
    string Code,
    string Name,
    string? LegalName,
    string? IndustryCode,
    string? IndustryName,
    string? CountryCode,
    string? StateCode,
    string? City,
    string? Address,
    string? PostalCode,
    string? Website,
    string? Email,
    string? Phone,
    string? TaxId,
    Guid? AccountManagerEmployeeId,
    string? AccountManagerName,
    ClientStatus Status,
    string? Notes,
    string? PrimaryContactName,
    string? PrimaryContactEmail,
    int ContactCount,
    DateTime CreatedDate,
    string? GeographyCode = null,
    string? GeographyName = null,
    string? SubDomainCode = null,
    string? SubDomainName = null,
    string? LeadSourceCode = null,
    string? LeadProcessingCode = null,
    DateOnly? CustomerSince = null,
    bool NewsletterOptOut = false,
    CustomerBilling Billing = CustomerBilling.Direct,
    Guid? PartnerId = null,
    string? PartnerName = null,
    Guid? BillingCompanyId = null,
    string? BillingCompanyName = null,
    string? Currency = null,
    int? PaymentTermDays = null,
    bool HasDeliveryContact = false);

public sealed record ContactItem(
    Guid Id,
    Guid ClientId,
    string? ClientName,
    string Name,
    string? Designation,
    string? Email,
    string? Phone,
    string? Department,
    bool IsPrimary,
    string? Notes,
    string? Salutation = null,
    string? RelationshipCode = null,
    string? StakeholderRoleCode = null,
    string? LinkedIn = null,
    bool IsActive = true);

public sealed record ClientDetail(ClientItem Client, IReadOnlyList<ContactItem> Contacts);

public sealed record ClientRequest(
    string Code,
    string Name,
    string? LegalName,
    string? IndustryCode,
    string? CountryCode,
    string? StateCode,
    string? City,
    string? Address,
    string? PostalCode,
    string? Website,
    string? Email,
    string? Phone,
    string? TaxId,
    Guid? AccountManagerEmployeeId,
    string? Notes,
    ClientStatus? Status,
    ContactBody? PrimaryContact,
    CommercialBody? Commercial = null,
    IReadOnlyList<ContactBody>? Contacts = null);

/// <summary>
/// The customer's commercial details. Left out (null) by callers that only edit the profile, so
/// those keep what is there; sent by the customer form, which always has them.
/// </summary>
public sealed record CommercialBody(
    string? GeographyCode,
    string? SubDomainCode,
    string? LeadSourceCode,
    string? LeadProcessingCode,
    DateOnly? CustomerSince,
    bool NewsletterOptOut,
    CustomerBilling Billing,
    Guid? PartnerId,
    Guid? BillingCompanyId,
    string? Currency,
    int? PaymentTermDays);

public sealed record ContactBody(
    string Name,
    string? Designation,
    string? Email,
    string? Phone,
    string? Department,
    string? Notes,
    bool? IsPrimary,
    Guid? Id = null,
    string? Salutation = null,
    string? RelationshipCode = null,
    string? StakeholderRoleCode = null,
    string? LinkedIn = null,
    bool? IsActive = null);

public sealed record PartnerItem(
    Guid Id,
    string Code,
    string Name,
    Guid? BillingCompanyId,
    string? BillingCompanyName,
    string Currency,
    int PaymentTermDays,
    string? Address,
    string? City,
    string? State,
    string? Country,
    string? ContactName,
    string? ContactEmail,
    string? ContactPhone,
    bool IsActive,
    int ActiveCustomers,
    int InactiveCustomers);

public sealed record PartnerBody(
    string Code,
    string Name,
    Guid? BillingCompanyId,
    string Currency,
    int PaymentTermDays,
    string? Address,
    string? City,
    string? State,
    string? Country,
    string? ContactName,
    string? ContactEmail,
    string? ContactPhone,
    bool IsActive = true);

/// <summary>One of our own companies (legal entities) that can raise invoices.</summary>
public sealed record BillingCompanyItem(Guid Id, string Name);

public sealed record ClientStatusBody(ClientStatus Status);

public sealed record ContactListQuery
{
    public string? Search { get; init; }

    public Guid? ClientId { get; init; }

    public int? Page { get; init; }

    public int? PageSize { get; init; }

    public PageRequest ToPageRequest() => new() { Page = Page ?? 1, PageSize = PageSize ?? PageRequest.DefaultPageSize, Search = Search };
}

/// <summary>Clients and their contacts (spec §37).</summary>
internal sealed class ClientService(AppDbContext dbContext, IEmployeeDirectory employees, IMasterDataLookup masterData, IOrgStructure org)
{
    private static readonly Dictionary<string, Expression<Func<ClientEntity, object?>>> Sortable = new(StringComparer.OrdinalIgnoreCase)
    {
        ["name"] = client => client.Name,
        ["code"] = client => client.Code,
        ["status"] = client => client.Status,
        ["city"] = client => client.City,
        ["createdDate"] = client => client.CreatedDate,
    };

    public async Task<PagedResult<ClientItem>> ListAsync(ClientListQuery query, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        PageRequest page = query.ToPageRequest();
        IQueryable<ClientEntity> rows = dbContext.Clients.AsNoTracking();

        if (!string.IsNullOrWhiteSpace(page.Search))
        {
            string term = page.Search.Trim();
            rows = rows.Where(client => client.Name.Contains(term) || client.Code.Contains(term) || (client.City != null && client.City.Contains(term)));
        }

        if (query.Status is { } status)
        {
            rows = rows.Where(client => client.Status == status);
        }

        if (!string.IsNullOrWhiteSpace(query.IndustryCode))
        {
            rows = rows.Where(client => client.IndustryCode == query.IndustryCode);
        }

        if (query.AccountManagerEmployeeId is { } manager)
        {
            rows = rows.Where(client => client.AccountManagerEmployeeId == manager);
        }

        if (!string.IsNullOrWhiteSpace(query.GeographyCode))
        {
            rows = rows.Where(client => client.GeographyCode == query.GeographyCode);
        }

        if (query.Billing is { } billing)
        {
            rows = rows.Where(client => client.Billing == billing);
        }

        if (query.BillingCompanyId is { } company)
        {
            rows = rows.Where(client => client.BillingCompanyId == company);
        }

        if (query.PartnerId is { } partner)
        {
            rows = rows.Where(client => client.PartnerId == partner);
        }

        PagedResult<ClientEntity> result = await rows.ApplySort(page.Sort, Sortable, "name").ToPagedResultAsync(page, client => client, cancellationToken);
        return PagedResult.From(await ToItemsAsync(result.Items, cancellationToken), page, result.TotalCount);
    }

    public async Task<ClientDetail> GetAsync(Guid id, CancellationToken cancellationToken)
    {
        ClientEntity client = await FindAsync(id, track: false, cancellationToken);
        List<ClientContact> contacts = await dbContext.ClientContacts.AsNoTracking()
            .Where(contact => contact.ClientId == id)
            .OrderByDescending(contact => contact.IsPrimary)
            .ThenBy(contact => contact.Name)
            .ToListAsync(cancellationToken);

        return new ClientDetail((await ToItemsAsync([client], cancellationToken))[0], [.. contacts.Select(contact => ToContact(contact, client.Name))]);
    }

    public async Task<ClientDetail> CreateAsync(ClientRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        string code = (request.Code ?? string.Empty).Trim().ToUpperInvariant();

        if (await dbContext.Clients.AnyAsync(client => client.Code == code, cancellationToken))
        {
            throw new DomainRuleException("CLIENT_CODE_IN_USE", $"A customer with code '{code}' already exists.");
        }

        ClientProfile profile = await ValidateAsync(request, cancellationToken);
        var client = ClientEntity.Create(code, profile, request.Status ?? ClientStatus.Active);
        if (request.Commercial is { } commercial)
        {
            client.SetCommercial(await ValidateCommercialAsync(commercial, null, cancellationToken));
        }

        dbContext.Clients.Add(client);

        if (request.Contacts is { } contacts)
        {
            await SyncContactsAsync(client.Id, contacts, [], cancellationToken);
        }
        else if (request.PrimaryContact is { } contactBody)
        {
            var contact = ClientContact.Create(client.Id, ToProfile(contactBody));
            contact.MakePrimary();
            dbContext.ClientContacts.Add(contact);
        }

        await dbContext.SaveChangesAsync(cancellationToken);
        return await GetAsync(client.Id, cancellationToken);
    }

    public async Task<ClientDetail> UpdateAsync(Guid id, ClientRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        ClientEntity client = await FindAsync(id, track: true, cancellationToken);
        client.Update(await ValidateAsync(request, cancellationToken));
        if (request.Commercial is { } commercial)
        {
            client.SetCommercial(await ValidateCommercialAsync(commercial, client, cancellationToken));
        }

        if (request.Status is { } status)
        {
            client.SetStatus(status);
        }

        if (request.Contacts is { } contacts)
        {
            List<ClientContact> existing = await dbContext.ClientContacts.Where(contact => contact.ClientId == id).ToListAsync(cancellationToken);
            await SyncContactsAsync(id, contacts, existing, cancellationToken);
        }

        await dbContext.SaveChangesAsync(cancellationToken);
        return await GetAsync(id, cancellationToken);
    }

    /// <summary>
    /// Makes the customer's contacts match the form: rows with an id are updated, rows without one
    /// are added, and contacts left out are removed. The contact marked primary (or else the first)
    /// becomes the primary contact.
    /// </summary>
    private async Task SyncContactsAsync(Guid clientId, IReadOnlyList<ContactBody> bodies, List<ClientContact> existing, CancellationToken cancellationToken)
    {
        foreach (ContactBody body in bodies)
        {
            await CheckCodeAsync(LookupLists.ContactRelationship, body.RelationshipCode, "CLIENT_CONTACT_RELATIONSHIP_INVALID", "contact relationship", cancellationToken);
            await CheckCodeAsync(LookupLists.StakeholderRole, body.StakeholderRoleCode, "CLIENT_CONTACT_ROLE_INVALID", "stakeholder role", cancellationToken);
        }

        HashSet<Guid> kept = [.. bodies.Select(body => body.Id).OfType<Guid>()];
        List<ClientContact> removed = [.. existing.Where(contact => !kept.Contains(contact.Id))];
        foreach (ClientContact contact in existing)
        {
            contact.ClearPrimary();
        }

        // The unique "one primary per customer" index is checked row by row, so clear first.
        if (existing.Count > 0)
        {
            await dbContext.SaveChangesAsync(cancellationToken);
        }

        dbContext.ClientContacts.RemoveRange(removed);

        int primaryIndex = Math.Max(0, bodies.ToList().FindIndex(body => body.IsPrimary == true));
        for (int index = 0; index < bodies.Count; index++)
        {
            ContactBody body = bodies[index];
            ClientContact contact;
            if (body.Id is { } contactId)
            {
                contact = existing.FirstOrDefault(row => row.Id == contactId)
                    ?? throw new NotFoundException(nameof(ClientContact), contactId);
                contact.Update(ToProfile(body));
            }
            else
            {
                contact = ClientContact.Create(clientId, ToProfile(body));
                dbContext.ClientContacts.Add(contact);
            }

            contact.SetActive(body.IsActive ?? true);
            if (index == primaryIndex)
            {
                contact.MakePrimary();
            }
        }
    }

    /// <summary>
    /// Checks the commercial details. Values the customer already has pass even if they have since
    /// been switched off (a deactivated company or partner, a sales lead who left), so the customer
    /// can still be saved; only a new choice must be current.
    /// </summary>
    private async Task<ClientCommercial> ValidateCommercialAsync(CommercialBody body, ClientEntity? current, CancellationToken cancellationToken)
    {
        await CheckCodeAsync(LookupLists.CustomerGeography, body.GeographyCode, "CLIENT_GEOGRAPHY_INVALID", "geography", cancellationToken);
        await CheckCodeAsync(LookupLists.CustomerSubDomain, body.SubDomainCode, "CLIENT_SUBDOMAIN_INVALID", "sub domain", cancellationToken);
        await CheckCodeAsync(LookupLists.LeadSource, body.LeadSourceCode, "CLIENT_LEAD_SOURCE_INVALID", "lead source", cancellationToken);
        await CheckCodeAsync(LookupLists.LeadProcessing, body.LeadProcessingCode, "CLIENT_LEAD_TYPE_INVALID", "lead processing type", cancellationToken);
        await CheckCodeAsync(LookupLists.Currency, body.Currency, "CLIENT_CURRENCY_INVALID", "currency", cancellationToken);

        if (body.Billing == CustomerBilling.Partner && body.PartnerId is { } partnerId && partnerId != current?.PartnerId
            && !await dbContext.Partners.AnyAsync(partner => partner.Id == partnerId && partner.IsActive, cancellationToken))
        {
            throw new DomainRuleException("CLIENT_PARTNER_INVALID", "Choose an active partner to bill through.");
        }

        // Our active companies only, so a company switched off since stays on customers that already use it.
        if (body.BillingCompanyId is { } companyId && companyId != current?.BillingCompanyId
            && !(await org.CompaniesAsync(cancellationToken)).Any(company => company.Id == companyId))
        {
            throw new DomainRuleException("CLIENT_BILLING_COMPANY_INVALID", "Choose one of our companies to bill from.");
        }

        return new ClientCommercial(
            body.GeographyCode, body.SubDomainCode, body.LeadSourceCode, body.LeadProcessingCode, body.CustomerSince, body.NewsletterOptOut,
            body.Billing, body.PartnerId, body.BillingCompanyId, body.Currency, body.PaymentTermDays);
    }

    // ----- Partners -----------------------------------------------------------------------------

    public async Task<IReadOnlyList<PartnerItem>> PartnersAsync(CancellationToken cancellationToken)
    {
        List<Partner> partners = await dbContext.Partners.AsNoTracking().OrderBy(partner => partner.Name).ToListAsync(cancellationToken);
        var counts = await dbContext.Clients.AsNoTracking()
            .Where(client => client.PartnerId != null)
            .GroupBy(client => new { client.PartnerId, Active = client.Status != ClientStatus.Inactive })
            .Select(group => new { group.Key.PartnerId, group.Key.Active, Count = group.Count() })
            .ToListAsync(cancellationToken);
        Dictionary<Guid, string> companies = (await org.CompaniesAsync(cancellationToken)).ToDictionary(company => company.Id, company => company.Name);

        return [.. partners.Select(partner => new PartnerItem(
            partner.Id, partner.Code, partner.Name, partner.BillingCompanyId,
            partner.BillingCompanyId is { } company ? companies.GetValueOrDefault(company) : null,
            partner.Currency, partner.PaymentTermDays, partner.Address, partner.City, partner.State, partner.Country,
            partner.ContactName, partner.ContactEmail, partner.ContactPhone, partner.IsActive,
            counts.Where(row => row.PartnerId == partner.Id && row.Active).Sum(row => row.Count),
            counts.Where(row => row.PartnerId == partner.Id && !row.Active).Sum(row => row.Count)))];
    }

    public async Task<IReadOnlyList<PartnerItem>> SavePartnerAsync(Guid? id, PartnerBody body, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(body);
        string code = (body.Code ?? string.Empty).Trim().ToUpperInvariant();
        await CheckCodeAsync(LookupLists.Currency, body.Currency, "PARTNER_CURRENCY_INVALID", "currency", cancellationToken);
        if (body.BillingCompanyId is { } companyId && !(await org.CompaniesAsync(cancellationToken)).Any(company => company.Id == companyId))
        {
            throw new DomainRuleException("PARTNER_BILLING_COMPANY_INVALID", "Choose one of our companies to bill from.");
        }

        var profile = new PartnerProfile(
            body.Name, body.BillingCompanyId, body.Currency, body.PaymentTermDays, body.Address, body.City, body.State, body.Country,
            body.ContactName, body.ContactEmail, body.ContactPhone);

        Partner partner;
        if (id is { } partnerId)
        {
            partner = await dbContext.Partners.FirstOrDefaultAsync(row => row.Id == partnerId, cancellationToken)
                ?? throw new NotFoundException(nameof(Partner), partnerId);
            if (code.Length > 0 && code != partner.Code && await dbContext.Partners.AnyAsync(row => row.Code == code && row.Id != partnerId, cancellationToken))
            {
                throw new DomainRuleException("PARTNER_CODE_IN_USE", $"Another partner already uses the code '{code}'.");
            }

            partner.Update(profile);
            if (!body.IsActive && partner.IsActive
                && await dbContext.Clients.AnyAsync(client => client.PartnerId == partnerId && client.Status != ClientStatus.Inactive, cancellationToken))
            {
                throw new DomainRuleException("PARTNER_HAS_CUSTOMERS", "Active customers are billed through this partner. Move them to another partner or to Direct first.");
            }

            partner.SetActive(body.IsActive);
        }
        else
        {
            if (await dbContext.Partners.AnyAsync(row => row.Code == code, cancellationToken))
            {
                throw new DomainRuleException("PARTNER_CODE_IN_USE", $"Another partner already uses the code '{code}'.");
            }

            partner = Partner.Create(code, profile);
            partner.SetActive(body.IsActive);
            dbContext.Partners.Add(partner);
        }

        await dbContext.SaveChangesAsync(cancellationToken);
        return await PartnersAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<BillingCompanyItem>> BillingCompaniesAsync(CancellationToken cancellationToken)
        => [.. (await org.CompaniesAsync(cancellationToken)).Select(company => new BillingCompanyItem(company.Id, company.Name))];

    public async Task SetStatusAsync(Guid id, ClientStatus status, CancellationToken cancellationToken)
    {
        ClientEntity client = await FindAsync(id, track: true, cancellationToken);
        client.SetStatus(status);
        await dbContext.SaveChangesAsync(cancellationToken);
    }

    // ----- Contacts -----------------------------------------------------------------------------

    public async Task<PagedResult<ContactItem>> ContactsAsync(ContactListQuery query, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        PageRequest page = query.ToPageRequest();

        var rows = dbContext.ClientContacts.AsNoTracking()
            .Join(dbContext.Clients.AsNoTracking(), contact => contact.ClientId, client => client.Id, (contact, client) => new { contact, ClientName = client.Name });

        if (query.ClientId is { } clientId)
        {
            rows = rows.Where(row => row.contact.ClientId == clientId);
        }

        if (!string.IsNullOrWhiteSpace(page.Search))
        {
            string term = page.Search.Trim();
            rows = rows.Where(row => row.contact.Name.Contains(term)
                || (row.contact.Email != null && row.contact.Email.Contains(term))
                || row.ClientName.Contains(term));
        }

        return await rows
            .OrderBy(row => row.ClientName)
            .ThenByDescending(row => row.contact.IsPrimary)
            .ThenBy(row => row.contact.Name)
            .ToPagedResultAsync(page, row => new ContactItem(
                row.contact.Id, row.contact.ClientId, row.ClientName, row.contact.Name, row.contact.Designation, row.contact.Email,
                row.contact.Phone, row.contact.Department, row.contact.IsPrimary, row.contact.Notes, row.contact.Salutation,
                row.contact.RelationshipCode, row.contact.StakeholderRoleCode, row.contact.LinkedIn, row.contact.IsActive), cancellationToken);
    }

    public async Task<ContactItem> AddContactAsync(Guid clientId, ContactBody body, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(body);
        ClientEntity client = await FindAsync(clientId, track: false, cancellationToken);

        var contact = ClientContact.Create(clientId, ToProfile(body));
        bool hasPrimary = await dbContext.ClientContacts.AnyAsync(row => row.ClientId == clientId && row.IsPrimary, cancellationToken);
        if (body.IsPrimary == true && hasPrimary)
        {
            await ClearPrimaryAsync(clientId, cancellationToken);
        }

        if (body.IsPrimary == true || !hasPrimary)
        {
            contact.MakePrimary();
        }

        dbContext.ClientContacts.Add(contact);
        await dbContext.SaveChangesAsync(cancellationToken);
        return ToContact(contact, client.Name);
    }

    public async Task<ContactItem> UpdateContactAsync(Guid clientId, Guid contactId, ContactBody body, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(body);
        ClientEntity client = await FindAsync(clientId, track: false, cancellationToken);
        ClientContact contact = await FindContactAsync(clientId, contactId, cancellationToken);
        contact.Update(ToProfile(body));

        if (body.IsPrimary == true && !contact.IsPrimary)
        {
            await ClearPrimaryAsync(clientId, cancellationToken);
            contact.MakePrimary();
        }

        await dbContext.SaveChangesAsync(cancellationToken);
        return ToContact(contact, client.Name);
    }

    public async Task RemoveContactAsync(Guid clientId, Guid contactId, CancellationToken cancellationToken)
    {
        ClientContact contact = await FindContactAsync(clientId, contactId, cancellationToken);
        bool wasPrimary = contact.IsPrimary;
        contact.ClearPrimary();
        dbContext.ClientContacts.Remove(contact);
        await dbContext.SaveChangesAsync(cancellationToken);

        if (wasPrimary)
        {
            // The longest-standing remaining contact steps up, so a client with contacts always has a primary.
            ClientContact? next = await dbContext.ClientContacts
                .Where(row => row.ClientId == clientId)
                .OrderBy(row => row.CreatedDate)
                .FirstOrDefaultAsync(cancellationToken);
            if (next is not null)
            {
                next.MakePrimary();
                await dbContext.SaveChangesAsync(cancellationToken);
            }
        }
    }

    // ----- Internals ----------------------------------------------------------------------------

    /// <summary>Clears the current primary in its own save: the filtered unique index allows one at a time.</summary>
    private async Task ClearPrimaryAsync(Guid clientId, CancellationToken cancellationToken)
    {
        List<ClientContact> primaries = await dbContext.ClientContacts.Where(row => row.ClientId == clientId && row.IsPrimary).ToListAsync(cancellationToken);
        foreach (ClientContact primary in primaries)
        {
            primary.ClearPrimary();
        }

        await dbContext.SaveChangesAsync(cancellationToken);
    }

    private async Task<ClientProfile> ValidateAsync(ClientRequest request, CancellationToken cancellationToken)
    {
        // The customer's "domain" is kept in IndustryCode, from the company's customer-domain list.
        await CheckCodeAsync(LookupLists.CustomerDomain, request.IndustryCode, "CLIENT_DOMAIN_INVALID", "customer domain", cancellationToken);
        await CheckCodeAsync(LookupLists.Country, request.CountryCode, "CLIENT_COUNTRY_INVALID", "country", cancellationToken);
        await CheckCodeAsync(LookupLists.State, request.StateCode, "CLIENT_STATE_INVALID", "state", cancellationToken);

        if (request.AccountManagerEmployeeId is { } manager && !await employees.IsActiveAsync(manager, cancellationToken))
        {
            throw new DomainRuleException("CLIENT_ACCOUNT_MANAGER_INVALID", "The account manager must be an active employee.");
        }

        return new ClientProfile(
            request.Name, request.LegalName, request.IndustryCode, request.CountryCode, request.StateCode, request.City, request.Address,
            request.PostalCode, request.Website, request.Email, request.Phone, request.TaxId, request.AccountManagerEmployeeId, request.Notes);
    }

    private async Task CheckCodeAsync(string list, string? code, string errorCode, string label, CancellationToken cancellationToken)
    {
        if (!string.IsNullOrWhiteSpace(code) && !await masterData.IsValidAsync(list, code, cancellationToken))
        {
            throw new DomainRuleException(errorCode, $"'{code}' is not a {label} this organization uses.");
        }
    }

    private static ContactProfile ToProfile(ContactBody body)
        => new(body.Name, body.Designation, body.Email, body.Phone, body.Department, body.Notes, body.Salutation, body.RelationshipCode, body.StakeholderRoleCode, body.LinkedIn);

    private async Task<ClientEntity> FindAsync(Guid id, bool track, CancellationToken cancellationToken)
    {
        IQueryable<ClientEntity> source = track ? dbContext.Clients : dbContext.Clients.AsNoTracking();
        return await source.FirstOrDefaultAsync(client => client.Id == id, cancellationToken) ?? throw new NotFoundException("Client", id);
    }

    private async Task<ClientContact> FindContactAsync(Guid clientId, Guid contactId, CancellationToken cancellationToken)
        => await dbContext.ClientContacts.FirstOrDefaultAsync(contact => contact.Id == contactId && contact.ClientId == clientId, cancellationToken)
            ?? throw new NotFoundException(nameof(ClientContact), contactId);

    private async Task<List<ClientItem>> ToItemsAsync(IReadOnlyList<ClientEntity> clients, CancellationToken cancellationToken)
    {
        List<Guid> ids = [.. clients.Select(client => client.Id)];
        var contacts = await dbContext.ClientContacts.AsNoTracking()
            .Where(contact => ids.Contains(contact.ClientId))
            .Select(contact => new { contact.ClientId, contact.Name, contact.Email, contact.IsPrimary, contact.RelationshipCode, contact.IsActive })
            .ToListAsync(cancellationToken);

        Dictionary<Guid, EmployeeSummary> people = (await employees.GetManyAsync(
                clients.SelectMany(client => new[]
                {
                    client.AccountManagerEmployeeId,
                }).OfType<Guid>().Distinct(), cancellationToken))
            .ToDictionary(person => person.Id);
        IReadOnlyDictionary<string, string> domains = await masterData.GetLabelsAsync(
            LookupLists.CustomerDomain, clients.Select(client => client.IndustryCode).OfType<string>().Distinct(), cancellationToken);
        IReadOnlyDictionary<string, string> geographies = await masterData.GetLabelsAsync(
            LookupLists.CustomerGeography, clients.Select(client => client.GeographyCode).OfType<string>().Distinct(), cancellationToken);
        IReadOnlyDictionary<string, string> subDomains = await masterData.GetLabelsAsync(
            LookupLists.CustomerSubDomain, clients.Select(client => client.SubDomainCode).OfType<string>().Distinct(), cancellationToken);
        List<Guid> partnerIds = [.. clients.Select(client => client.PartnerId).OfType<Guid>().Distinct()];
        Dictionary<Guid, string> partners = partnerIds.Count == 0
            ? []
            : await dbContext.Partners.AsNoTracking().Where(partner => partnerIds.Contains(partner.Id)).ToDictionaryAsync(partner => partner.Id, partner => partner.Name, cancellationToken);
        Dictionary<Guid, string> companies = clients.Any(client => client.BillingCompanyId is not null)
            ? (await org.CompaniesAsync(cancellationToken)).ToDictionary(company => company.Id, company => company.Name)
            : [];

        static string? Label(IReadOnlyDictionary<string, string> labels, string? code) => code is null ? null : labels.GetValueOrDefault(code) ?? code;

        return [.. clients.Select(client =>
        {
            var primary = contacts.FirstOrDefault(contact => contact.ClientId == client.Id && contact.IsPrimary);
            return new ClientItem(
                client.Id, client.Code, client.Name, client.LegalName, client.IndustryCode,
                Label(domains, client.IndustryCode),
                client.CountryCode, client.StateCode, client.City, client.Address, client.PostalCode, client.Website, client.Email, client.Phone,
                client.TaxId, client.AccountManagerEmployeeId,
                client.AccountManagerEmployeeId is { } manager ? people.GetValueOrDefault(manager)?.DisplayName : null,
                client.Status, client.Notes, primary?.Name, primary?.Email,
                contacts.Count(contact => contact.ClientId == client.Id), client.CreatedDate,
                client.GeographyCode, Label(geographies, client.GeographyCode), client.SubDomainCode, Label(subDomains, client.SubDomainCode),
                client.LeadSourceCode, client.LeadProcessingCode, client.CustomerSince, client.NewsletterOptOut, client.Billing,
                client.PartnerId, client.PartnerId is { } partner ? partners.GetValueOrDefault(partner) : null,
                client.BillingCompanyId, client.BillingCompanyId is { } company ? companies.GetValueOrDefault(company) : null,
                client.Currency, client.PaymentTermDays,
                contacts.Any(contact => contact.ClientId == client.Id && contact.IsActive && contact.RelationshipCode == "DELIVERY_SPOC"));
        })];
    }

    private static ContactItem ToContact(ClientContact contact, string? clientName)
        => new(contact.Id, contact.ClientId, clientName, contact.Name, contact.Designation, contact.Email, contact.Phone, contact.Department, contact.IsPrimary, contact.Notes,
            contact.Salutation, contact.RelationshipCode, contact.StakeholderRoleCode, contact.LinkedIn, contact.IsActive);
}

/// <summary>Client lookups for contracts and projects.</summary>
internal sealed class ClientDirectory(AppDbContext dbContext) : IClientDirectory
{
    public async Task<ClientSummary?> GetAsync(Guid clientId, CancellationToken cancellationToken = default)
        => (await GetManyAsync([clientId], cancellationToken)).GetValueOrDefault(clientId);

    public async Task<IReadOnlyDictionary<Guid, ClientSummary>> GetManyAsync(IEnumerable<Guid> clientIds, CancellationToken cancellationToken = default)
    {
        List<Guid> ids = [.. clientIds.Distinct()];
        if (ids.Count == 0)
        {
            return new Dictionary<Guid, ClientSummary>();
        }

        return await dbContext.Clients.AsNoTracking()
            .Where(client => ids.Contains(client.Id))
            .Select(client => new ClientSummary(client.Id, client.Code, client.Name, client.Status != ClientStatus.Inactive, client.AccountManagerEmployeeId))
            .ToDictionaryAsync(client => client.Id, cancellationToken);
    }

    public async Task<IReadOnlyList<ClientSummary>> ListActiveAsync(CancellationToken cancellationToken = default)
        => await dbContext.Clients.AsNoTracking()
            .Where(client => client.Status != ClientStatus.Inactive)
            .OrderBy(client => client.Name)
            .Select(client => new ClientSummary(client.Id, client.Code, client.Name, true, client.AccountManagerEmployeeId))
            .ToListAsync(cancellationToken);
}
