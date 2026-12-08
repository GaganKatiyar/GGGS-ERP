using System.Data;
using System.Text.Json;
using Dapper;
using Gggs.BuildingBlocks.Caching;
using Gggs.BuildingBlocks.Installation;
using Gggs.BuildingBlocks.Persistence;
using Gggs.Modules.Platform.Domain.Subscriptions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Gggs.Modules.Platform.Infrastructure;

/// <summary>
/// The organisation's profile and licence as last read from the register: one row in the
/// installation's own database, so the site keeps working while the register cannot be reached.
/// </summary>
public sealed class LicenceCopy
{
    public const int SingleRowId = 1;

    public int Id { get; set; } = SingleRowId;

    public string CustomerCode { get; set; } = string.Empty;

    /// <summary>The <see cref="OrganisationInfo"/>, serialized.</summary>
    public string Json { get; set; } = string.Empty;

    public DateTime ReadDate { get; set; }
}

/// <summary>
/// Reads this installation's customer from the platform console's register (the GGGSPlatform database), by the
/// customer code in its settings.
/// <para>
/// Every signed-in request checks the licence, so the result is cached for five minutes: a suspension
/// or a module switched off in the console takes effect here within that time, with no message
/// between the two applications. Each successful read is also written to <see cref="LicenceCopy"/>;
/// when the register cannot be reached, that copy is used instead, so an outage at GGGS never stops a
/// customer's site.
/// </para>
/// </summary>
public sealed class RegisterOrganisation(
    PlatformCatalogDbContext catalog,
    IGggsConnectionFactory connections,
    IGggsCache cache,
    IOptions<InstallationOptions> options,
    TimeProvider timeProvider,
    ILogger<RegisterOrganisation> logger) : IOrganisation
{
    private static readonly TimeSpan CacheDuration = TimeSpan.FromMinutes(5);
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private OrganisationInfo? _current;

    public async Task<OrganisationInfo> GetAsync(CancellationToken cancellationToken = default)
        => _current ??= await cache.GetOrCreateAsync(
            CacheAreas.Organisation,
            "current",
            async token => await LoadAsync(token),
            CacheDuration,
            cancellationToken);

    public async Task InvalidateAsync(CancellationToken cancellationToken = default)
    {
        _current = null;
        await cache.RemoveAreaAsync(CacheAreas.Organisation, cancellationToken);
    }

    private async Task<OrganisationInfo> LoadAsync(CancellationToken cancellationToken)
    {
        string code = options.Value.CustomerCode.Trim().ToLowerInvariant();

        OrganisationInfo? fromRegister;
        try
        {
            fromRegister = await ReadRegisterAsync(code, cancellationToken);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            OrganisationInfo copy = await ReadCopyAsync(code, cancellationToken)
                ?? throw new InvalidOperationException(
                    $"The platform register cannot be reached and no copy of customer '{code}' has been kept yet.", exception);
            logger.LogWarning(exception, "The platform register cannot be reached; using the licence copy kept locally.");
            return copy;
        }

        if (fromRegister is null)
        {
            throw new InvalidOperationException(
                $"Customer '{code}' ({InstallationOptions.SectionName}:CustomerCode) is not in the platform register.");
        }

        await KeepCopyAsync(code, fromRegister, cancellationToken);
        return fromRegister;
    }

    private async Task<OrganisationInfo?> ReadRegisterAsync(string code, CancellationToken cancellationToken)
    {
        CustomerRow? customer = await catalog.Customers
            .AsNoTracking()
            .FirstOrDefaultAsync(row => row.Code == code, cancellationToken);

        if (customer is null)
        {
            return null;
        }

        Subscription? subscription = await catalog.Subscriptions
            .AsNoTracking()
            .FirstOrDefaultAsync(
                candidate => candidate.CustomerId == customer.Id
                    && (candidate.Status == SubscriptionStatus.Trial
                        || candidate.Status == SubscriptionStatus.Active
                        || candidate.Status == SubscriptionStatus.PastDue),
                cancellationToken);

        Plan? plan = subscription is null
            ? null
            : await catalog.Plans.AsNoTracking().FirstOrDefaultAsync(candidate => candidate.Id == subscription.PlanId, cancellationToken);

        // No live subscription means no modules rather than all of them: failing closed is the only
        // safe default when entitlement cannot be established.
        IReadOnlyList<string> features = [];
        if (subscription is not null && plan is not null)
        {
            DateOnly today = DateOnly.FromDateTime(timeProvider.GetUtcNow().UtcDateTime);
            features = [.. subscription.ResolveFeatures(plan, today).Order(StringComparer.OrdinalIgnoreCase)];
        }
        else
        {
            logger.LogWarning("Customer {CustomerCode} has no live subscription; no modules are enabled.", code);
        }

        return new OrganisationInfo
        {
            CustomerId = customer.Id,
            Code = customer.Code,
            Name = customer.Name,
            Status = customer.Status,
            CountryCode = customer.CountryCode,
            DefaultTimeZone = customer.DefaultTimeZone,
            DefaultCurrency = customer.DefaultCurrency,
            DefaultLocale = customer.DefaultLocale,
            EnabledFeatures = features,
            SeatLimit = subscription?.SeatLimit ?? plan?.MaxEmployees,
        };
    }

    /// <summary>
    /// Written through its own connection, never the request's DbContext, so keeping the copy can
    /// neither save a request's half-finished changes nor join its transaction.
    /// </summary>
    private async Task KeepCopyAsync(string code, OrganisationInfo info, CancellationToken cancellationToken)
    {
        try
        {
            using IDbConnection connection = await connections.CreateOpenConnectionAsync(cancellationToken);
            await connection.ExecuteAsync(new CommandDefinition(
                """
                MERGE platform.LicenceCopy AS target
                USING (SELECT @Id AS Id) AS source ON target.Id = source.Id
                WHEN MATCHED THEN UPDATE SET CustomerCode = @CustomerCode, Json = @Json, ReadDate = @ReadDate
                WHEN NOT MATCHED THEN INSERT (Id, CustomerCode, Json, ReadDate) VALUES (@Id, @CustomerCode, @Json, @ReadDate);
                """,
                new
                {
                    Id = LicenceCopy.SingleRowId,
                    CustomerCode = code,
                    Json = JsonSerializer.Serialize(info, Json),
                    ReadDate = timeProvider.GetUtcNow().UtcDateTime,
                },
                cancellationToken: cancellationToken));
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            // The copy is a fallback; failing to refresh it must not fail the read that succeeded.
            logger.LogWarning(exception, "Could not keep a local copy of the licence.");
        }
    }

    private async Task<OrganisationInfo?> ReadCopyAsync(string code, CancellationToken cancellationToken)
    {
        using IDbConnection connection = await connections.CreateOpenConnectionAsync(cancellationToken);
        string? json = await connection.QuerySingleOrDefaultAsync<string?>(new CommandDefinition(
            "SELECT Json FROM platform.LicenceCopy WHERE Id = @Id AND CustomerCode = @CustomerCode",
            new { Id = LicenceCopy.SingleRowId, CustomerCode = code },
            cancellationToken: cancellationToken));

        return json is null ? null : JsonSerializer.Deserialize<OrganisationInfo>(json, Json);
    }
}
