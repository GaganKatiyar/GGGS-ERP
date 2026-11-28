namespace Gggs.Modules.Client.Contracts;

/// <summary>What other modules need to know about a client, without reading its tables.</summary>
public sealed record ClientSummary(Guid Id, string Code, string Name, bool CanTakeWork, Guid? AccountManagerEmployeeId);

/// <summary>Client lookups for contracts and projects (ADR-12).</summary>
public interface IClientDirectory
{
    Task<ClientSummary?> GetAsync(Guid clientId, CancellationToken cancellationToken = default);

    Task<IReadOnlyDictionary<Guid, ClientSummary>> GetManyAsync(IEnumerable<Guid> clientIds, CancellationToken cancellationToken = default);

    /// <summary>Clients that can still take work, by name, for pickers in other modules.</summary>
    Task<IReadOnlyList<ClientSummary>> ListActiveAsync(CancellationToken cancellationToken = default);
}

/// <summary>A customer to create from an approved sales booking. Codes are master-data codes.</summary>
public sealed record NewCustomer(
    string Code,
    string Name,
    string? Website,
    string? GeographyCode,
    string? DomainCode,
    string? SubDomainCode,
    string? LeadSourceCode,
    string? LeadProcessingCode,
    string? Address,
    string? City,
    string? StateCode,
    string? PostalCode,
    string? CountryCode,
    string? Phone,
    bool NewsletterOptOut,
    DateOnly? CustomerSince,
    Guid? AccountManagerEmployeeId,
    Guid? BillingCompanyId,
    Guid? PartnerId,
    string? Currency,
    int? PaymentTermDays);

/// <summary>A person at the customer, as a booking records them.</summary>
public sealed record NewCustomerContact(
    string? Salutation,
    string Name,
    string? JobTitle,
    string? Email,
    string? RelationshipCode,
    string? StakeholderRoleCode,
    bool IsPrimary);

/// <summary>What a booking shows of an existing customer (read-only), and its billing defaults.</summary>
public sealed record CustomerProfileView(
    Guid Id,
    string Code,
    string Name,
    string? Website,
    string? GeographyCode,
    string? DomainCode,
    string? SubDomainCode,
    string? LeadSourceCode,
    string? LeadProcessingCode,
    string? Address,
    string? City,
    string? StateCode,
    string? PostalCode,
    string? CountryCode,
    string? Phone,
    DateOnly? CustomerSince,
    Guid? AccountManagerEmployeeId,
    Guid? BillingCompanyId,
    Guid? PartnerId,
    string? Currency,
    int? PaymentTermDays);

/// <summary>
/// Creating and topping up customers from another module (the sales booking approval). Runs inside
/// the caller's transaction; validates codes and people the same way the customer form does.
/// </summary>
public interface ICustomerProvisioning
{
    Task<Guid> CreateAsync(NewCustomer customer, IReadOnlyList<NewCustomerContact> contacts, CancellationToken cancellationToken = default);

    /// <summary>Adds the contacts the customer does not have yet (matched by email, else by name).</summary>
    Task AddContactsAsync(Guid clientId, IReadOnlyList<NewCustomerContact> contacts, CancellationToken cancellationToken = default);

    /// <summary>Corrects an existing customer's profile when the approver edited it on review.</summary>
    Task UpdateProfileAsync(Guid clientId, NewCustomer customer, CancellationToken cancellationToken = default);

    Task<CustomerProfileView?> GetProfileAsync(Guid clientId, CancellationToken cancellationToken = default);

    Task<bool> CodeInUseAsync(string code, CancellationToken cancellationToken = default);

    /// <summary>Partners a contract can be signed with (B2B), active ones first.</summary>
    Task<IReadOnlyList<PartnerOption>> PartnersAsync(CancellationToken cancellationToken = default);
}

/// <summary>Someone at the customer who can receive an invoice.</summary>
public sealed record CustomerBillingContact(string Name, string Email, string? Designation, string? StakeholderRoleCode, bool IsPrimary);

/// <summary>
/// Who an invoice is addressed to: the customer, or the partner billed in its place, with the address, tax number
/// and payment terms the invoice needs, and the contacts it can be sent to.
/// </summary>
public sealed record CustomerBillingParty(
    Guid ClientId,
    string CustomerName,
    string BillToName,
    bool BilledThroughPartner,
    string? Address,
    string? City,
    string? State,
    string? PostalCode,
    string? Country,
    string? TaxId,
    string? Email,
    string? Currency,
    int? PaymentTermDays,
    Guid? BillingCompanyId,
    Guid? AccountManagerEmployeeId,
    IReadOnlyList<CustomerBillingContact> Contacts);

/// <summary>Billing details of customers, for invoicing in project financials.</summary>
public interface ICustomerBilling
{
    Task<CustomerBillingParty?> BillingPartyAsync(Guid clientId, CancellationToken cancellationToken = default);
}

/// <summary>A partner billed instead of the customer, with its billing defaults.</summary>
public sealed record PartnerOption(Guid Id, string Code, string Name, string Currency, int PaymentTermDays, Guid? BillingCompanyId, bool IsActive);
