using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Gggs.BuildingBlocks.MultiTenancy;
using Gggs.BuildingBlocks.Security;
using Gggs.Data;
using Gggs.Modules.Platform.Contracts;
using Gggs.Modules.Platform.Domain.Tenants;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Shouldly;

namespace Gggs.Api.IntegrationTests;

/// <summary>
/// The organisation's branding and demo banner, carried in the session from the <c>platform</c> settings,
/// and the rule that no organisation can set or clear its own demo flag.
/// </summary>
[Collection(nameof(ApiCollection))]
public sealed class TenantPresentationTests(PeopleOsApiFactory factory)
{
    [Fact]
    public async Task TheDemoFlag_CannotBeSetThroughTheSettingsApi()
    {
        using HttpClient client = factory.CreateClientFor(PeopleOsApiFactory.SeededTenantId, Permissions.Admin.SettingManage, Permissions.Admin.SettingView);

        HttpResponseMessage response = await client.PutAsJsonAsync(
            "/api/v1/settings/platform/demo", new { valueJson = """{"enabled":true}""" }, TestContext.Current.CancellationToken);

        response.IsSuccessStatusCode.ShouldBeFalse();
        (await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken)).ShouldContain("SETTING_RESERVED");
        (await StoredAsync(TenantPresentationKeys.Demo)).ShouldBeNull();
    }

    [Fact]
    public async Task TheSession_CarriesTheDemoBannerAndBranding_WhenTheOrganisationHasThem()
    {
        await StoreAsync(TenantPresentationKeys.Demo, """{"enabled":true,"label":"DEMO ENVIRONMENT","message":"Sample data."}""");
        await StoreAsync(TenantPresentationKeys.Branding, """{"logoUrl":"/demo/logo.svg","primaryColor":"#0f5ea8"}""");
        try
        {
            JsonElement tenant = await SessionTenantAsync("presentation-on@testco.example");

            tenant.GetProperty("demo").GetProperty("label").GetString().ShouldBe("DEMO ENVIRONMENT");
            tenant.GetProperty("demo").GetProperty("message").GetString().ShouldBe("Sample data.");
            tenant.GetProperty("branding").GetProperty("logoUrl").GetString().ShouldBe("/demo/logo.svg");
            tenant.GetProperty("branding").GetProperty("primaryColor").GetString().ShouldBe("#0f5ea8");
        }
        finally
        {
            await RemoveAsync();
        }
    }

    [Fact]
    public async Task UnsafeOrSwitchedOffValues_AreNotPassedToTheBrowser()
    {
        await StoreAsync(TenantPresentationKeys.Demo, """{"enabled":false,"label":"DEMO"}""");
        await StoreAsync(TenantPresentationKeys.Branding, """{"logoUrl":"javascript:alert(1)","primaryColor":"red; background:url(x)"}""");
        try
        {
            JsonElement tenant = await SessionTenantAsync("presentation-unsafe@testco.example");

            IsNullOrMissing(tenant, "demo").ShouldBeTrue();
            IsNullOrMissing(tenant, "branding").ShouldBeTrue();
        }
        finally
        {
            await RemoveAsync();
        }
    }

    [Fact]
    public async Task AnOrdinaryOrganisation_HasNoBannerOrBranding()
    {
        JsonElement tenant = await SessionTenantAsync("presentation-off@testco.example");

        tenant.GetProperty("code").GetString().ShouldNotBeNullOrWhiteSpace();
        IsNullOrMissing(tenant, "demo").ShouldBeTrue();
        IsNullOrMissing(tenant, "branding").ShouldBeTrue();
    }

    private static bool IsNullOrMissing(JsonElement element, string property)
        => !element.TryGetProperty(property, out JsonElement value) || value.ValueKind == JsonValueKind.Null;

    private async Task<JsonElement> SessionTenantAsync(string email)
    {
        using HttpClient client = await factory.CreateScopedUserClientAsync(email, null, (Permissions.Workflow.TaskView, DataScope.Own));
        HttpResponseMessage response = await client.GetAsync("/api/v1/me/session", TestContext.Current.CancellationToken);
        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        JsonElement session = await response.Content.ReadFromJsonAsync<JsonElement>(TestContext.Current.CancellationToken);
        return session.GetProperty("tenant");
    }

    private async Task StoreAsync(string key, string json)
    {
        using IServiceScope scope = factory.Services.CreateScope();
        scope.ServiceProvider.GetRequiredService<ITenantContextSetter>().SetTenant(PeopleOsApiFactory.SeededTenantId);
        AppDbContext db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        db.Set<TenantSetting>().Add(TenantSetting.Create(TenantPresentationKeys.Module, key, json));
        await db.SaveChangesAsync(TestContext.Current.CancellationToken);
    }

    private async Task<string?> StoredAsync(string key)
    {
        using IServiceScope scope = factory.Services.CreateScope();
        scope.ServiceProvider.GetRequiredService<ITenantContextSetter>().SetTenant(PeopleOsApiFactory.SeededTenantId);
        return await scope.ServiceProvider.GetRequiredService<AppDbContext>().Set<TenantSetting>()
            .Where(setting => setting.Module == TenantPresentationKeys.Module && setting.Key == key)
            .Select(setting => setting.ValueJson)
            .FirstOrDefaultAsync(TestContext.Current.CancellationToken);
    }

    private async Task RemoveAsync()
    {
        using IServiceScope scope = factory.Services.CreateScope();
        scope.ServiceProvider.GetRequiredService<ITenantContextSetter>().SetTenant(PeopleOsApiFactory.SeededTenantId);
        AppDbContext db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        await db.Set<TenantSetting>()
            .Where(setting => setting.Module == TenantPresentationKeys.Module)
            .ExecuteDeleteAsync(TestContext.Current.CancellationToken);
    }
}
