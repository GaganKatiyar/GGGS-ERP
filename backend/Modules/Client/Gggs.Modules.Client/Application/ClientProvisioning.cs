using Gggs.Data;
using Gggs.Modules.Client.Contracts;
using Gggs.Modules.Client.Domain;
using Gggs.Modules.Client.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace Gggs.Modules.Client.Application;

/// <summary>
/// Customers created or topped up by an approved sales booking. Goes through <see cref="ClientService"/>
/// so the same validation applies as on the customer form.
/// </summary>
internal sealed class ClientProvisioning(ClientService clients, AppDbContext dbContext) : ICustomerProvisioning
{
    public async Task<Guid> CreateAsync(NewCustomer customer, IReadOnlyList<NewCustomerContact> contacts, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(customer);
        ArgumentNullException.ThrowIfNull(contacts);
        ClientDetail detail = await clients.CreateAsync(ToRequest(customer, existing: null, contacts), cancellationToken);
        return detail.Client.Id;
    }

    public async Task AddContactsAsync(Guid clientId, IReadOnlyList<NewCustomerContact> contacts, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(contacts);
        var existing = await dbContext.ClientContacts.AsNoTracking()
            .Where(contact => contact.ClientId == clientId)
            .Select(contact => new { contact.Name, contact.Email })
            .ToListAsync(cancellationToken);

        foreach (NewCustomerContact contact in contacts)
        {
            bool known = existing.Any(row => contact.Email is { Length: > 0 } email
                ? string.Equals(row.Email, email, StringComparison.OrdinalIgnoreCase)
                : string.Equals(row.Name, contact.Name, StringComparison.OrdinalIgnoreCase));
            if (!known)
            {
                await clients.AddContactAsync(clientId, ToContact(contact) with { IsPrimary = false }, cancellationToken);
            }
        }
    }

    public async Task UpdateProfileAsync(Guid clientId, NewCustomer customer, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(customer);
        ClientDetail current = await clients.GetAsync(clientId, cancellationToken);
        await clients.UpdateAsync(clientId, ToRequest(customer, current.Client, contacts: null), cancellationToken);
    }

    public async Task<CustomerProfileView?> GetProfileAsync(Guid clientId, CancellationToken cancellationToken = default)
    {
        if (!await dbContext.Clients.AnyAsync(client => client.Id == clientId, cancellationToken))
        {
            return null;
        }

        ClientItem c = (await clients.GetAsync(clientId, cancellationToken)).Client;
        return new CustomerProfileView(
            c.Id, c.Code, c.Name, c.Website, c.GeographyCode, c.IndustryCode, c.SubDomainCode, c.LeadSourceCode, c.LeadProcessingCode,
            c.Address, c.City, c.StateCode, c.PostalCode, c.CountryCode, c.Phone, c.CustomerSince, c.AccountManagerEmployeeId,
            c.BillingCompanyId, c.PartnerId, c.Currency, c.PaymentTermDays);
    }

    public Task<bool> CodeInUseAsync(string code, CancellationToken cancellationToken = default)
    {
        string normalized = (code ?? string.Empty).Trim().ToUpperInvariant();
        return dbContext.Clients.AnyAsync(client => client.Code == normalized, cancellationToken);
    }

    public async Task<IReadOnlyList<PartnerOption>> PartnersAsync(CancellationToken cancellationToken = default)
        => [.. (await clients.PartnersAsync(cancellationToken))
            .OrderByDescending(partner => partner.IsActive).ThenBy(partner => partner.Name)
            .Select(partner => new PartnerOption(partner.Id, partner.Code, partner.Name, partner.Currency, partner.PaymentTermDays, partner.BillingCompanyId, partner.IsActive))];

    /// <summary>The booking's customer as a customer-form request; fields a booking does not carry keep their current values.</summary>
    private static ClientRequest ToRequest(NewCustomer c, ClientItem? existing, IReadOnlyList<NewCustomerContact>? contacts)
        => new(
            existing?.Code ?? c.Code,
            c.Name,
            existing?.LegalName,
            c.DomainCode,
            c.CountryCode,
            c.StateCode,
            c.City,
            c.Address,
            c.PostalCode,
            c.Website,
            existing?.Email,
            c.Phone,
            existing?.TaxId,
            c.AccountManagerEmployeeId ?? existing?.AccountManagerEmployeeId,
            existing?.Notes,
            existing?.Status ?? ClientStatus.Active,
            PrimaryContact: null,
            new CommercialBody(
                c.GeographyCode, c.SubDomainCode, c.LeadSourceCode, c.LeadProcessingCode, c.CustomerSince, c.NewsletterOptOut,
                c.PartnerId is null ? CustomerBilling.Direct : CustomerBilling.Partner, c.PartnerId, c.BillingCompanyId, c.Currency, c.PaymentTermDays),
            contacts is null ? null : [.. contacts.Select((contact, index) => ToContact(contact) with { IsPrimary = contact.IsPrimary || (index == 0 && !contacts.Any(one => one.IsPrimary)) })]);

    private static ContactBody ToContact(NewCustomerContact contact)
        => new(contact.Name, contact.JobTitle, contact.Email, null, null, null, contact.IsPrimary, null, contact.Salutation, contact.RelationshipCode, contact.StakeholderRoleCode);
}
