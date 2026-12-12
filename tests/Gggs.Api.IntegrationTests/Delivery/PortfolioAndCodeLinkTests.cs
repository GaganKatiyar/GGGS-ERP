using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Gggs.BuildingBlocks.Security;
using Shouldly;
using static Gggs.Api.IntegrationTests.DeliveryApi;
using static Gggs.Api.IntegrationTests.PlatformServicesApi;

namespace Gggs.Api.IntegrationTests;

[Collection(nameof(ApiCollection))]
public sealed class PortfolioAndCodeLinkTests(PeopleOsApiFactory factory)
{
    private const string Secret = "a-long-enough-shared-secret";
    private const string OrganisationCode = PeopleOsApiFactory.CustomerCode;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static object Body(string billing, Guid manager, Guid? clientId = null, string currency = "INR") => new
    {
        Code = "Q" + Guid.NewGuid().ToString("N")[..8].ToUpperInvariant(),
        Name = "Project " + CoreHrApi.Unique("N"),
        Type = "Implementation",
        ClientId = clientId,
        ProjectManagerEmployeeId = manager,
        StartDate = Iso(Today.AddDays(-60)),
        EndDate = Iso(Today.AddDays(120)),
        Priority = "High",
        BillingType = billing,
        Currency = currency,
        Confidentiality = "Internal",
        Methodology = "Agile",
    };

    // ----- Code links: who may send ---------------------------------------------------------------

    private static async Task<Guid> ConnectionAsync(HttpClient admin, string adapter = "github", bool active = true)
        => (await OkAsync(await admin.PostAsJsonAsync("/api/v1/integrations/connections", new { AdapterKey = adapter, Name = adapter + " " + CoreHrApi.Unique("C"), Settings = new Dictionary<string, string> { ["secret"] = Secret }, IsActive = active }, Ct))).GetProperty("id").GetGuid();

    private static HttpRequestMessage GitHubRequest(Guid connection, string eventName, string json, string? secret = Secret, string organisation = OrganisationCode)
    {
        byte[] body = Encoding.UTF8.GetBytes(json);
        var request = new HttpRequestMessage(HttpMethod.Post, $"/api/v1/webhooks/git/{organisation}/{connection}") { Content = new ByteArrayContent(body) };
        request.Content.Headers.ContentType = new MediaTypeHeaderValue("application/json");
        request.Headers.Add("X-GitHub-Event", eventName);
        if (secret is not null)
        {
            request.Headers.Add("X-Hub-Signature-256", "sha256=" + Convert.ToHexStringLower(HMACSHA256.HashData(Encoding.UTF8.GetBytes(secret), body)));
        }

        return request;
    }

    private static string Push(string code, string sha = "abc123") => JsonSerializer.Serialize(new
    {
        @ref = "refs/heads/main",
        commits = new[] { new { id = sha, message = $"{code} fix the total\n\nDetail.", url = $"https://github.com/acme/app/commit/{sha}", timestamp = "2026-11-02T09:00:00Z", author = new { name = "Asha" } } },
    });

    private async Task<(Guid Project, Guid Task, string Code)> TaskAsync(HttpClient admin)
    {
        TestOrg org = await OrgAsync(admin);
        Guid project = (await CreateProjectAsync(admin, Body("TimeAndMaterial", org.Manager))).GetProperty("id").GetGuid();
        JsonElement task = await CreateTaskAsync(admin, project, NewTask("Fix the total"));
        return (project, task.GetProperty("id").GetGuid(), task.GetProperty("code").GetString()!);
    }

    private static async Task<JsonElement[]> LinksAsync(HttpClient client, Guid project, Guid task)
        => [.. (await client.GetFromJsonAsync<JsonElement>($"/api/v1/projects/{project}/tasks/{task}/conversation", Ct)).GetProperty("codeLinks").EnumerateArray()];

