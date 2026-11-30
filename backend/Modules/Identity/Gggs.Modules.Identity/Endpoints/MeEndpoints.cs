using System.Security.Claims;
using Gggs.BuildingBlocks.Application;
using Gggs.BuildingBlocks.Domain.Exceptions;
using Gggs.BuildingBlocks.MultiTenancy;
using Gggs.BuildingBlocks.Security;
using Gggs.Data;
using Gggs.Modules.Identity.Domain.Users;
using Gggs.Modules.Identity.Infrastructure;
using Gggs.Modules.Platform.Contracts;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;

namespace Gggs.Modules.Identity.Endpoints;

/// <summary>A permission the caller holds, and how far it reaches.</summary>
public sealed record PermissionGrantResponse(string Code, string Scope, Guid? ScopeId);

/// <summary>The tenant, as the shell needs to render it.</summary>
public sealed record TenantContextResponse(
    Guid Id,
    string Code,
    string Name,
    string CountryCode,
    string DefaultCurrency,
    string DefaultTimeZone,
    string DefaultLocale,
    TenantBrandingResponse? Branding = null,
    TenantDemoResponse? Demo = null);

/// <summary>The organisation's logo and brand colour, when it has set them.</summary>
public sealed record TenantBrandingResponse(string? LogoUrl, string? PrimaryColor);

/// <summary>Present only for a demonstration organisation: the shell shows it as a banner on every screen.</summary>
public sealed record TenantDemoResponse(string Label, string? Message);

/// <summary>Another tenant this user could switch into.</summary>
public sealed record TenantSummaryResponse(Guid Id, string Code, string Name);

/// <summary>
/// Everything the application shell needs about the signed-in user, in one call.
/// <para>
/// One call rather than three because the shell cannot draw anything until it has all of it: the
/// navigation is filtered by permissions, the theme comes from the tenant, and the route guards need
/// the feature list. Three round trips would give three chances to render a half-built page.
/// </para>
/// <para>
/// Permissions are here for the user interface only - to hide what would fail anyway. Every endpoint
/// still checks for itself, because a caller can send any request they like regardless of what the
/// menu offered them.
/// </para>
/// </summary>
public sealed record SessionResponse
{
    public required Guid UserId { get; init; }

    public required string DisplayName { get; init; }

    public required string Email { get; init; }

    public Guid? EmployeeId { get; init; }

    public required string UserType { get; init; }

    /// <summary>Absent for platform staff, who belong to no customer.</summary>
    public TenantContextResponse? Tenant { get; init; }

    public IReadOnlyList<PermissionGrantResponse> Permissions { get; init; } = [];

    /// <summary>Feature codes the tenant's plan enables, which drive navigation and route guards.</summary>
    public IReadOnlyList<string> Features { get; init; } = [];

    public required string Locale { get; init; }

    public required string TimeZone { get; init; }

    /// <summary>
    /// Bumped whenever the user's roles change. The shell sends it back on later calls so a
    /// permission change can be noticed without polling the whole session.
    /// </summary>
    public required int PermissionVersion { get; init; }

    public bool IsImpersonating { get; init; }

    /// <summary>
    /// Tenants this user can switch between.
    /// <para>
    /// Always one today: a user row belongs to exactly one tenant, so there is no membership table
    /// to read. Consultants and platform support working across several customers need one, and the
    /// shape is here so adding it does not change this contract.
    /// </para>
    /// </summary>
    public IReadOnlyList<TenantSummaryResponse> AvailableTenants { get; init; } = [];
}

/// <summary>A user's own settings; only the time zone so far.</summary>
public sealed record MyPreferences(string? TimeZone);

/// <summary>A menu page the user just opened.</summary>
public sealed record RecentPageVisit(string Route);

/// <summary>What the signed-in user may know about themselves.</summary>
public static class MeEndpoints
{
    public static IEndpointRouteBuilder MapMeEndpoints(this IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);

        // No permission beyond being signed in. Reading your own identity and your own permissions
        // is not a privilege that could be withheld - a user with no roles still has to load the
        // application to be told they have none.
        endpoints.MapGet("/api/v1/me/session", GetSessionAsync)
            .WithName("CurrentSession")
            .WithTags("Me")
            .RequireAuthorization();

