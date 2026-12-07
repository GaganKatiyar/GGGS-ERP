using Gggs.BuildingBlocks.Installation;
using Microsoft.Extensions.Caching.Hybrid;
using Microsoft.Extensions.Options;

namespace Gggs.BuildingBlocks.Caching;

/// <summary>Cache key layout and lifetimes.</summary>
public sealed class GggsCacheOptions
{
    public const string SectionName = "Gggs:Cache";

    /// <summary>Separates environments that share a Redis instance.</summary>
    public string Environment { get; set; } = "local";

    /// <summary>Keeps one service from reading another's entries even when the key shape matches.</summary>
    public string ServiceName { get; set; } = "unknown";

    public TimeSpan DefaultExpiration { get; set; } = TimeSpan.FromMinutes(10);
}

/// <summary>
/// The cache over <see cref="HybridCache"/>: an in-process L1 in front of Redis (or of nothing at all
/// on a single-node install), with stampede protection built in.
/// <para>
/// Entries are tagged by area, so invalidating "the leave policies" does not mean guessing at key
/// names or flushing the whole cache.
/// </para>
/// </summary>
public sealed class GggsHybridCache(
    HybridCache cache,
    IOptions<GggsCacheOptions> options,
    IOptions<InstallationOptions> installation) : IGggsCache
{
    private readonly GggsCacheOptions _options = options.Value;
    private readonly string _prefix =
        $"gggs:{Normalize(options.Value.Environment)}:{Normalize(installation.Value.CustomerCode)}:{Normalize(options.Value.ServiceName)}";

    public ValueTask<T> GetOrCreateAsync<T>(
        string area,
        string key,
        Func<CancellationToken, ValueTask<T>> factory,
        TimeSpan? expiration = null,
        CancellationToken cancellationToken = default)
        => cache.GetOrCreateAsync(
            Key(area, key),
            factory,
            BuildEntryOptions(expiration),
            [AreaTag(area)],
            cancellationToken);

    public ValueTask RemoveAsync(string area, string key, CancellationToken cancellationToken = default)
        => cache.RemoveAsync(Key(area, key), cancellationToken);

    public ValueTask RemoveAreaAsync(string area, CancellationToken cancellationToken = default)
        => cache.RemoveByTagAsync(AreaTag(area), cancellationToken);

    private HybridCacheEntryOptions BuildEntryOptions(TimeSpan? expiration)
    {
        TimeSpan lifetime = expiration ?? _options.DefaultExpiration;

        return new HybridCacheEntryOptions
        {
            Expiration = lifetime,
            // The in-process copy expires sooner, so a change propagates across instances within
            // about a minute even if nobody remembers to invalidate it explicitly.
            LocalCacheExpiration = lifetime < TimeSpan.FromMinutes(1) ? lifetime : TimeSpan.FromMinutes(1),
        };
    }

    private string Key(string area, string key) => $"{_prefix}:{Normalize(area)}:{Normalize(key)}";

    private string AreaTag(string area) => $"{_prefix}:{Normalize(area)}";

    /// <summary>Keeps separators out of user-supplied fragments so keys cannot be forged.</summary>
    private static string Normalize(string value)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(value);
        return value.Replace(':', '_').ToLowerInvariant();
    }
}