    [Fact]
    public async Task ASignedPush_LinksTheCommitToTheTaskItNames_WithNoSignIn()
    {
        using HttpClient admin = await factory.CreateAdminClientAsync();
        (Guid project, Guid task, string code) = await TaskAsync(admin);
        Guid connection = await ConnectionAsync(admin);
        using HttpClient outside = factory.CreateClient();

        JsonElement answer = await OkAsync(await outside.SendAsync(GitHubRequest(connection, "push", Push(code)), Ct));

        answer.GetProperty("linked").GetInt32().ShouldBe(1);
        JsonElement link = (await LinksAsync(admin, project, task)).Single();
        link.GetProperty("kind").GetString().ShouldBe("Commit");
        link.GetProperty("provider").GetString().ShouldBe("github");
        link.GetProperty("title").GetString().ShouldBe($"{code} fix the total");
        link.GetProperty("url").GetString().ShouldBe("https://github.com/acme/app/commit/abc123");
        link.GetProperty("author").GetString().ShouldBe("Asha");
    }

    [Fact]
    public async Task AnythingUnsigned_OrSignedWrongly_IsRefused_AndChangesNothing()
    {
        using HttpClient admin = await factory.CreateAdminClientAsync();
        (Guid project, Guid task, string code) = await TaskAsync(admin);
        Guid connection = await ConnectionAsync(admin);
        using HttpClient outside = factory.CreateClient();

        (await outside.SendAsync(GitHubRequest(connection, "push", Push(code), secret: null), Ct)).StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
        (await outside.SendAsync(GitHubRequest(connection, "push", Push(code), secret: "the-wrong-secret-entirely"), Ct)).StatusCode.ShouldBe(HttpStatusCode.Unauthorized);

        (await LinksAsync(admin, project, task)).ShouldBeEmpty();
    }