        // Personal settings: like the session, a user's own, needing nothing beyond being signed in.
        endpoints.MapGet("/api/v1/me/preferences", GetPreferencesAsync)
            .WithName("GetMyPreferences")
            .WithTags("Me")
            .RequireAuthorization();
        endpoints.MapPut("/api/v1/me/preferences", SavePreferencesAsync)
            .WithName("SaveMyPreferences")
            .WithTags("Me")
            .RequireAuthorization();
        endpoints.MapGet("/api/v1/me/recent-pages", GetRecentPagesAsync)
            .WithName("GetMyRecentPages")
            .WithTags("Me")
            .RequireAuthorization();
        endpoints.MapPost("/api/v1/me/recent-pages", RecordRecentPageAsync)
            .WithName("RecordMyRecentPage")
            .WithTags("Me")
            .RequireAuthorization();

        return endpoints;
    }

    /// <summary>The menu pages the user opened lately, newest first. What each one is called, and whether they may still see it, is the menu's to say.</summary>
    private static async Task<Ok<IReadOnlyList<string>>> GetRecentPagesAsync(ICurrentUser currentUser, AppDbContext database, CancellationToken cancellationToken)
    {
        List<string> routes = await database.RecentPages.AsNoTracking()
            .Where(page => page.UserId == currentUser.UserId)
            .OrderByDescending(page => page.LastVisitedAt)
            .Take(RecentPage.KeptPerUser)
            .Select(page => page.Route)
            .ToListAsync(cancellationToken);

        return TypedResults.Ok<IReadOnlyList<string>>(routes);
    }

    /// <summary>Records that the user opened a menu page: moves it to the top, and lets the oldest go beyond what is kept.</summary>
    private static async Task<NoContent> RecordRecentPageAsync(RecentPageVisit body, ICurrentUser currentUser, AppDbContext database, TimeProvider timeProvider, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(body);
        if (!RecentPage.IsValidRoute(body.Route))
        {
            throw new DomainRuleException("RECENT_PAGE_INVALID", "That is not a page address.");
        }

        DateTime now = timeProvider.GetUtcNow().UtcDateTime;
        List<RecentPage> pages = await database.RecentPages
            .Where(page => page.UserId == currentUser.UserId)
            .ToListAsync(cancellationToken);

        RecentPage? visited = pages.Find(page => page.Route == body.Route);
        if (visited is null)
        {
            visited = new RecentPage(currentUser.UserId, body.Route, now);
            database.RecentPages.Add(visited);
            pages.Add(visited);
        }
        else
        {
            visited.VisitedAgain(now);
        }

        database.RecentPages.RemoveRange(pages.OrderByDescending(page => page.LastVisitedAt).Skip(RecentPage.KeptPerUser));

        try
        {
            await database.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException)
        {
            // Another tab recorded or removed the same page at the same moment. The list is right
            // either way, and a convenience like this is no reason to fail anything.
        }

        return TypedResults.NoContent();
    }

    private static async Task<Results<Ok<MyPreferences>, NotFound>> GetPreferencesAsync(ICurrentUser currentUser, AppDbContext database, CancellationToken cancellationToken)
    {
        User? user = await database.Users.AsNoTracking().FirstOrDefaultAsync(candidate => candidate.Id == currentUser.UserId, cancellationToken);
        return user is null ? TypedResults.NotFound() : TypedResults.Ok(new MyPreferences(user.TimeZone));
    }

    /// <summary>
    /// Saves the user's own time zone (an IANA or Windows id this server knows; empty means the
    /// organisation's). The session picks it up at its next revalidation.
    /// </summary>
    private static async Task<Results<Ok<MyPreferences>, NotFound>> SavePreferencesAsync(MyPreferences body, ICurrentUser currentUser, AppDbContext database, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(body);
        string? timeZone = string.IsNullOrWhiteSpace(body.TimeZone) ? null : body.TimeZone.Trim();
        if (timeZone is not null && !TimeZoneInfo.TryFindSystemTimeZoneById(timeZone, out _))
        {
            throw new DomainRuleException("TIME_ZONE_UNKNOWN", $"'{timeZone}' is not a time zone this server knows.");
        }

        User? user = await database.Users.FirstOrDefaultAsync(candidate => candidate.Id == currentUser.UserId, cancellationToken);
        if (user is null)
        {
            return TypedResults.NotFound();
        }

        user.UpdateProfile(user.DisplayName, user.PreferredLocale, timeZone);
        await database.SaveChangesAsync(cancellationToken);
        return TypedResults.Ok(new MyPreferences(user.TimeZone));
    }

    private static async Task<Ok<SessionResponse>> GetSessionAsync(
        ClaimsPrincipal principal,
        ITenantContext tenantContext,
        ITenantRegistry registry,
        IPermissionProvider permissions,
        ITenantPresentationReader presentation,
        CancellationToken cancellationToken)
        => TypedResults.Ok(await BuildSessionAsync(principal, tenantContext, registry, permissions, presentation, cancellationToken));

    /// <summary>
    /// The session document. Shared with <c>/bff/user</c>, which is what the browser actually calls:
    /// two routes, one answer.
    /// </summary>
    internal static async Task<SessionResponse> BuildSessionAsync(
        ClaimsPrincipal principal,
        ITenantContext tenantContext,
        ITenantRegistry registry,
        IPermissionProvider permissions,
        ITenantPresentationReader presentation,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(principal);
        ArgumentNullException.ThrowIfNull(tenantContext);

        PermissionSet held = await permissions.GetCurrentAsync(cancellationToken);

        TenantInfo? tenant = tenantContext.IsResolved
            ? await registry.GetAsync(tenantContext.TenantId, cancellationToken)
            : null;

        TenantPresentation look = tenant is null
            ? TenantPresentation.None
            : await presentation.GetAsync(cancellationToken);

        return new SessionResponse
        {
            UserId = Guid.TryParse(principal.FindFirstValue(ClaimTypes.NameIdentifier), out Guid userId)
                ? userId
                : Guid.Empty,
            DisplayName = principal.FindFirstValue(ClaimTypes.Name) ?? string.Empty,
            Email = principal.FindFirstValue(ClaimTypes.Email) ?? string.Empty,
            EmployeeId = Guid.TryParse(principal.FindFirstValue(GggsClaims.EmployeeId), out Guid employeeId)
                ? employeeId
                : null,
            UserType = principal.FindFirstValue(GggsClaims.UserType) ?? string.Empty,
            Tenant = tenant is null
                ? null
                : new TenantContextResponse(
                    tenant.Id,
                    tenant.Code,
                    tenant.Name,
                    tenant.CountryCode,
                    tenant.DefaultCurrency,
                    tenant.DefaultTimeZone,
                    tenant.DefaultLocale,
                    look.Branding is { } branding ? new TenantBrandingResponse(branding.LogoUrl, branding.PrimaryColor) : null,
                    look.Demo is { } demo ? new TenantDemoResponse(demo.Label, demo.Message) : null),
            Permissions =
            [
                .. held.All
                    .OrderBy(grant => grant.Code, StringComparer.Ordinal)
                    .Select(grant => new PermissionGrantResponse(grant.Code, grant.Scope.ToString(), grant.ScopeId))
            ],
            Features = tenant?.EnabledFeatures ?? [],

            // The user's own preference wins over the tenant default, which is why both exist.
            Locale = principal.FindFirstValue(GggsClaims.Locale)
                ?? tenant?.DefaultLocale
                ?? "en",
            TimeZone = principal.FindFirstValue(GggsClaims.TimeZone)
                ?? tenant?.DefaultTimeZone
                ?? "UTC",
            PermissionVersion = held.PermissionVersion,
            IsImpersonating = principal.FindFirstValue(GggsClaims.Impersonator) is not null,
            AvailableTenants = tenant is null
                ? []
                : [new TenantSummaryResponse(tenant.Id, tenant.Code, tenant.Name)],
        };
    }
}
