using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Gggs.BuildingBlocks.Security;
using Shouldly;
using static Gggs.Api.IntegrationTests.DeliveryApi;
using static Gggs.Api.IntegrationTests.PlatformServicesApi;

namespace Gggs.Api.IntegrationTests;

[Collection(nameof(ApiCollection))]
public sealed class CheckInTests(PeopleOsApiFactory factory)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static object Answers(Guid project, string done = "Finished the payment retry API.") => new
    {
        ProjectId = project,
        Done = done,
        Next = "Refund webhooks.",
        Blockers = "Test environment was down.",
        NeedsHelp = true,
        Mood = 5,
        Workload = "AboutRight",
    };

    private static JsonElement ProjectIn(JsonElement mine, Guid project)
        => mine.GetProperty("projects").EnumerateArray().Single(row => row.GetProperty("projectId").GetGuid() == project);

    private Task<HttpClient> ResourceAsync(Guid employee)
        => factory.CreateScopedUserClientAsync(Email("resource"), employee, (Permissions.Self.CheckInSubmit, DataScope.Own), (Permissions.Project.View, DataScope.Own));

    private Task<HttpClient> ReviewerAsync(Guid employee)
        => factory.CreateScopedUserClientAsync(Email("pm"), employee, (Permissions.Project.View, DataScope.Own), (Permissions.Project.CheckInReview, DataScope.Own));

    [Fact]
    public async Task A_resource_checks_in_the_PM_rates_it_and_the_resource_sees_the_feedback()
    {
        using HttpClient admin = await factory.CreateAdminClientAsync();
        TestOrg org = await OrgAsync(admin);
        Guid project = (await CreateProjectAsync(admin, Project(managerId: org.Manager))).GetProperty("id").GetGuid();
        await AddMemberAsync(admin, project, org.Requester);
        using HttpClient resource = await ResourceAsync(org.Requester);
        using HttpClient pm = await ReviewerAsync(org.Manager);

        // Every project uses check-ins; this one weekly.
        JsonElement settings = await OkAsync(await admin.PutAsJsonAsync($"/api/v1/projects/{project}/check-in-cadence", new { Cadence = "Weekly" }, Ct));
        settings.GetProperty("projects").EnumerateArray().Single(item => item.GetProperty("projectId").GetGuid() == project)
            .GetProperty("effectiveCadence").GetString().ShouldBe("Weekly");
        JsonElement mine = await resource.GetFromJsonAsync<JsonElement>("/api/v1/me/check-ins", Ct);
        ProjectIn(mine, project).GetProperty("cadence").GetString().ShouldBe("Weekly");

        mine = await OkAsync(await resource.PostAsJsonAsync("/api/v1/me/check-ins", Answers(project), Ct));
        JsonElement current = ProjectIn(mine, project).GetProperty("current");
        current.GetProperty("status").GetString().ShouldBe("Submitted");
        current.GetProperty("mood").GetInt32().ShouldBe(5);

        // Sending again before the review changes the same check-in.
        mine = await OkAsync(await resource.PostAsJsonAsync("/api/v1/me/check-ins", Answers(project, "Finished the retry API and its tests."), Ct));
        ProjectIn(mine, project).GetProperty("current").GetProperty("done").GetString().ShouldBe("Finished the retry API and its tests.");

        // The project manager sees it, with the blocker, and must rate a weekly check-in.
        JsonElement list = await pm.GetFromJsonAsync<JsonElement>("/api/v1/projects/check-ins/review", Ct);
        JsonElement item = list.GetProperty("items").EnumerateArray().Single(entry => entry.GetProperty("projectId").GetGuid() == project && entry.GetProperty("status").GetString() == "Submitted");
        item.GetProperty("needsHelp").GetBoolean().ShouldBeTrue();
        item.GetProperty("ratingRequired").GetBoolean().ShouldBeTrue();
        item.GetProperty("canReview").GetBoolean().ShouldBeTrue();
        Guid checkIn = item.GetProperty("id").GetGuid();

        HttpResponseMessage ackOnly = await pm.PostAsJsonAsync($"/api/v1/projects/check-ins/{checkIn}/acknowledge", new { Feedback = "Seen" }, Ct);
        ackOnly.StatusCode.ShouldBe(HttpStatusCode.UnprocessableEntity);

        JsonElement reviewed = await OkAsync(await pm.PostAsJsonAsync($"/api/v1/projects/check-ins/{checkIn}/review", new
        {
            Rating = 3,
            Delivery = 3,
            Quality = 4,
            Communication = 3,
            Ownership = 3,
            Fit = "NeedsSupport",
            Feedback = "The retry API slipped two days. Share a plan first.",
            PrivateNote = "Estimates are optimistic.",
        }, Ct));
        reviewed.GetProperty("status").GetString().ShouldBe("Reviewed");
        reviewed.GetProperty("privateNote").GetString().ShouldBe("Estimates are optimistic.");

        // The resource sees the rating and feedback, never the private note, and can no longer change it.
        mine = await resource.GetFromJsonAsync<JsonElement>("/api/v1/me/check-ins", Ct);
        JsonElement feedback = mine.GetProperty("feedback").EnumerateArray().First(entry => entry.GetProperty("projectId").GetGuid() == project);
        feedback.GetProperty("rating").GetInt32().ShouldBe(3);
        feedback.GetProperty("fit").GetString().ShouldBe("NeedsSupport");
        (feedback.TryGetProperty("privateNote", out JsonElement note) && note.ValueKind != JsonValueKind.Null).ShouldBeFalse();
        (await resource.PostAsJsonAsync("/api/v1/me/check-ins", Answers(project), Ct)).StatusCode.ShouldBe(HttpStatusCode.UnprocessableEntity);

        // Resource performance: the self-assessment of 5 against a rating of 3 is a perception gap.
        JsonElement performance = await pm.GetFromJsonAsync<JsonElement>("/api/v1/projects/check-ins/performance", Ct);
        JsonElement person = performance.GetProperty("people").EnumerateArray().Single(entry => entry.GetProperty("projectId").GetGuid() == project);
        person.GetProperty("employeeId").GetGuid().ShouldBe(org.Requester);
        person.GetProperty("fit").GetString().ShouldBe("NeedsSupport");
        string[] signals = [.. person.GetProperty("signals").EnumerateArray().Select(signal => signal.GetString()!)];
        signals.ShouldContain("PerceptionGap");
        signals.ShouldContain("NeedsSupport");
        performance.GetProperty("projects").EnumerateArray().Single(entry => entry.GetProperty("projectId").GetGuid() == project).GetProperty("fitConcerns").GetInt32().ShouldBe(1);
    }

    [Fact]
    public async Task People_cannot_review_their_own_check_in_or_projects_they_do_not_run()
    {
        using HttpClient admin = await factory.CreateAdminClientAsync();
        TestOrg org = await OrgAsync(admin);
        Guid project = (await CreateProjectAsync(admin, Project(managerId: org.Manager))).GetProperty("id").GetGuid();
        await AddMemberAsync(admin, project, org.Requester);
        await OkAsync(await admin.PutAsJsonAsync($"/api/v1/projects/{project}/check-in-cadence", new { Cadence = "Weekly" }, Ct));
        using HttpClient resource = await ResourceAsync(org.Requester);
        await OkAsync(await resource.PostAsJsonAsync("/api/v1/me/check-ins", Answers(project), Ct));

        using HttpClient outsider = await ReviewerAsync(org.Finance);
        JsonElement list = await outsider.GetFromJsonAsync<JsonElement>("/api/v1/projects/check-ins/review", Ct);
        list.GetProperty("items").EnumerateArray().Any(entry => entry.GetProperty("projectId").GetGuid() == project).ShouldBeFalse();

        JsonElement mine = await resource.GetFromJsonAsync<JsonElement>("/api/v1/me/check-ins", Ct);
        Guid checkIn = ProjectIn(mine, project).GetProperty("current").GetProperty("id").GetGuid();
        (await outsider.PostAsJsonAsync($"/api/v1/projects/check-ins/{checkIn}/review", new { Rating = 4, Fit = "GoodFit" }, Ct)).StatusCode.ShouldBe(HttpStatusCode.NotFound);
        (await resource.PostAsJsonAsync($"/api/v1/projects/check-ins/{checkIn}/review", new { Rating = 5, Fit = "StrongFit" }, Ct)).StatusCode.ShouldBe(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task Settings_save_and_a_project_can_set_its_own_cadence()
    {
        using HttpClient admin = await factory.CreateAdminClientAsync();
        JsonElement before = await admin.GetFromJsonAsync<JsonElement>("/api/v1/projects/check-ins/settings", Ct);
        JsonElement rules = before.GetProperty("rules");
        rules.GetProperty("defaultCadence").GetString().ShouldBe("Weekly");

        Dictionary<string, object?> changed = JsonSerializer.Deserialize<Dictionary<string, object?>>(rules.GetRawText())!;
        changed["askWorkload"] = false;
        changed["flagAfterMissed"] = 3;
        JsonElement saved = await OkAsync(await admin.PutAsJsonAsync("/api/v1/projects/check-ins/settings", changed, Ct));
        saved.GetProperty("rules").GetProperty("askWorkload").GetBoolean().ShouldBeFalse();
        saved.GetProperty("rules").GetProperty("flagAfterMissed").GetInt32().ShouldBe(3);

        changed["flagAfterMissed"] = 0;
        (await admin.PutAsJsonAsync("/api/v1/projects/check-ins/settings", changed, Ct)).StatusCode.ShouldBe(HttpStatusCode.UnprocessableEntity);

        // Back as it was, for the other tests sharing this organisation.
        await OkAsync(await admin.PutAsJsonAsync("/api/v1/projects/check-ins/settings", JsonSerializer.Deserialize<Dictionary<string, object?>>(rules.GetRawText()), Ct));

        TestOrg org = await OrgAsync(admin);
        Guid project = (await CreateProjectAsync(admin, Project(managerId: org.Manager))).GetProperty("id").GetGuid();
        await AddMemberAsync(admin, project, org.Requester);
        await OkAsync(await admin.PutAsJsonAsync($"/api/v1/projects/{project}/check-in-cadence", new { Cadence = "Daily" }, Ct));

        JsonElement view = await admin.GetFromJsonAsync<JsonElement>("/api/v1/projects/check-ins/settings", Ct);
        JsonElement row = view.GetProperty("projects").EnumerateArray().Single(item => item.GetProperty("projectId").GetGuid() == project);
        row.GetProperty("cadence").GetString().ShouldBe("Daily");
        row.GetProperty("effectiveCadence").GetString().ShouldBe("Daily");

        await OkAsync(await admin.PutAsJsonAsync($"/api/v1/projects/{project}/check-in-cadence", new { Cadence = (string?)null }, Ct));
        view = await admin.GetFromJsonAsync<JsonElement>("/api/v1/projects/check-ins/settings", Ct);
        view.GetProperty("projects").EnumerateArray().Single(item => item.GetProperty("projectId").GetGuid() == project)
            .GetProperty("effectiveCadence").GetString().ShouldBe("Weekly");
    }
}