    [Fact]
    public async Task EveryWayOfGettingItWrong_LooksTheSame_SoNothingCanBeProbed()
    {
        using HttpClient admin = await factory.CreateAdminClientAsync();
        (_, _, string code) = await TaskAsync(admin);
        Guid inactive = await ConnectionAsync(admin, active: false);
        Guid notCode = (await OkAsync(await admin.PostAsJsonAsync("/api/v1/integrations/connections", new { AdapterKey = "webhook", Name = "Other " + CoreHrApi.Unique("C"), Settings = new Dictionary<string, string> { ["url"] = "https://example.com/hook", ["secret"] = Secret } }, Ct))).GetProperty("id").GetGuid();
        Guid good = await ConnectionAsync(admin);
        using HttpClient outside = factory.CreateClient();

        (await outside.SendAsync(GitHubRequest(Guid.NewGuid(), "push", Push(code)), Ct)).StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
        (await outside.SendAsync(GitHubRequest(good, "push", Push(code), organisation: "no-such-organisation"), Ct)).StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
        (await outside.SendAsync(GitHubRequest(inactive, "push", Push(code)), Ct)).StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
        (await outside.SendAsync(GitHubRequest(notCode, "push", Push(code)), Ct)).StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task TheSameDelivery_Twice_LinksOnce_AndAPullRequestKeepsUp()
    {
        using HttpClient admin = await factory.CreateAdminClientAsync();
        (Guid project, Guid task, string code) = await TaskAsync(admin);
        Guid connection = await ConnectionAsync(admin);
        using HttpClient outside = factory.CreateClient();

        await OkAsync(await outside.SendAsync(GitHubRequest(connection, "push", Push(code)), Ct));
        (await OkAsync(await outside.SendAsync(GitHubRequest(connection, "push", Push(code)), Ct))).GetProperty("linked").GetInt32().ShouldBe(0);
        (await LinksAsync(admin, project, task)).Length.ShouldBe(1);

        string Pull(string state, bool merged) => JsonSerializer.Serialize(new { repository = new { full_name = "acme/app" }, pull_request = new { number = 7, title = $"{code} checkout", state, merged, html_url = "https://github.com/acme/app/pull/7", user = new { login = "asha" }, updated_at = "2026-11-02T09:00:00Z" } });
        await OkAsync(await outside.SendAsync(GitHubRequest(connection, "pull_request", Pull("open", false)), Ct));
        await OkAsync(await outside.SendAsync(GitHubRequest(connection, "pull_request", Pull("closed", true)), Ct));

        JsonElement[] links = await LinksAsync(admin, project, task);
        links.Length.ShouldBe(2);
        links.Single(link => link.GetProperty("kind").GetString() == "PullRequest").GetProperty("state").GetString().ShouldBe("merged");
    }

    [Fact]
    public async Task ACodeNoTaskHas_OrABadLink_DoesNoHarm()
    {
        using HttpClient admin = await factory.CreateAdminClientAsync();
        (Guid project, Guid task, string code) = await TaskAsync(admin);
        Guid connection = await ConnectionAsync(admin);
        using HttpClient outside = factory.CreateClient();

        (await OkAsync(await outside.SendAsync(GitHubRequest(connection, "push", Push("NOSUCHTHING-99")), Ct))).GetProperty("linked").GetInt32().ShouldBe(0);
        (await OkAsync(await outside.SendAsync(GitHubRequest(connection, "ping", """{"zen":"hello"}"""), Ct))).GetProperty("linked").GetInt32().ShouldBe(0);
        (await outside.SendAsync(GitHubRequest(connection, "push", "not json"), Ct)).StatusCode.ShouldBe(HttpStatusCode.BadRequest);

        string sneaky = JsonSerializer.Serialize(new { commits = new[] { new { id = "evil", message = $"{code} <script>alert(1)</script>", url = "javascript:alert(1)" } } });
        await OkAsync(await outside.SendAsync(GitHubRequest(connection, "push", sneaky), Ct));
        (await LinksAsync(admin, project, task)).Single().TryGetProperty("url", out _).ShouldBeFalse("only a web address may become a link");
    }

    [Fact]
    public async Task AzureDevOps_UsesTheSecretAsItsPassword()
    {
        using HttpClient admin = await factory.CreateAdminClientAsync();
        (Guid project, Guid task, string code) = await TaskAsync(admin);
        Guid connection = await ConnectionAsync(admin, "azure-devops");
        using HttpClient outside = factory.CreateClient();
        string json = JsonSerializer.Serialize(new
        {
            eventType = "git.push",
            resource = new { repository = new { remoteUrl = "https://dev.azure.com/acme/_git/app" }, commits = new[] { new { commitId = "abc", comment = $"{code} fix", author = new { name = "Asha", date = "2026-11-02T09:00:00Z" } } } },
        });

        HttpRequestMessage Send(string password)
        {
            var request = new HttpRequestMessage(HttpMethod.Post, $"/api/v1/webhooks/git/{OrganisationCode}/{connection}") { Content = new StringContent(json, Encoding.UTF8, "application/json") };
            request.Headers.Authorization = new AuthenticationHeaderValue("Basic", Convert.ToBase64String(Encoding.UTF8.GetBytes("azure:" + password)));
            return request;
        }

        (await outside.SendAsync(Send("wrong"), Ct)).StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
        await OkAsync(await outside.SendAsync(Send(Secret), Ct));

        (await LinksAsync(admin, project, task)).Single().GetProperty("url").GetString().ShouldBe("https://dev.azure.com/acme/_git/app/commit/abc");
    }

    [Fact]
    public async Task TheSetupPage_GivesTheAddress_AndNeverTheSecret()
    {
        using HttpClient admin = await factory.CreateAdminClientAsync();
        Guid connection = await ConnectionAsync(admin);

        HttpResponseMessage response = await admin.GetAsync("/api/v1/projects/code-links/setup", Ct);
        string text = await response.Content.ReadAsStringAsync(Ct);

        text.ShouldContain($"/api/v1/webhooks/git/{OrganisationCode}/{connection}");
        text.ShouldNotContain(Secret);
    }

    // ----- Portfolio ------------------------------------------------------------------------------

    [Fact]
    public async Task TheDashboard_RollsUpByModelClientAndDepartment_WithHealth_AndCurrenciesApart()
    {
        using HttpClient admin = await factory.CreateAdminClientAsync();
        TestOrg org = await OrgAsync(admin);
        JsonElement created = await ClientAsync(admin);
        string clientName = created.GetProperty("client").GetProperty("name").GetString()!;
        Guid usd = (await CreateProjectAsync(admin, Body("Retainer", org.Manager, created.GetProperty("client").GetProperty("id").GetGuid(), "USD"))).GetProperty("id").GetGuid();
        await OkAsync(await admin.PutAsJsonAsync($"/api/v1/project-financials/{usd}/profile", new { RetainerMonthlyFee = 1000m }, Ct));

        JsonElement dashboard = await admin.GetFromJsonAsync<JsonElement>("/api/v1/project-financials/portfolio/dashboard", Ct);

        JsonElement dollars = dashboard.GetProperty("currencies").EnumerateArray().Single(row => row.GetProperty("currency").GetString() == "USD");
        dollars.GetProperty("byModel").EnumerateArray().Single(row => row.GetProperty("label").GetString() == "Retainer").GetProperty("revenue").GetDecimal().ShouldBeGreaterThanOrEqualTo(1000m);
        dollars.GetProperty("byClient").EnumerateArray().ShouldContain(row => row.GetProperty("label").GetString() == clientName);
        dollars.GetProperty("forecast").GetArrayLength().ShouldBe(6);
        dashboard.GetProperty("health").GetProperty("notAssessed").GetInt32().ShouldBeGreaterThan(0);
    }

    [Fact]
    public async Task TheDashboard_ShowsOnlyProjectsTheCallerCanSee()
    {
        using HttpClient admin = await factory.CreateAdminClientAsync();
        TestOrg org = await OrgAsync(admin);
        Guid hidden = (await CreateProjectAsync(admin, Body("Retainer", org.Manager, currency: "EUR"))).GetProperty("id").GetGuid();
        await OkAsync(await admin.PutAsJsonAsync($"/api/v1/project-financials/{hidden}/profile", new { RetainerMonthlyFee = 1000m }, Ct));
        using HttpClient outsider = await factory.CreateScopedUserClientAsync(Email("dash-out"), org.SkipLevel, (Permissions.Project.View, DataScope.Own), (Permissions.Project.FinancialsView, DataScope.Own));

        JsonElement dashboard = await outsider.GetFromJsonAsync<JsonElement>("/api/v1/project-financials/portfolio/dashboard", Ct);

        dashboard.GetProperty("currencies").EnumerateArray().ShouldNotContain(row => row.GetProperty("currency").GetString() == "EUR");
    }

    // ----- Assistants that only draft -------------------------------------------------------------

    private static async Task<JsonElement> AskAsync(HttpClient client, string assistant, string message)
        => await OkAsync(await client.PostAsJsonAsync("/api/v1/ai/conversations", new { Assistant = assistant, Message = message }, Ct));

    [Fact]
    public async Task ATaskBreakdown_IsOnlyAProposal_UntilAPersonApprovesIt()
    {
        using HttpClient admin = await factory.CreateAdminClientAsync();
        (Guid project, _, string code) = await TaskAsync(admin);
        string projectCode = code[..code.LastIndexOf('-')];
        factory.Llm.Reset();
        factory.Llm.ReplyToolUse("draft_task_breakdown", new
        {
            project = projectCode,
            tasks = new object[]
            {
                new { title = "Design the schema", type = "Task", estimatedHours = 8 },
                new { title = "Does re-ranking help?", type = "Experiment", estimatedHours = 16 },
            },
        });
        factory.Llm.ReplyText("Here is a draft for you to approve.");

        JsonElement view = await AskAsync(admin, "projects", "Break down the checkout requirement.");

        JsonElement action = view.GetProperty("actions").EnumerateArray().Single();
        action.GetProperty("status").GetString().ShouldBe("Proposed");
        action.GetProperty("summary").GetString()!.ShouldContain("Design the schema");
        string[] Titles(JsonElement page) => [.. page.GetProperty("items").EnumerateArray().Select(row => row.GetProperty("title").GetString()!)];
        Titles(await admin.GetFromJsonAsync<JsonElement>($"/api/v1/projects/{project}/tasks", Ct)).ShouldNotContain("Design the schema");

        JsonElement approved = await OkAsync(await admin.PostAsync($"/api/v1/ai/actions/{action.GetProperty("id").GetGuid()}/approve", null, Ct));

        approved.GetProperty("status").GetString().ShouldBe("Executed");
        string[] titles = Titles(await admin.GetFromJsonAsync<JsonElement>($"/api/v1/projects/{project}/tasks", Ct));
        titles.ShouldContain("Design the schema");
        titles.ShouldContain("Does re-ranking help?");
    }

    [Fact]
    public async Task SomeoneOffTheProject_CannotGetABreakdownOrItsFacts()
    {
        using HttpClient admin = await factory.CreateAdminClientAsync();
        (Guid _, _, string code) = await TaskAsync(admin);
        TestOrg org = await OrgAsync(admin);
        string projectCode = code[..code.LastIndexOf('-')];
        using HttpClient outsider = await factory.CreateScopedUserClientAsync(
            Email("ai-out"), org.Finance, (Permissions.Ai.AssistantUse, DataScope.Own), (Permissions.Project.View, DataScope.Own), (Permissions.Project.TaskView, DataScope.Own), (Permissions.Project.TaskManage, DataScope.Own));
        factory.Llm.Reset();
        factory.Llm.ReplyToolUse("project_week", new { project = projectCode });
        factory.Llm.ReplyText("I can't see that.");

        await AskAsync(outsider, "projects", "How was the week?");

        string shown = factory.Llm.Requests.Last().Messages[^1].Blocks.OfType<Gggs.Modules.Ai.Application.LlmToolResult>().Single().Content;
        shown.ShouldContain("No project you can see");
    }

    [Fact]
    public async Task TheWeekAndItsRisks_AreReadAsTheUser()
    {
        using HttpClient admin = await factory.CreateAdminClientAsync();
        (Guid project, _, string code) = await TaskAsync(admin);
        string projectCode = code[..code.LastIndexOf('-')];
        await OkAsync(await admin.PostAsJsonAsync($"/api/v1/projects/{project}/tasks", new { Type = "Task", Title = "Overdue work", Priority = "High", DueDate = Iso(Today.AddDays(-3)) }, Ct));
        factory.Llm.Reset();
        factory.Llm.ReplyToolUse("project_risk_signals", new { project = projectCode });
        factory.Llm.ReplyToolUse("project_week", new { project = projectCode });
        factory.Llm.ReplyText("One task is late.");

        await AskAsync(admin, "projects", "What should I worry about?");

        List<string> shown = [.. factory.Llm.Requests.SelectMany(request => request.Messages).SelectMany(message => message.Blocks).OfType<Gggs.Modules.Ai.Application.LlmToolResult>().Select(result => result.Content)];
        shown.ShouldContain(result => result.Contains("Late tasks", StringComparison.Ordinal));
        shown.ShouldContain(result => result.Contains("Overdue work", StringComparison.Ordinal));
    }

    [Fact]
    public async Task ARisk_IsLoggedOnlyOnceApproved()
    {
        using HttpClient admin = await factory.CreateAdminClientAsync();
        (Guid project, _, string code) = await TaskAsync(admin);
        factory.Llm.Reset();
        factory.Llm.ReplyToolUse("raise_project_risk", new { project = code[..code.LastIndexOf('-')], title = "Key person leaving", probability = 4, impact = 9, mitigation = "Pair up" });
        factory.Llm.ReplyText("Drafted.");

        JsonElement action = (await AskAsync(admin, "projects", "Log this risk.")).GetProperty("actions").EnumerateArray().Single();
        action.GetProperty("summary").GetString()!.ShouldContain("impact 5");

        await OkAsync(await admin.PostAsync($"/api/v1/ai/actions/{action.GetProperty("id").GetGuid()}/approve", null, Ct));

        (await admin.GetFromJsonAsync<JsonElement>($"/api/v1/projects/{project}/raid?kind=Risk", Ct)).ToString().ShouldContain("Key person leaving");
    }
}
