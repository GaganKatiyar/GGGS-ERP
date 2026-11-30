using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Gggs.BuildingBlocks.Security;
using Shouldly;
using static Gggs.Api.IntegrationTests.DeliveryApi;

namespace Gggs.Api.IntegrationTests;

/// <summary>CRM: prospects, the inbound queue, qualifying leads, the pipeline with data scope, estimates, proposals, imports and tickets.</summary>
[Collection(nameof(ApiCollection))]
public sealed class CrmTests(PeopleOsApiFactory factory)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static async Task<JsonElement> CompanyAsync(HttpClient client, string name, string? website, Guid? owner = null, string city = "Mumbai")
        => await OkAsync(await client.PostAsJsonAsync("/api/v1/crm/companies", new
        {
            Name = name, Website = website, Industry = "Banking", City = city, Country = "India", EmployeeCount = 1800, Lifecycle = "Raw", OwnerEmployeeId = owner,
        }, Ct));

    private static object Deal(string name, Guid companyId, Guid? owner = null, decimal amount = 4_200_000m)
        => new { Name = name, CompanyId = companyId, Amount = amount, Currency = "INR", CloseOn = Iso(DateOnly.FromDateTime(DateTime.UtcNow).AddDays(20)), OwnerEmployeeId = owner, CompetitorIds = Array.Empty<Guid>() };

    private static Task<HttpClient> RepAsync(PeopleOsApiFactory factory, Guid employeeId)
        => factory.CreateScopedUserClientAsync(
            PlatformServicesApi.Email("rep"),
            employeeId,
            (Permissions.Crm.ProspectView, DataScope.Own),
            (Permissions.Crm.LeadView, DataScope.Own),
            (Permissions.Crm.LeadManage, DataScope.Own),
            (Permissions.Crm.DealView, DataScope.Own),
            (Permissions.Crm.DealManage, DataScope.Own));

    [Fact]
    public async Task An_inbound_lead_is_claimed_qualified_into_a_deal_and_won_and_reps_see_only_their_own_deals()
    {
        using HttpClient admin = await factory.CreateAdminClientAsync();
        TestOrg org = await PlatformServicesApi.OrgAsync(admin);
        JsonElement options = await admin.GetFromJsonAsync<JsonElement>("/api/v1/crm/options", Ct);
        JsonElement[] stages = [.. options.GetProperty("stages").EnumerateArray()];
        stages.Count(stage => stage.GetProperty("kind").GetString() == "Open").ShouldBe(5);
        Guid third = stages[2].GetProperty("id").GetGuid();

        string domain = CoreHrApi.Unique("kf").ToLowerInvariant() + ".example";
        JsonElement company = await CompanyAsync(admin, "Kestrel " + CoreHrApi.Unique("F"), "https://www." + domain + "/about", org.Requester);
        Guid companyId = company.GetProperty("row").GetProperty("id").GetGuid();
        company.GetProperty("row").GetProperty("domain").GetString().ShouldBe(domain);
        (await CoreHrApi.ErrorCodeAsync(await admin.PostAsJsonAsync("/api/v1/crm/companies", new { Name = "Another", Website = domain, Lifecycle = "Raw" }, Ct))).ShouldBe("CRM_COMPANY_DUPLICATE");

        // An enquiry without an owner waits in the inbound queue, matched to its company by email domain.
        JsonElement lead = await OkAsync(await admin.PostAsJsonAsync("/api/v1/crm/leads", new { Name = "Priya Nair", Title = "Head of Lending", Email = "priya@" + domain, Source = "Webinar", Message = "Need a loan portal" }, Ct));
        Guid leadId = lead.GetProperty("row").GetProperty("id").GetGuid();
        lead.GetProperty("row").GetProperty("companyId").GetGuid().ShouldBe(companyId);
        lead.GetProperty("row").GetProperty("score").GetInt32().ShouldBe(50, "title 20, 1,800 employees 15, webinar 15");

        using HttpClient rep = await RepAsync(factory, org.Requester);
        JsonElement inbound = await rep.GetFromJsonAsync<JsonElement>("/api/v1/crm/leads?inbound=true", Ct);
        inbound.GetProperty("items").EnumerateArray().Select(item => item.GetProperty("id").GetGuid()).ShouldContain(leadId);

        // A rep may claim an unowned lead for themselves, but not hand it to someone else.
        (await rep.PostAsJsonAsync($"/api/v1/crm/leads/{leadId}/assign", new { OwnerEmployeeId = org.Manager }, Ct)).StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        (await OkAsync(await rep.PostAsJsonAsync($"/api/v1/crm/leads/{leadId}/assign", new { OwnerEmployeeId = org.Requester }, Ct))).GetProperty("row").GetProperty("ownerEmployeeId").GetGuid().ShouldBe(org.Requester);
        await OkAsync(await rep.PostAsJsonAsync($"/api/v1/crm/leads/{leadId}/status", new { Status = "Interested" }, Ct));

        JsonElement deal = await OkAsync(await rep.PostAsJsonAsync($"/api/v1/crm/leads/{leadId}/qualify", Deal("Loan origination portal", companyId), Ct));
        Guid dealId = deal.GetProperty("row").GetProperty("id").GetGuid();
        deal.GetProperty("row").GetProperty("stageId").GetGuid().ShouldBe(stages[0].GetProperty("id").GetGuid());
        deal.GetProperty("row").GetProperty("ownerEmployeeId").GetGuid().ShouldBe(org.Requester);
        deal.GetProperty("leadId").GetGuid().ShouldBe(leadId);
        deal.GetProperty("contacts").EnumerateArray().Select(contact => contact.GetProperty("email").GetString()).ShouldContain("priya@" + domain);
        (await rep.GetFromJsonAsync<JsonElement>($"/api/v1/crm/leads/{leadId}", Ct)).GetProperty("row").GetProperty("status").GetString().ShouldBe("Converted");
        (await CoreHrApi.ErrorCodeAsync(await rep.PostAsJsonAsync($"/api/v1/crm/leads/{leadId}/status", new { Status = "Contacted" }, Ct))).ShouldBe("CRM_LEAD_CLOSED");

        JsonElement moved = await OkAsync(await rep.PostAsJsonAsync($"/api/v1/crm/deals/{dealId}/stage", new { StageId = third }, Ct));
        moved.GetProperty("row").GetProperty("probability").GetInt32().ShouldBe(stages[2].GetProperty("probability").GetInt32());

        // Another rep with Own scope neither lists nor opens it.
        using HttpClient other = await RepAsync(factory, org.Manager);
        (await other.GetFromJsonAsync<JsonElement>("/api/v1/crm/deals", Ct)).GetProperty("items").EnumerateArray().Select(item => item.GetProperty("id").GetGuid()).ShouldNotContain(dealId);
        (await other.GetAsync($"/api/v1/crm/deals/{dealId}", Ct)).StatusCode.ShouldBe(HttpStatusCode.NotFound);

        JsonElement won = await OkAsync(await rep.PostAsJsonAsync($"/api/v1/crm/deals/{dealId}/win", new { }, Ct));
        won.GetProperty("row").GetProperty("stageKind").GetString().ShouldBe("Won");
        won.GetProperty("companyLifecycle").GetString().ShouldBe("Customer");
        won.GetProperty("handover").GetProperty("status").GetString().ShouldBe("Draft");
        (await CoreHrApi.ErrorCodeAsync(await rep.PostAsJsonAsync($"/api/v1/crm/deals/{dealId}/stage", new { StageId = stages.Single(stage => stage.GetProperty("kind").GetString() == "Lost").GetProperty("id").GetGuid() }, Ct))).ShouldBe("CRM_DEAL_CLOSE");

        JsonElement prefill = await rep.GetFromJsonAsync<JsonElement>($"/api/v1/crm/deals/{dealId}/booking-prefill", Ct);
        prefill.GetProperty("customerName").GetString().ShouldBe(company.GetProperty("row").GetProperty("name").GetString());
        prefill.GetProperty("value").GetDecimal().ShouldBe(4_200_000m);
        prefill.GetProperty("ownerEmployeeId").GetGuid().ShouldBe(org.Requester);

        JsonElement home = await rep.GetFromJsonAsync<JsonElement>("/api/v1/crm/home", Ct);
        home.GetProperty("wonCountThisQuarter").GetInt32().ShouldBeGreaterThanOrEqualTo(1);
        (await rep.GetFromJsonAsync<JsonElement>("/api/v1/crm/deals/feed", Ct)).EnumerateArray().Select(item => item.GetProperty("text").GetString()).ShouldContain("Marked the deal won");
    }

    [Fact]
    public async Task An_estimate_prices_the_proposal_and_a_discount_goes_through_approval_before_it_is_sent()
    {
        using HttpClient admin = await factory.CreateAdminClientAsync();
        TestOrg org = await PlatformServicesApi.OrgAsync(admin);
        JsonElement company = await CompanyAsync(admin, "Bluepeak " + CoreHrApi.Unique("H"), null, org.Requester, "Bengaluru");
        Guid companyId = company.GetProperty("row").GetProperty("id").GetGuid();
        Guid dealId = (await OkAsync(await admin.PostAsJsonAsync("/api/v1/crm/deals", Deal("Patient app", companyId, org.Requester, 2_800_000m), Ct))).GetProperty("row").GetProperty("id").GetGuid();

        JsonElement request = await OkAsync(await admin.PostAsJsonAsync("/api/v1/crm/presales", new { DealId = dealId, Title = "Architecture review", Requirements = "Offline booking", Priority = "High", OwnerEmployeeId = org.Manager }, Ct));
        request.GetProperty("row").GetProperty("status").GetString().ShouldBe("Assigned");

        JsonElement estimate = await OkAsync(await admin.PostAsJsonAsync("/api/v1/crm/estimates", new
        {
            DealId = dealId, ContingencyPercent = 10m, MarginPercent = 25m,
            Lines = new[] { new { Role = "Architect", Hours = 80m, Rate = 3200m }, new { Role = "Developer", Hours = 640m, Rate = 1600m } },
        }, Ct));
        Guid estimateId = estimate.GetProperty("row").GetProperty("id").GetGuid();
        estimate.GetProperty("row").GetProperty("price").GetDecimal().ShouldBe(1_760_000m);
        JsonElement submitted = await OkAsync(await admin.PostAsJsonAsync($"/api/v1/crm/estimates/{estimateId}/submit", new { }, Ct));
        submitted.GetProperty("row").GetProperty("status").GetString().ShouldBeOneOf("Approved", "Submitted");
        (await CoreHrApi.ErrorCodeAsync(await admin.PutAsJsonAsync($"/api/v1/crm/estimates/{estimateId}", new { DealId = dealId, ContingencyPercent = 0m, MarginPercent = 0m, Lines = new[] { new { Role = "Dev", Hours = 1m, Rate = 1m } } }, Ct)))
            .ShouldBe("CRM_ESTIMATE_LOCKED");

        // Within the 10% limit the owner's own approval is enough; the price comes from the estimate.
        JsonElement proposal = await OkAsync(await admin.PostAsJsonAsync("/api/v1/crm/proposals", new
        {
            DealId = dealId, Title = "Patient app rebuild", EstimateId = estimateId, GrossAmount = 1m, DiscountPercent = 5m, ValidUntil = Iso(DateOnly.FromDateTime(DateTime.UtcNow).AddDays(30)), Scope = "Rebuild",
        }, Ct));
        Guid proposalId = proposal.GetProperty("row").GetProperty("id").GetGuid();
        proposal.GetProperty("row").GetProperty("gross").GetDecimal().ShouldBe(1_760_000m);
        proposal.GetProperty("row").GetProperty("needsApproval").GetBoolean().ShouldBeFalse();
        (await CoreHrApi.ErrorCodeAsync(await admin.PostAsJsonAsync($"/api/v1/crm/proposals/{proposalId}/sent", new { }, Ct))).ShouldBe("CRM_PROPOSAL_SEND");
        (await OkAsync(await admin.PostAsJsonAsync($"/api/v1/crm/proposals/{proposalId}/submit", new { }, Ct))).GetProperty("row").GetProperty("status").GetString().ShouldBe("Approved");
        await OkAsync(await admin.PostAsJsonAsync($"/api/v1/crm/proposals/{proposalId}/sent", new { }, Ct));

        // A new version with a bigger discount needs approval, and goes to Workflow.
        JsonElement second = await OkAsync(await admin.PostAsJsonAsync($"/api/v1/crm/proposals/{proposalId}/revise", new { }, Ct));
        second.GetProperty("row").GetProperty("version").GetInt32().ShouldBe(2);
        Guid secondId = second.GetProperty("row").GetProperty("id").GetGuid();
        JsonElement bigger = await OkAsync(await admin.PutAsJsonAsync($"/api/v1/crm/proposals/{secondId}", new
        {
            DealId = dealId, Title = "Patient app rebuild", EstimateId = estimateId, GrossAmount = 0m, DiscountPercent = 15m, ValidUntil = Iso(DateOnly.FromDateTime(DateTime.UtcNow).AddDays(30)),
        }, Ct));
        bigger.GetProperty("row").GetProperty("needsApproval").GetBoolean().ShouldBeTrue();
        bigger.GetProperty("row").GetProperty("net").GetDecimal().ShouldBe(1_496_000m);
        string status = (await OkAsync(await admin.PostAsJsonAsync($"/api/v1/crm/proposals/{secondId}/submit", new { }, Ct))).GetProperty("row").GetProperty("status").GetString()!;
        status.ShouldBeOneOf("InReview", "Approved");

        JsonElement detail = await admin.GetFromJsonAsync<JsonElement>($"/api/v1/crm/deals/{dealId}", Ct);
        detail.GetProperty("proposals").GetArrayLength().ShouldBe(2);
        detail.GetProperty("presales").GetArrayLength().ShouldBe(1);
    }

    [Fact]
    public async Task An_import_is_checked_row_by_row_before_anything_is_written_and_duplicates_merge()
    {
        using HttpClient admin = await factory.CreateAdminClientAsync();
        string tag = CoreHrApi.Unique("I");
        string known = tag.ToLowerInvariant() + "-known.example";
        Guid knownId = (await CompanyAsync(admin, "Known " + tag, known)).GetProperty("row").GetProperty("id").GetGuid();
        string csv =
            "Company Name,Website,HQ City,First Name,Last Name,Title,Email\n" +
            $"Fresh {tag},{tag.ToLowerInvariant()}-fresh.example,Pune,Asha,Menon,CTO,asha@{tag.ToLowerInvariant()}-fresh.example\n" +
            $"Known {tag} Ltd,{known},Mumbai,Neha,Gupta,Risk Head,neha@{known}\n" +
            $"Fresh {tag},{tag.ToLowerInvariant()}-fresh.example,Pune,Ravi,Kumar,CIO,ravi@{tag.ToLowerInvariant()}-fresh.example\n" +
            ",,,,,,nobody@nowhere.example\n";

        async Task<JsonElement> RunAsync(bool apply)
        {
            using var file = new ByteArrayContent(Encoding.UTF8.GetBytes(csv));
            file.Headers.ContentType = new MediaTypeHeaderValue("text/csv");
            using var form = new MultipartFormDataContent
            {
                { file, "file", "prospects.csv" },
                { new StringContent(JsonSerializer.Serialize(new Dictionary<string, string> { ["Company Name"] = "company", ["Website"] = "website", ["HQ City"] = "city", ["First Name"] = "firstName", ["Last Name"] = "lastName", ["Title"] = "title", ["Email"] = "email" })), "mapping" },
                { new StringContent(apply ? "true" : "false"), "apply" },
            };
            return await OkAsync(await admin.PostAsync("/api/v1/crm/imports", form, Ct));
        }

        JsonElement check = await RunAsync(apply: false);
        check.GetProperty("applied").GetBoolean().ShouldBeFalse();
        (check.GetProperty("created").GetInt32(), check.GetProperty("matched").GetInt32(), check.GetProperty("repeated").GetInt32(), check.GetProperty("errors").GetInt32())
            .ShouldBe((1, 1, 1, 1));
        (await admin.GetFromJsonAsync<JsonElement>($"/api/v1/crm/companies?q=Fresh {tag}", Ct)).GetProperty("items").GetArrayLength().ShouldBe(0, "a check writes nothing");

        JsonElement applied = await RunAsync(apply: true);
        applied.GetProperty("contactsAdded").GetInt32().ShouldBe(3);
        JsonElement fresh = (await admin.GetFromJsonAsync<JsonElement>($"/api/v1/crm/companies?q=Fresh {tag}", Ct)).GetProperty("items").EnumerateArray().Single();
        fresh.GetProperty("contacts").GetInt32().ShouldBe(2);
        (await admin.GetFromJsonAsync<JsonElement>($"/api/v1/crm/companies/{knownId}", Ct)).GetProperty("contacts").GetArrayLength().ShouldBe(1);

        // Two companies with the same name and no website are offered for merging.
        Guid first = (await CompanyAsync(admin, "Sunrise " + tag + " Traders", null)).GetProperty("row").GetProperty("id").GetGuid();
        Guid second = (await CompanyAsync(admin, "Sunrise " + tag + " Traders Pvt Ltd", null)).GetProperty("row").GetProperty("id").GetGuid();
        await OkAsync(await admin.PostAsJsonAsync($"/api/v1/crm/companies/{second}/contacts", new { Name = "Vik Rao", Email = $"vik@{tag.ToLowerInvariant()}.example" }, Ct));
        JsonElement pairs = await admin.GetFromJsonAsync<JsonElement>("/api/v1/crm/companies/duplicates", Ct);
        pairs.EnumerateArray().ShouldContain(pair => pair.GetProperty("first").GetProperty("id").GetGuid() == first && pair.GetProperty("second").GetProperty("id").GetGuid() == second);
        JsonElement merged = await OkAsync(await admin.PostAsJsonAsync($"/api/v1/crm/companies/{first}/merge/{second}", new { }, Ct));
        merged.GetProperty("contacts").GetArrayLength().ShouldBe(1);
        (await admin.GetAsync($"/api/v1/crm/companies/{second}", Ct)).StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task A_customer_ticket_takes_its_deadlines_from_the_sla_and_counts_against_health()
    {
        using HttpClient admin = await factory.CreateAdminClientAsync();
        JsonElement company = await CompanyAsync(admin, "Silverline " + CoreHrApi.Unique("S"), null);
        Guid companyId = company.GetProperty("row").GetProperty("id").GetGuid();
        await OkAsync(await admin.PutAsJsonAsync($"/api/v1/crm/companies/{companyId}", new { Name = company.GetProperty("row").GetProperty("name").GetString(), Lifecycle = "Customer" }, Ct));

        JsonElement ticket = await OkAsync(await admin.PostAsJsonAsync("/api/v1/crm/tickets", new { CompanyId = companyId, Subject = "SSO fails for agents", Priority = "Urgent" }, Ct));
        DateTime opened = ticket.GetProperty("openedAt").GetDateTime();
        (ticket.GetProperty("responseDueAt").GetDateTime() - opened).ShouldBe(TimeSpan.FromMinutes(30));
        (ticket.GetProperty("resolveDueAt").GetDateTime() - opened).ShouldBe(TimeSpan.FromHours(4));
        ticket.GetProperty("code").GetString()!.ShouldStartWith("T-");

        JsonElement health = (await admin.GetFromJsonAsync<JsonElement>("/api/v1/crm/health", Ct)).EnumerateArray().Single(row => row.GetProperty("companyId").GetGuid() == companyId);
        health.GetProperty("openTickets").GetInt32().ShouldBe(1);
        health.GetProperty("score").GetInt32().ShouldBe(70, "an open ticket and no activity");

        JsonElement answered = await OkAsync(await admin.PostAsJsonAsync($"/api/v1/crm/tickets/{ticket.GetProperty("id").GetGuid()}/status", new { Status = "Resolved" }, Ct));
        answered.GetProperty("firstResponseAt").ValueKind.ShouldBe(JsonValueKind.String);
        answered.GetProperty("breached").GetBoolean().ShouldBeFalse();
    }
}
