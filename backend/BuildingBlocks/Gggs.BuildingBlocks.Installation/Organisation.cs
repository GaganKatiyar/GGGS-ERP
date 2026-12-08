namespace Gggs.BuildingBlocks.Installation;

/*
 * One installation, one customer.
 *
 * Every customer has its own site, worker and database, so there is exactly one organisation per
 * process: nothing is filtered by organisation and nothing needs to know which one it is serving.
 * What an installation does need is its customer's profile (name, time zone, currency) and licence
 * (status, modules, seats). Both are kept by GGGS in the platform console's register (the GGGSPlatform database)
 * and read here by the customer code in the installation's settings.
 */

/// <summary>The customer's standing in the register, as the platform console records it.</summary>
public enum CustomerStatus
{
    /// <summary>Created in the register; the installation is being set up.</summary>
    Provisioning = 1,

    Active = 2,

    /// <summary>Billing lapsed or the customer asked us to pause. Data intact, nobody can sign in.</summary>
    Suspended = 3,

    /// <summary>Leaving: still open while their export is prepared and the grace period runs.</summary>
    Offboarding = 4,

    /// <summary>Exported and grace period over; the installation is to be taken down.</summary>
    Archived = 5,

    /// <summary>Data destroyed. The register keeps the row so the code is never reused.</summary>
    Purged = 6,
}

/// <summary>The organisation this installation serves: its profile and its licence.</summary>
public sealed record OrganisationInfo
{
    /// <summary>The customer's id in the register (the GGGSPlatform database), used when reporting back to it.</summary>
    public required Guid CustomerId { get; init; }

    /// <summary>The customer code, for example <c>gggs</c>: the installation's key into the register.</summary>
    public required string Code { get; init; }

    public required string Name { get; init; }

    public required CustomerStatus Status { get; init; }

    public required string CountryCode { get; init; }

    /// <summary>IANA time zone, for example <c>Asia/Kolkata</c>.</summary>
    public required string DefaultTimeZone { get; init; }

    public required string DefaultCurrency { get; init; }

    public required string DefaultLocale { get; init; }

    /// <summary>
    /// Feature codes the licence enables (plan plus overrides). A list rather than a set, because
    /// this record is cached and serialized, and a set's comparer does not survive the round trip.
    /// </summary>
    public IReadOnlyList<string> EnabledFeatures { get; init; } = [];

    /// <summary>The licensed number of employees, when the plan has a limit.</summary>
    public int? SeatLimit { get; init; }

    /// <summary>Whether people may use the installation. Offboarding stays open until the grace period ends.</summary>
    public bool IsOperational => Status is CustomerStatus.Active or CustomerStatus.Offboarding;

    /// <summary>Case-insensitive by explicit comparison, for the reason given on <see cref="EnabledFeatures"/>.</summary>
    public bool HasFeature(string featureCode)
        => EnabledFeatures.Contains(featureCode, StringComparer.OrdinalIgnoreCase);
}

/// <summary>The installation's organisation, read from the register and cached.</summary>
public interface IOrganisation
{
    /// <summary>
    /// The current profile and licence. Served from cache; when the register cannot be reached, the
    /// last copy read is used, so an outage at GGGS never stops a customer's site.
    /// </summary>
    Task<OrganisationInfo> GetAsync(CancellationToken cancellationToken = default);

    /// <summary>Drops the cached copy, so the next read goes to the register.</summary>
    Task InvalidateAsync(CancellationToken cancellationToken = default);
}

/// <summary>What an installation is told about itself in its settings (<c>Gggs:Installation</c>).</summary>
public sealed class InstallationOptions
{
    public const string SectionName = "Gggs:Installation";

    /// <summary>The customer's code in the platform console's register, for example <c>gggs</c>.</summary>
    public string CustomerCode { get; set; } = string.Empty;

    /// <summary>The address people use to reach this installation, for links in emails, for example <c>https://gggs.example.com</c>.</summary>
    public string PublicUrl { get; set; } = string.Empty;
}
