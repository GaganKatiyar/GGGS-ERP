using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Gggs.BuildingBlocks.Security;
using Gggs.Data;
using Gggs.Modules.Platform.Contracts;
using Gggs.Modules.Platform.Domain.Settings;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Shouldly;

namespace Gggs.Api.IntegrationTests;

/// <summary>
/// The organisation's branding and demo banner, carried in the session from the <c>platform</c> settings,
/// and the rule that no organisation can set or clear its own demo flag.
/// </summary>
[Collection(nameof(ApiCollection))]
public sealed class OrganisationPresentationTests(PeopleOsApiFactory factory)
{
    [Fact]
    public async Task TheDemoFlag_CannotBeSetThroughTheSettingsApi()
    {
        using HttpClient client = factory.CreateClientFor(Permissions.Admin.SettingManage, Permissions.Admin.SettingView);

        HttpResponseMessage response = await client.PutAsJsonAsync(
            "/api/v1/settings/platform/demo", new { valueJson = """{"enabled":true}""" }, TestContext.Current.CancellationToken);

        response.IsSuccessStatusCode.ShouldBeFalse();
        (await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken)).ShouldContain("SETTING_RESERVED");
        (await StoredAsync(OrganisationPresentationKeys.Demo)).ShouldBeNull();
    }

    [Fact]
    public async Task TheSession_CarriesTheDemoBannerAndBranding_WhenTheOrganisationHasThem()
    {
        await StoreAsync(OrganisationPresentationKeys.Demo, """{"enabled":true,"label":"DEMO ENVIRONMENT","message":"Sample data."}""");
        await StoreAsync(OrganisationPresentationKeys.Branding, """{"logoUrl":"/demo/logo.svg","primaryColor":"#0f5ea8"}""");
        try
        {
            JsonElement organisation = await SessionOrganisationAsync("presentation-on@testco.example");

            organisation.GetProperty("demo").GetProperty("label").GetString().ShouldBe("DEMO ENVIRONMENT");
            organisation.GetProperty("demo").GetProperty("message").GetString().ShouldBe("Sample data.");
            organisation.GetProperty("branding").GetProperty("logoUrl").GetString().ShouldBe("/demo/logo.svg");
            organisation.GetProperty("branding").GetProperty("primaryColor").GetString().ShouldBe("#0f5ea8");
        }
        finally
        {
            await RemoveAsync();
        }
    }

    [Fact]
    public async Task UnsafeOrSwitchedOffValues_AreNotPassedToTheBrowser()
    {
        await StoreAsync(OrganisationPresentationKeys.Demo, """{"enabled":false,"label":"DEMO"}""");
        await StoreAsync(OrganisationPresentationKeys.Branding, """{"logoUrl":"javascript:alert(1)","primaryColor":"red; background:url(x)"}""");
        try
        {
            JsonElement organisation = await SessionOrganisationAsync("presentation-unsafe@testco.example");

            IsNullOrMissing(organisation, "demo").ShouldBeTrue();
            IsNullOrMissing(organisation, "branding").ShouldBeTrue();
        }
        finally
        {
            await RemoveAsync();
        }
    }

    [Fact]
    public async Task AnOrdinaryOrganisation_HasNoBannerOrBranding()
    {
        JsonElement organisation = await SessionOrganisationAsync("presentation-off@testco.example");

        organisation.GetProperty("code").GetString().ShouldNotBeNullOrWhiteSpace();
        IsNullOrMissing(organisation, "demo").ShouldBeTrue();
        IsNullOrMissing(organisation, "branding").ShouldBeTrue();
    }

    private static bool IsNullOrMissing(JsonElement element, string property)
        => !element.TryGetProperty(property, out JsonElement value) || value.ValueKind == JsonValueKind.Null;

    private async Task<JsonElement> SessionOrganisationAsync(string email)
    {
        using HttpClient client = await factory.CreateScopedUserClientAsync(email, null, (Permissions.Workflow.TaskView, DataScope.Own));
        HttpResponseMessage response = await client.GetAsync("/api/v1/me/session", TestContext.Current.CancellationToken);
        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        JsonElement session = await response.Content.ReadFromJsonAsync<JsonElement>(TestContext.Current.CancellationToken);
        return session.GetProperty("organisation");
    }

    private async Task StoreAsync(string key, string json)
    {
        using IServiceScope scope = factory.Services.CreateScope();
        AppDbContext db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        db.Set<OrganisationSetting>().Add(OrganisationSetting.Create(OrganisationPresentationKeys.Module, key, json));
        await db.SaveChangesAsync(TestContext.Current.CancellationToken);
    }

    private async Task<string?> StoredAsync(string key)
    {
        using IServiceScope scope = factory.Services.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<AppDbContext>().Set<OrganisationSetting>()
            .Where(setting => setting.Module == OrganisationPresentationKeys.Module && setting.Key == key)
            .Select(setting => setting.ValueJson)
            .FirstOrDefaultAsync(TestContext.Current.CancellationToken);
    }

    private async Task RemoveAsync()
    {
        using IServiceScope scope = factory.Services.CreateScope();
        AppDbContext db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        await db.Set<OrganisationSetting>()
            .Where(setting => setting.Module == OrganisationPresentationKeys.Module)
            .ExecuteDeleteAsync(TestContext.Current.CancellationToken);
    }
}
