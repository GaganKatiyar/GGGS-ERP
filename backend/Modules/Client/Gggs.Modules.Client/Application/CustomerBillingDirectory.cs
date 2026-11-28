using Gggs.Data;
using Gggs.Modules.Client.Contracts;
using Gggs.Modules.Client.Domain;
using Gggs.Modules.Client.Infrastructure;
using Microsoft.EntityFrameworkCore;
using ClientEntity = Gggs.Modules.Client.Domain.Client;

namespace Gggs.Modules.Client.Application;

/// <summary>
/// The customer's billing details for an invoice. A customer billed through a partner is invoiced to the partner,
/// at the partner's address; its contact comes first in the list, then the customer's own contacts with an email.
/// </summary>
internal sealed class CustomerBillingDirectory(AppDbContext dbContext) : ICustomerBilling
{
    public async Task<CustomerBillingParty?> BillingPartyAsync(Guid clientId, CancellationToken cancellationToken = default)
    {
        ClientEntity? client = await dbContext.Clients.AsNoTracking().FirstOrDefaultAsync(row => row.Id == clientId, cancellationToken);
        if (client is null)
        {
            return null;
        }

        List<CustomerBillingContact> contacts = await dbContext.ClientContacts.AsNoTracking()
            .Where(contact => contact.ClientId == clientId && contact.Email != null && contact.Email != string.Empty)
            .OrderByDescending(contact => contact.IsPrimary).ThenBy(contact => contact.Name)
            .Select(contact => new CustomerBillingContact(contact.Name, contact.Email!, contact.Designation, contact.StakeholderRoleCode, contact.IsPrimary))
            .ToListAsync(cancellationToken);

        Partner? partner = client.Billing == CustomerBilling.Partner && client.PartnerId is { } partnerId
            ? await dbContext.Partners.AsNoTracking().FirstOrDefaultAsync(row => row.Id == partnerId, cancellationToken)
            : null;
        if (partner is not null)
        {
            if (!string.IsNullOrWhiteSpace(partner.ContactEmail))
            {
                contacts.Insert(0, new CustomerBillingContact(partner.ContactName ?? partner.Name, partner.ContactEmail, $"{partner.Name} (partner)", null, true));
            }

            return new CustomerBillingParty(
                client.Id, client.Name, partner.Name, true, partner.Address, partner.City, partner.State, null, partner.Country, null,
                partner.ContactEmail, partner.Currency, partner.PaymentTermDays, partner.BillingCompanyId ?? client.BillingCompanyId, client.AccountManagerEmployeeId, contacts);
        }

        return new CustomerBillingParty(
            client.Id, client.Name, string.IsNullOrWhiteSpace(client.LegalName) ? client.Name : client.LegalName, false, client.Address, client.City, client.StateCode,
            client.PostalCode, client.CountryCode, client.TaxId, client.Email, client.Currency, client.PaymentTermDays, client.BillingCompanyId, client.AccountManagerEmployeeId, contacts);
    }
}
