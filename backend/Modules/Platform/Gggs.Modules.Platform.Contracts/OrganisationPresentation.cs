namespace Gggs.Modules.Platform.Contracts;

/// <summary>
/// How the application shell presents the signed-in organisation: its logo and brand colour, and
/// whether it is a demonstration organisation that must say so on every screen.
/// <para>
/// Both come from the organisation's own settings (module <c>platform</c>, keys
/// <see cref="OrganisationPresentationKeys.Branding"/> and <see cref="OrganisationPresentationKeys.Demo"/>), so no
/// migration is needed and an organisation without them looks exactly as before.
/// </para>
/// </summary>
public sealed record OrganisationPresentation(OrganisationBrandingInfo? Branding, DemoEnvironmentInfo? Demo)
{
    public static readonly OrganisationPresentation None = new(null, null);
}

/// <summary>A logo (an absolute https URL or a path the web app serves) and a primary colour (#rrggbb).</summary>
public sealed record OrganisationBrandingInfo(string? LogoUrl, string? PrimaryColor);

/// <summary>Shown as a banner on every screen while the organisation is a demonstration one.</summary>
public sealed record DemoEnvironmentInfo(string Label, string? Message);

/// <summary>The settings rows behind <see cref="OrganisationPresentation"/>.</summary>
public static class OrganisationPresentationKeys
{
    public const string Module = "platform";

    /// <summary><c>{ "logoUrl": "/demo/logo.svg", "primaryColor": "#0f5ea8" }</c></summary>
    public const string Branding = "branding";

    /// <summary>
    /// <c>{ "enabled": true, "label": "DEMO ENVIRONMENT", "message": "..." }</c>. Written only by the
    /// operator's seed tool: the settings API refuses it, so an organisation can neither mark itself as a
    /// demo (which the reset tool requires) nor hide the banner.
    /// </summary>
    public const string Demo = "demo";
}

/// <summary>Reads the current organisation's <see cref="OrganisationPresentation"/>.</summary>
public interface IOrganisationPresentationReader
{
    Task<OrganisationPresentation> GetAsync(CancellationToken cancellationToken = default);
}
