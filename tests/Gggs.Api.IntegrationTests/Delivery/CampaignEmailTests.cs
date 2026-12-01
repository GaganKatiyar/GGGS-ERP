using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Gggs.BuildingBlocks.MultiTenancy;
using Gggs.Data;
using Gggs.Modules.Crm.Application;
using Gggs.Modules.Crm.Domain;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Shouldly;
using static Gggs.Api.IntegrationTests.DeliveryApi;

namespace Gggs.Api.IntegrationTests;

/// <summary>Email campaigns: an audience of added people, the draft, the send, the worker's pass, and the links a mail client follows.</summary>
[Collection(nameof(ApiCollection))]
public sealed class CampaignEmailTests(PeopleOsApiFactory factory)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_campaign_goes_to_its_list_skips_the_suppressed_and_honours_opens_clicks_and_unsubscribes()
    {
        using HttpClient admin = await factory.CreateAdminClientAsync();
        string tag = CoreHrApi.Unique("mk").ToLowerInvariant();
        string ana = $"ana.{tag}@meridian.example", neha = $"neha.{tag}@lumen.example", sam = $"sam.{tag}@pixel.example";

        // A list of added people only: one by hand, two from a file (one repeated, one not an email), one suppressed.
        JsonElement audience = await OkAsync(await admin.PostAsJsonAsync("/api/v1/crm/audiences", new
        {
            Name = "Expo visitors " + tag, Description = (string?)null,
            Filter = new { Industries = Array.Empty<string>(), Lifecycles = Array.Empty<string>(), TitleContains = (string?)null, City = (string?)null, PeopleOnly = true },
        }, Ct));
        Guid audienceId = audience.GetProperty("id").GetGuid();
        await OkAsync(await admin.PostAsJsonAsync($"/api/v1/crm/audiences/{audienceId}/people", new { Email = ana, FirstName = "Ana", LastName = (string?)null, Company = "Meridian", City = (string?)null }, Ct));
        (await CoreHrApi.ErrorCodeAsync(await admin.PostAsJsonAsync($"/api/v1/crm/audiences/{audienceId}/people", new { Email = ana }, Ct))).ShouldBe("CRM_PERSON_EXISTS");

        string csv = $"Name,E-mail,Org\nNeha Gupta,{neha},Lumen Labs\nAna Again,{ana},Meridian\nNobody,not-an-email,X\n";
        JsonElement preview = await OkAsync(await admin.PostAsync("/api/v1/crm/audiences/people/preview", File(csv), Ct));
        preview.GetProperty("columns").EnumerateArray().Select(column => column.TryGetProperty("field", out JsonElement field) ? field.GetString() : null).ShouldBe(["fullName", "email", "company"]);
        MultipartFormDataContent upload = File(csv);
        upload.Add(new StringContent(JsonSerializer.Serialize(new Dictionary<string, string> { ["Name"] = "fullName", ["E-mail"] = "email", ["Org"] = "company" })), "mapping");
        JsonElement imported = await OkAsync(await admin.PostAsync($"/api/v1/crm/audiences/{audienceId}/people/import", upload, Ct));
        imported.GetProperty("added").GetInt32().ShouldBe(1);
        imported.GetProperty("alreadyThere").GetInt32().ShouldBe(1);
        imported.GetProperty("invalid").GetInt32().ShouldBe(1);

        await OkAsync(await admin.PostAsJsonAsync("/api/v1/crm/suppressions", new { Value = sam, Reason = "Asked not to be contacted" }, Ct));
        await OkAsync(await admin.PostAsJsonAsync($"/api/v1/crm/audiences/{audienceId}/people", new { Email = sam, FirstName = "Sam" }, Ct));
        JsonElement people = await admin.GetFromJsonAsync<JsonElement>($"/api/v1/crm/audiences/{audienceId}/people", Ct);
        people.GetProperty("audience").GetProperty("people").GetInt32().ShouldBe(3);
        people.GetProperty("audience").GetProperty("canEmail").GetInt32().ShouldBe(2);

        // The draft: the email is cleaned on the way in, and the page says who it will reach.
        JsonElement campaign = await OkAsync(await admin.PostAsJsonAsync("/api/v1/crm/campaigns", new
        {
            Name = "Year-end offer " + tag, Type = "Email", Status = "Planned", OwnerEmployeeId = (Guid?)null, StartOn = (string?)null, EndOn = (string?)null,
            Budget = 0, Reached = 0, Opened = 0, Clicked = 0, Description = (string?)null,
        }, Ct));
        Guid campaignId = campaign.GetProperty("row").GetProperty("id").GetGuid();
        JsonElement draft = await admin.GetFromJsonAsync<JsonElement>($"/api/v1/crm/campaigns/{campaignId}/message", Ct);
        draft.GetProperty("state").GetString().ShouldBe("Draft");
        draft.GetProperty("missing").GetArrayLength().ShouldBe(3);
        (await CoreHrApi.ErrorCodeAsync(await admin.PostAsync($"/api/v1/crm/campaigns/{campaignId}/send", null, Ct))).ShouldBe("CRM_CAMPAIGN_INCOMPLETE");

        object body = new
        {
            AudienceId = audienceId, TemplateId = (Guid?)null, Subject = "{{FirstName}}, an offer before 31 December", PreviewText = "20% off",
            BodyHtml = "<p onclick=\"x()\">Hi {{FirstName}} at {{Company}}</p><script>alert(1)</script><p><a href=\"https://gggs.example/offer\" class=\"btn\">Book a call</a></p>",
            Timing = "Now", SendAt = (string?)null, PerDay = 300, DailyAt = "10:00",
        };
        draft = await OkAsync(await admin.PutAsJsonAsync($"/api/v1/crm/campaigns/{campaignId}/message", body, Ct));
        draft.GetProperty("bodyHtml").GetString().ShouldBe("<p>Hi {{FirstName}} at {{Company}}</p><p><a href=\"https://gggs.example/offer\" class=\"btn\">Book a call</a></p>");
        draft.GetProperty("missing").GetArrayLength().ShouldBe(0);
        draft.GetProperty("willGet").GetInt32().ShouldBe(2);
        draft.GetProperty("willSkip").GetInt32().ShouldBe(1);

        // Tests run with the logging sender: a test email says plainly that nothing left the building.
        JsonElement test = await OkAsync(await admin.PostAsJsonAsync($"/api/v1/crm/campaigns/{campaignId}/message/test", new { To = "me@gggs.example" }, Ct));
        test.GetProperty("sent").GetBoolean().ShouldBeFalse();
        test.GetProperty("message").GetString()!.ShouldContain("server log");

        JsonElement sending = await OkAsync(await admin.PostAsync($"/api/v1/crm/campaigns/{campaignId}/send", null, Ct));
        sending.GetProperty("state").GetString().ShouldBe("Sending");
        sending.GetProperty("counts").GetProperty("total").GetInt32().ShouldBe(3);
        sending.GetProperty("counts").GetProperty("skipped").GetInt32().ShouldBe(1);
        (await CoreHrApi.ErrorCodeAsync(await admin.PutAsJsonAsync($"/api/v1/crm/campaigns/{campaignId}/message", body, Ct))).ShouldBe("CRM_CAMPAIGN_FROZEN");

        // The worker's pass: released, written to the log (no mail server in tests), and finished.
        await InTenantAsync(provider => provider.GetRequiredService<CampaignRunner>().RunAsync(Ct));
        JsonElement done = await admin.GetFromJsonAsync<JsonElement>($"/api/v1/crm/campaigns/{campaignId}/message", Ct);
        done.GetProperty("state").GetString().ShouldBe("Sent");
        // Times are instants, as everywhere in the API: the browser shows them in its own zone.
        done.GetProperty("finishedAt").GetDateTime().ToUniversalTime().ShouldBe(DateTime.UtcNow, TimeSpan.FromMinutes(5));
        done.GetProperty("counts").GetProperty("notSent").GetInt32().ShouldBe(2);
        JsonElement skipped = await admin.GetFromJsonAsync<JsonElement>($"/api/v1/crm/campaigns/{campaignId}/recipients?show=skipped", Ct);
        skipped.GetProperty("items")[0].GetProperty("email").GetString().ShouldBe(sam);

        // The links a mail client follows: no sign-in, the token is the credential.
        string token = await InTenantAsync(provider => provider.GetRequiredService<AppDbContext>().Set<CrmCampaignRecipient>()
            .Where(row => row.CampaignId == campaignId && row.Email == ana).Select(row => row.Token).SingleAsync(Ct));
        using HttpClient mailClient = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        HttpResponseMessage pixel = await mailClient.GetAsync($"/api/v1/m/o/{PeopleOsApiFactory.SeededTenantCode}/{token}", Ct);
        pixel.StatusCode.ShouldBe(HttpStatusCode.OK);
        pixel.Content.Headers.ContentType!.MediaType.ShouldBe("image/gif");
        (await mailClient.GetAsync($"/api/v1/m/o/nosuchorg/{token}", Ct)).StatusCode.ShouldBe(HttpStatusCode.OK, "an unknown link gives nothing away");

        HttpResponseMessage click = await mailClient.GetAsync($"/api/v1/m/c/{PeopleOsApiFactory.SeededTenantCode}/{token}/0", Ct);
        click.StatusCode.ShouldBe(HttpStatusCode.Redirect);
        click.Headers.Location!.ToString().ShouldBe("https://gggs.example/offer");
        (await mailClient.GetAsync($"/api/v1/m/c/{PeopleOsApiFactory.SeededTenantCode}/{token}/5", Ct)).StatusCode.ShouldBe(HttpStatusCode.NotFound);

        JsonElement clicked = await admin.GetFromJsonAsync<JsonElement>($"/api/v1/crm/campaigns/{campaignId}/recipients?show=clicked", Ct);
        clicked.GetProperty("total").GetInt32().ShouldBe(1);
        clicked.GetProperty("items")[0].GetProperty("opens").GetInt32().ShouldBe(1);

        // Unsubscribing: the page asks first (a link scanner changes nothing), the button records it for good.
        string page = await mailClient.GetStringAsync($"/api/v1/m/u/{PeopleOsApiFactory.SeededTenantCode}/{token}", Ct);
        page.ShouldContain("Unsubscribe?");
        page.ShouldContain(ana);
        (await admin.GetFromJsonAsync<JsonElement>("/api/v1/crm/suppressions", Ct)).EnumerateArray().Any(row => row.GetProperty("value").GetString() == ana).ShouldBeFalse();
        HttpResponseMessage unsubscribed = await mailClient.PostAsync($"/api/v1/m/u/{PeopleOsApiFactory.SeededTenantCode}/{token}", new StringContent("List-Unsubscribe=One-Click", Encoding.UTF8, "application/x-www-form-urlencoded"), Ct);
        (await unsubscribed.Content.ReadAsStringAsync(Ct)).ShouldContain("You are unsubscribed");
        JsonElement entry = (await admin.GetFromJsonAsync<JsonElement>("/api/v1/crm/suppressions", Ct)).EnumerateArray().Single(row => row.GetProperty("value").GetString() == ana);
        entry.GetProperty("reason").GetString().ShouldBe("Unsubscribed");
        entry.GetProperty("permanent").GetBoolean().ShouldBeTrue();
        entry.GetProperty("source").GetString().ShouldBe("Year-end offer " + tag);
        (await CoreHrApi.ErrorCodeAsync(await admin.DeleteAsync($"/api/v1/crm/suppressions/{entry.GetProperty("id").GetGuid()}", Ct))).ShouldBe("CRM_SUPPRESSION_PERMANENT");
        (await mailClient.GetStringAsync($"/api/v1/m/u/{PeopleOsApiFactory.SeededTenantCode}/test", Ct)).ShouldContain("expired");

        // Duplicate: a fresh draft with the same email, for the next send.
        Guid copy = (await OkAsync(await admin.PostAsync($"/api/v1/crm/campaigns/{campaignId}/duplicate", null, Ct))).GetProperty("id").GetGuid();
        JsonElement copied = await admin.GetFromJsonAsync<JsonElement>($"/api/v1/crm/campaigns/{copy}/message", Ct);
        copied.GetProperty("state").GetString().ShouldBe("Draft");
        copied.GetProperty("subject").GetString().ShouldBe("{{FirstName}}, an offer before 31 December");
        copied.GetProperty("willGet").GetInt32().ShouldBe(1, "Ana unsubscribed, Sam is suppressed: only Neha is left");

        JsonElement summary = await admin.GetFromJsonAsync<JsonElement>("/api/v1/crm/marketing/summary", Ct);
        summary.GetProperty("campaigns").EnumerateArray().Single(row => row.GetProperty("campaignId").GetGuid() == campaignId).GetProperty("state").GetString().ShouldBe("Sent");
    }

    [Fact]
    public async Task Templates_and_settings_are_kept_and_an_event_campaign_sends_nothing()
    {
        using HttpClient admin = await factory.CreateAdminClientAsync();
        string tag = CoreHrApi.Unique("tp");
        JsonElement template = await OkAsync(await admin.PostAsJsonAsync("/api/v1/crm/email-templates", new { Name = "Offer " + tag, Description = (string?)null, Subject = "Hi {{FirstName}}", PreviewText = (string?)null, BodyHtml = "<p>Hello</p><img src=\"javascript:x\">" }, Ct));
        Guid templateId = template.GetProperty("id").GetGuid();
        template.GetProperty("bodyHtml").GetString().ShouldBe("<p>Hello</p>");
        (await admin.GetFromJsonAsync<JsonElement>("/api/v1/crm/email-templates", Ct)).EnumerateArray().Any(row => row.GetProperty("id").GetGuid() == templateId).ShouldBeTrue();
        (await admin.DeleteAsync($"/api/v1/crm/email-templates/{templateId}", Ct)).StatusCode.ShouldBe(HttpStatusCode.NoContent);

        JsonElement settings = await OkAsync(await admin.PutAsJsonAsync("/api/v1/crm/marketing/settings", new { FooterAddress = "GGGS, Kannauj", DailyLimit = 500 }, Ct));
        settings.GetProperty("dailyLimit").GetInt32().ShouldBe(500);
        settings.GetProperty("footerAddress").GetString().ShouldBe("GGGS, Kannauj");
        (await CoreHrApi.ErrorCodeAsync(await admin.PutAsJsonAsync("/api/v1/crm/marketing/settings", new { FooterAddress = (string?)null, DailyLimit = 0 }, Ct))).ShouldBe("CRM_MARKETING_LIMIT");
        await OkAsync(await admin.PutAsJsonAsync("/api/v1/crm/marketing/settings", new { FooterAddress = (string?)null, DailyLimit = 1000 }, Ct));

        JsonElement campaign = await OkAsync(await admin.PostAsJsonAsync("/api/v1/crm/campaigns", new
        {
            Name = "Cloud Expo " + tag, Type = "Event", Status = "Planned", OwnerEmployeeId = (Guid?)null, StartOn = (string?)null, EndOn = (string?)null,
            Budget = 0, Reached = 0, Opened = 0, Clicked = 0, Description = (string?)null,
        }, Ct));
        Guid eventId = campaign.GetProperty("row").GetProperty("id").GetGuid();
        (await CoreHrApi.ErrorCodeAsync(await admin.PutAsJsonAsync($"/api/v1/crm/campaigns/{eventId}/message", new { Subject = "x", Timing = "Now", PerDay = 300, DailyAt = "10:00" }, Ct))).ShouldBe("CRM_CAMPAIGN_NOT_EMAIL");
    }

    private static MultipartFormDataContent File(string csv)
    {
        var content = new ByteArrayContent(Encoding.UTF8.GetBytes(csv));
        content.Headers.ContentType = new MediaTypeHeaderValue("text/csv");
        return new MultipartFormDataContent { { content, "file", "people.csv" } };
    }

    private async Task<T> InTenantAsync<T>(Func<IServiceProvider, Task<T>> work)
    {
        using IServiceScope scope = factory.Services.CreateScope();
        scope.ServiceProvider.GetRequiredService<ITenantContextSetter>().SetTenant(PeopleOsApiFactory.SeededTenantId);
        return await work(scope.ServiceProvider);
    }
}
