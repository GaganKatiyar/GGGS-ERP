namespace Gggs.Modules.MasterData.Contracts;

/// <summary>
/// The lookup lists every module validates against, by code.
/// <para>
/// Stable names, because other modules store these codes in their own rows (an employee's
/// employment type, a client's country). Add freely; never rename.
/// </para>
/// </summary>
public static class LookupLists
{
    public const string Country = "country";
    public const string State = "state";
    public const string Currency = "currency";
    public const string EmploymentType = "employment-type";
    public const string WorkMode = "work-mode";
    public const string Gender = "gender";
    public const string MaritalStatus = "marital-status";
    public const string BloodGroup = "blood-group";
    public const string Relationship = "relationship";
    public const string ExitReason = "exit-reason";
    public const string JobFamily = "job-family";
    public const string Industry = "industry";

    // Customers
    public const string CustomerGeography = "customer-geography";
    public const string CustomerDomain = "customer-domain";
    public const string CustomerSubDomain = "customer-subdomain";
    public const string LeadSource = "lead-source";
    public const string LeadProcessing = "lead-processing";
    public const string ContactRelationship = "contact-relationship";
    public const string StakeholderRole = "stakeholder-role";

    // Projects
    public const string TechStack = "tech-stack";
    public const string SubTechStack = "sub-tech-stack";
    public const string ProjectOffering = "project-offering";
    public const string ProjectServiceType = "project-service-type";
    public const string ProductAlignment = "product-alignment";
    public const string ProjectCategory = "project-category";

    // Sales bookings
    public const string BookingType = "booking-type";
    public const string DeliveryLocation = "delivery-location";
    public const string BookingDocumentType = "booking-document-type";
}

/// <summary>
/// In-process lookup validation for other modules (ADR-12): "is this a code the organisation uses?"
/// without reading another module's tables.
/// </summary>
public interface IMasterDataLookup
{
    /// <summary>True when <paramref name="code"/> is an active value of <paramref name="listCode"/> for the organisation.</summary>
    Task<bool> IsValidAsync(string listCode, string code, CancellationToken cancellationToken = default);

    /// <summary>Labels for the given codes; codes the organisation does not use are left out.</summary>
    Task<IReadOnlyDictionary<string, string>> GetLabelsAsync(
        string listCode,
        IEnumerable<string> codes,
        CancellationToken cancellationToken = default);

    /// <summary>Every active value of the list, in the organisation's display order: what a screen offers to choose from.</summary>
    Task<IReadOnlyList<LookupOption>> ValuesAsync(string listCode, CancellationToken cancellationToken = default);
}

/// <summary>One choosable value of a lookup list.</summary>
public sealed record LookupOption(string Code, string Label);

/// <summary>An amount converted with a month's rate: the result, the rate used and the month it came from.</summary>
public sealed record CurrencyConversion(decimal Amount, decimal Rate, DateOnly RateMonth);

/// <summary>
/// The organisation's monthly exchange rates. A conversion uses the rate of the month the date
/// falls in, or the latest earlier month that has one; a pair entered one way also converts the
/// other way (at 1 / rate).
/// </summary>
public interface ICurrencyRates
{
    /// <summary>The converted amount, or null when no rate exists on or before that month.</summary>
    Task<CurrencyConversion?> ConvertAsync(decimal amount, string fromCurrency, string toCurrency, DateOnly onDate, CancellationToken cancellationToken = default);
}
