using System.Text.Json;
using System.Text.RegularExpressions;
using Gggs.Data;
using Gggs.Modules.Platform.Contracts;
using Gggs.Modules.Platform.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace Gggs.Modules.Platform.Application.Presentation;

/// <summary>
/// Reads the branding and demo settings of the organisation in the current tenant context. The query
/// filter and row-level security scope it to that organisation; there is no tenant id to pass.
/// </summary>
public sealed partial class TenantPresentationReader(AppDbContext database, ILogger<TenantPresentationReader> logger) : ITenantPresentationReader
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public async Task<TenantPresentation> GetAsync(CancellationToken cancellationToken = default)
    {
        Dictionary<string, string> values = await database.TenantSettings
            .AsNoTracking()
            .Where(setting => setting.Module == TenantPresentationKeys.Module
                && (setting.Key == TenantPresentationKeys.Branding || setting.Key == TenantPresentationKeys.Demo))
            .ToDictionaryAsync(setting => setting.Key, setting => setting.ValueJson, cancellationToken);

        if (values.Count == 0)
        {
            return TenantPresentation.None;
        }

        return new TenantPresentation(
            values.TryGetValue(TenantPresentationKeys.Branding, out string? branding) ? ReadBranding(branding) : null,
            values.TryGetValue(TenantPresentationKeys.Demo, out string? demo) ? ReadDemo(demo) : null);
    }

    private TenantBrandingInfo? ReadBranding(string json)
    {
        BrandingValue? value = Parse<BrandingValue>(json, TenantPresentationKeys.Branding);
        if (value is null)
        {
            return null;
        }

        // Only values the shell can use safely: a colour it can contrast-check and a logo it can load
        // without a script scheme. Anything else is dropped rather than passed to the browser.
        string? color = value.PrimaryColor is { } c && HexColor().IsMatch(c.Trim()) ? c.Trim() : null;
        string? logo = value.LogoUrl is { } l && IsSafeImageUrl(l.Trim()) ? l.Trim() : null;
        return color is null && logo is null ? null : new TenantBrandingInfo(logo, color);
    }

    private DemoEnvironmentInfo? ReadDemo(string json)
    {
        DemoValue? value = Parse<DemoValue>(json, TenantPresentationKeys.Demo);
        if (value is not { Enabled: true })
        {
            return null;
        }

        string label = string.IsNullOrWhiteSpace(value.Label) ? "DEMO ENVIRONMENT" : value.Label.Trim();
        return new DemoEnvironmentInfo(label[..Math.Min(label.Length, 40)], string.IsNullOrWhiteSpace(value.Message) ? null : value.Message.Trim()[..Math.Min(value.Message.Trim().Length, 200)]);
    }

    /// <summary>Whether a stored demo flag is switched on; used by tools that must refuse non-demo organisations.</summary>
    public static bool IsDemoEnabled(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return false;
        }

        try
        {
            return JsonSerializer.Deserialize<DemoValue>(json, Json)?.Enabled == true;
        }
        catch (JsonException)
        {
            return false;
        }
    }

    private T? Parse<T>(string json, string key)
        where T : class
    {
        try
        {
            return JsonSerializer.Deserialize<T>(json, Json);
        }
        catch (JsonException exception)
        {
            logger.LogWarning(exception, "Setting platform/{Key} is not in the expected shape; ignored.", key);
            return null;
        }
    }

    private static bool IsSafeImageUrl(string url)
        => url.Length <= 500
            && ((url.StartsWith('/') && !url.StartsWith("//", StringComparison.Ordinal))
                || (Uri.TryCreate(url, UriKind.Absolute, out Uri? absolute) && absolute.Scheme == Uri.UriSchemeHttps));

    [GeneratedRegex("^#[0-9a-fA-F]{6}$")]
    private static partial Regex HexColor();

    private sealed record BrandingValue(string? LogoUrl, string? PrimaryColor);

    private sealed record DemoValue(bool Enabled, string? Label, string? Message);
}
