using System.Text.Json;
using Gggs.BuildingBlocks.Application;
using Gggs.BuildingBlocks.Domain.Exceptions;
using Gggs.BuildingBlocks.Security;
using Gggs.BuildingBlocks.Web;
using Gggs.Data;
using Gggs.Modules.Platform.Domain.Settings;
using Gggs.Modules.Platform.Endpoints;
using Gggs.Modules.Platform.Infrastructure;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;

namespace Gggs.Modules.Platform.Endpoints;

/// <summary>
/// The organisation's own configuration, managed by its administrators. Commercial entitlements are
/// not here: they come from the licence, which only GGGS changes, in the platform console.
/// </summary>
public static class SettingEndpoints
{
    public static IEndpointRouteBuilder MapSettingEndpoints(this IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);

        RouteGroupBuilder group = endpoints.MapGroup("/api/v1/settings").WithTags("Settings");

        group.MapGet("/", ListAsync)
            .WithName("ListSettings")
            .RequirePermission(Permissions.Admin.SettingView);

        group.MapGet("/{module}", ListByModuleAsync)
            .WithName("ListSettingsByModule")
            .RequirePermission(Permissions.Admin.SettingView);

        group.MapPut("/{module}/{key}", UpsertAsync)
            .WithName("UpsertSetting")
            .RequirePermission(Permissions.Admin.SettingManage);

        return endpoints;
    }

    private static async Task<Ok<IReadOnlyList<SettingItem>>> ListAsync(
        AppDbContext database,
        CancellationToken cancellationToken)
    {
        List<SettingItem> settings = await database.OrganisationSettings
            .AsNoTracking()
            .OrderBy(setting => setting.Module)
            .ThenBy(setting => setting.Key)
            .Select(setting => new SettingItem(setting.Module, setting.Key, setting.ValueJson))
            .ToListAsync(cancellationToken);

        return TypedResults.Ok<IReadOnlyList<SettingItem>>(settings);
    }

    private static async Task<Ok<IReadOnlyList<SettingItem>>> ListByModuleAsync(
        string module,
        AppDbContext database,
        CancellationToken cancellationToken)
    {
        string normalized = module.Trim().ToLowerInvariant();

        List<SettingItem> settings = await database.OrganisationSettings
            .AsNoTracking()
            .Where(setting => setting.Module == normalized)
            .OrderBy(setting => setting.Key)
            .Select(setting => new SettingItem(setting.Module, setting.Key, setting.ValueJson))
            .ToListAsync(cancellationToken);

        return TypedResults.Ok<IReadOnlyList<SettingItem>>(settings);
    }

    private static async Task<Ok<SettingItem>> UpsertAsync(
        string module,
        string key,
        UpsertSettingBody body,
        AppDbContext database,
        IUnitOfWork unitOfWork,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(body);

        if (!IsJson(body.ValueJson))
        {
            // Settings are stored as JSON so modules can hold structures without a migration each
            // time. Validating on the way in keeps a malformed value from breaking the screen that
            // reads it long afterwards, when the cause is no longer obvious.
            throw new DomainRuleException("SETTING_VALUE_NOT_JSON", "The setting value must be valid JSON.");
        }

        string normalizedModule = module.Trim().ToLowerInvariant();
        string normalizedKey = key.Trim();

        if (normalizedModule == Contracts.OrganisationPresentationKeys.Module
            && string.Equals(normalizedKey, Contracts.OrganisationPresentationKeys.Demo, StringComparison.OrdinalIgnoreCase))
        {
            // The demo flag is the operator's: it puts the banner on every screen and is what the demo
            // reset tool checks before it deletes anything, so no organisation may set or clear it.
            throw new DomainRuleException("SETTING_RESERVED", "This setting is managed by the platform operator and cannot be changed here.");
        }

        OrganisationSetting? setting = await database.OrganisationSettings
            .FirstOrDefaultAsync(
                candidate => candidate.Module == normalizedModule && candidate.Key == normalizedKey,
                cancellationToken);

        if (setting is null)
        {
            setting = OrganisationSetting.Create(normalizedModule, normalizedKey, body.ValueJson);
            database.OrganisationSettings.Add(setting);
        }
        else
        {
            setting.SetValue(body.ValueJson);
        }

        await unitOfWork.SaveChangesAsync(cancellationToken);

        return TypedResults.Ok(new SettingItem(setting.Module, setting.Key, setting.ValueJson));
    }

    private static bool IsJson(string value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return false;
        }

        try
        {
            using JsonDocument document = JsonDocument.Parse(value);
            return true;
        }
        catch (JsonException)
        {
            return false;
        }
    }
}
