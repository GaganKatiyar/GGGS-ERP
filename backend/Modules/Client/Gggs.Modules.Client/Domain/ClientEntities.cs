using Gggs.BuildingBlocks.Domain.Abstractions;
using Gggs.BuildingBlocks.Domain.Exceptions;
using Gggs.BuildingBlocks.Domain.Primitives;

namespace Gggs.Modules.Client.Domain;

public enum ClientStatus
{
    /// <summary>Being pursued: contracts can be drafted, nothing is signed yet.</summary>
    Prospect = 1,
    Active = 2,

    /// <summary>No longer a client. Kept for history; takes no new contracts or projects.</summary>
    Inactive = 3,
}

/// <summary>Everything about a client that its editors set, in one value so create and update agree.</summary>
/// <summary>How a customer is invoiced: directly, or through a partner who is billed instead (B2B).</summary>
public enum CustomerBilling
{
    Direct = 1,
    Partner = 2,
}

/// <summary>
/// The commercial side of a customer: where it sits, how it came in, and who bills it on what terms.
/// </summary>
public sealed record ClientCommercial(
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

public sealed record ClientProfile(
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
    string? Notes);

/// <summary>A client (spec §37): who the company does work for.</summary>
public sealed class Client : AuditedAggregateRoot
{
    private Client()
    {
        Code = null!;
        Name = null!;
    }

    public string Code { get; private set; }

    public string Name { get; private set; }

    public string? LegalName { get; private set; }

    public string? IndustryCode { get; private set; }

    public string? CountryCode { get; private set; }

    public string? StateCode { get; private set; }

    public string? City { get; private set; }

    public string? Address { get; private set; }

    public string? PostalCode { get; private set; }

    public string? Website { get; private set; }

    public string? Email { get; private set; }

    public string? Phone { get; private set; }

    /// <summary>GSTIN, VAT or similar registration number, as invoices will need it.</summary>
    public string? TaxId { get; private set; }

    public Guid? AccountManagerEmployeeId { get; private set; }

    public ClientStatus Status { get; private set; }

    public string? Notes { get; private set; }

    public string? GeographyCode { get; private set; }

    public string? SubDomainCode { get; private set; }

    public string? LeadSourceCode { get; private set; }

    public string? LeadProcessingCode { get; private set; }

    public DateOnly? CustomerSince { get; private set; }

    public bool NewsletterOptOut { get; private set; }

    public CustomerBilling Billing { get; private set; } = CustomerBilling.Direct;

    /// <summary>The partner invoiced instead of the customer; set only for <see cref="CustomerBilling.Partner"/>.</summary>
    public Guid? PartnerId { get; private set; }

    /// <summary>Our company (legal entity) that raises the invoices.</summary>
    public Guid? BillingCompanyId { get; private set; }

    public string? Currency { get; private set; }

    public int? PaymentTermDays { get; private set; }

    public bool CanTakeWork => Status != ClientStatus.Inactive;

    public static Client Create(string code, ClientProfile profile, ClientStatus status)
    {
        var client = new Client { Code = Guard.MaxLength(Guard.NotNullOrWhiteSpace(code).Trim().ToUpperInvariant(), 32) };
        client.Update(profile);
        client.SetStatus(status);
        return client;
    }

    public void Update(ClientProfile profile)
    {
        ArgumentNullException.ThrowIfNull(profile);

        Name = Guard.MaxLength(Guard.NotNullOrWhiteSpace(profile.Name).Trim(), 200);
        LegalName = Clean(profile.LegalName, 200);
        IndustryCode = Clean(profile.IndustryCode, 64);
        CountryCode = Clean(profile.CountryCode, 64);
        StateCode = Clean(profile.StateCode, 64);
        City = Clean(profile.City, 100);
        Address = Clean(profile.Address, 500);
        PostalCode = Clean(profile.PostalCode, 20);
        Website = Clean(profile.Website, 200);
        Email = Clean(profile.Email, 256);
        Phone = Clean(profile.Phone, 32);
        TaxId = Clean(profile.TaxId, 32);
        AccountManagerEmployeeId = profile.AccountManagerEmployeeId;
        Notes = Clean(profile.Notes, 2000);

        if (Email is not null && !Email.Contains('@', StringComparison.Ordinal))
        {
            throw new DomainRuleException("CLIENT_EMAIL_INVALID", "The customer email address is not valid.");
        }
    }

    public void SetCommercial(ClientCommercial commercial)
    {
        ArgumentNullException.ThrowIfNull(commercial);

        if (!Enum.IsDefined(commercial.Billing))
        {
            throw new DomainRuleException("CLIENT_BILLING", "Choose Direct or B2B billing.");
        }

        if (commercial.Billing == CustomerBilling.Partner && commercial.PartnerId is null)
        {
            throw new DomainRuleException("CLIENT_PARTNER_REQUIRED", "A B2B customer is billed through a partner. Choose the partner.");
        }

        if (commercial.PaymentTermDays is < 0 or > 365)
        {
            throw new DomainRuleException("CLIENT_PAYMENT_TERMS", "Payment terms must be between 0 and 365 days.");
        }

        GeographyCode = Clean(commercial.GeographyCode, 64);
        SubDomainCode = Clean(commercial.SubDomainCode, 64);
        LeadSourceCode = Clean(commercial.LeadSourceCode, 64);
        LeadProcessingCode = Clean(commercial.LeadProcessingCode, 64);
        CustomerSince = commercial.CustomerSince;
        NewsletterOptOut = commercial.NewsletterOptOut;
        Billing = commercial.Billing;
        PartnerId = commercial.Billing == CustomerBilling.Partner ? commercial.PartnerId : null;
        BillingCompanyId = commercial.BillingCompanyId;
        Currency = Clean(commercial.Currency, 3)?.ToUpperInvariant();
        PaymentTermDays = commercial.PaymentTermDays;
    }

    public void SetStatus(ClientStatus status)
        => Status = Enum.IsDefined(status) ? status : throw new DomainRuleException("CLIENT_STATUS", "Unknown customer status.");

    internal static string? Clean(string? value, int maxLength)
        => string.IsNullOrWhiteSpace(value) ? null : Guard.MaxLength(value.Trim(), maxLength);
}

public sealed record ContactProfile(
    string Name,
    string? Designation,
    string? Email,
    string? Phone,
    string? Department,
    string? Notes,
    string? Salutation = null,
    string? RelationshipCode = null,
    string? StakeholderRoleCode = null,
    string? LinkedIn = null);

/// <summary>A person at a client (spec §37). At most one per client is the primary contact.</summary>
public sealed class ClientContact : AuditedAggregateRoot
{
    private ClientContact()
    {
        Name = null!;
    }

    public Guid ClientId { get; private set; }

    public string Name { get; private set; }

    public string? Designation { get; private set; }

    public string? Email { get; private set; }

    public string? Phone { get; private set; }

    public string? Department { get; private set; }

    public bool IsPrimary { get; private set; }

    public string? Notes { get; private set; }

    /// <summary>Mr., Ms. or Dr.</summary>
    public string? Salutation { get; private set; }

    /// <summary>What this person is to us: Delivery SPOC, Accounting SPOC and so on.</summary>
    public string? RelationshipCode { get; private set; }

    public string? StakeholderRoleCode { get; private set; }

    public string? LinkedIn { get; private set; }

    public static ClientContact Create(Guid clientId, ContactProfile profile)
    {
        var contact = new ClientContact { ClientId = Guard.NotEmpty(clientId) };
        contact.Update(profile);
        return contact;
    }

    public void Update(ContactProfile profile)
    {
        ArgumentNullException.ThrowIfNull(profile);

        Name = Guard.MaxLength(Guard.NotNullOrWhiteSpace(profile.Name).Trim(), 200);
        Designation = Client.Clean(profile.Designation, 100);
        Email = Client.Clean(profile.Email, 256);
        Phone = Client.Clean(profile.Phone, 32);
        Department = Client.Clean(profile.Department, 100);
        Notes = Client.Clean(profile.Notes, 1000);
        Salutation = Client.Clean(profile.Salutation, 10);
        RelationshipCode = Client.Clean(profile.RelationshipCode, 64);
        StakeholderRoleCode = Client.Clean(profile.StakeholderRoleCode, 64);
        LinkedIn = Client.Clean(profile.LinkedIn, 300);

        if (Email is not null && !Email.Contains('@', StringComparison.Ordinal))
        {
            throw new DomainRuleException("CLIENT_CONTACT_EMAIL_INVALID", "The contact's email address is not valid.");
        }
    }

    public void MakePrimary() => IsPrimary = true;

    public void ClearPrimary() => IsPrimary = false;

    public void SetActive(bool active) => IsActive = active;
}

public sealed record PartnerProfile(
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
    string? ContactPhone);

/// <summary>
/// A partner we invoice instead of the end customer (B2B): the partner resells our work, so the
/// customer's invoices go to it, in its currency and on its payment terms.
/// </summary>
public sealed class Partner : AuditedAggregateRoot
{
    private Partner()
    {
        Code = null!;
        Name = null!;
        Currency = null!;
    }

    public string Code { get; private set; }

    public string Name { get; private set; }

    public Guid? BillingCompanyId { get; private set; }

    public string Currency { get; private set; }

    public int PaymentTermDays { get; private set; }

    public string? Address { get; private set; }

    public string? City { get; private set; }

    public string? State { get; private set; }

    public string? Country { get; private set; }

    public string? ContactName { get; private set; }

    public string? ContactEmail { get; private set; }

    public string? ContactPhone { get; private set; }

    public static Partner Create(string code, PartnerProfile profile)
    {
        var partner = new Partner { Code = Guard.MaxLength(Guard.NotNullOrWhiteSpace(code).Trim().ToUpperInvariant(), 32) };
        partner.Update(profile);
        return partner;
    }

    public void Update(PartnerProfile profile)
    {
        ArgumentNullException.ThrowIfNull(profile);

        if (profile.PaymentTermDays is < 0 or > 365)
        {
            throw new DomainRuleException("PARTNER_PAYMENT_TERMS", "Payment terms must be between 0 and 365 days.");
        }

        Name = Guard.MaxLength(Guard.NotNullOrWhiteSpace(profile.Name).Trim(), 200);
        BillingCompanyId = profile.BillingCompanyId;
        Currency = Guard.MaxLength(Guard.NotNullOrWhiteSpace(profile.Currency).Trim().ToUpperInvariant(), 3);
        PaymentTermDays = profile.PaymentTermDays;
        Address = Client.Clean(profile.Address, 500);
        City = Client.Clean(profile.City, 100);
        State = Client.Clean(profile.State, 100);
        Country = Client.Clean(profile.Country, 100);
        ContactName = Client.Clean(profile.ContactName, 200);
        ContactEmail = Client.Clean(profile.ContactEmail, 256);
        ContactPhone = Client.Clean(profile.ContactPhone, 32);

        if (ContactEmail is not null && !ContactEmail.Contains('@', StringComparison.Ordinal))
        {
            throw new DomainRuleException("PARTNER_EMAIL_INVALID", "The partner contact's email address is not valid.");
        }
    }

    public void SetActive(bool active) => IsActive = active;
}
