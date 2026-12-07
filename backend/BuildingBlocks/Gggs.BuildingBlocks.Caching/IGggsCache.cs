namespace Gggs.BuildingBlocks.Caching;

/// <summary>
/// The installation's cache. Keys are composed here, prefixed with the environment, the customer
/// and the service, so installations that share one Redis never read each other's entries.
/// </summary>
public interface IGggsCache
{
    /// <summary>Reads an entry, creating it via <paramref name="factory"/> on a miss.</summary>
    ValueTask<T> GetOrCreateAsync<T>(
        string area,
        string key,
        Func<CancellationToken, ValueTask<T>> factory,
        TimeSpan? expiration = null,
        CancellationToken cancellationToken = default);

    ValueTask RemoveAsync(string area, string key, CancellationToken cancellationToken = default);

    /// <summary>
    /// Drops every entry in one area, for example all cached leave policies after an admin edits them.
    /// </summary>
    ValueTask RemoveAreaAsync(string area, CancellationToken cancellationToken = default);
}

/// <summary>Cache areas, named once so invalidation and key layout do not drift.</summary>
public static class CacheAreas
{
    /// <summary>The organisation's profile and licence, read from the register.</summary>
    public const string Organisation = "organisation";
    public const string Permissions = "perm";
    public const string Settings = "settings";
    public const string Lookups = "lookup";
    public const string OrgStructure = "org";
    public const string Policies = "policy";
    public const string HolidayCalendar = "holiday";
    public const string Dashboard = "dashboard";
}
