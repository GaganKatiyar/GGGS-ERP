using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Gggs.BuildingBlocks.Security;
using Shouldly;
using static Gggs.Api.IntegrationTests.DeliveryApi;
using static Gggs.Api.IntegrationTests.PlatformServicesApi;

namespace Gggs.Api.IntegrationTests;

[Collection(nameof(ApiCollection))]
public sealed class DefaultProjectTests(PeopleOsApiFactory factory)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static async Task<JsonElement[]> EnsureAsync(HttpClient admin)
        => (await OkAsync(await admin.PostAsync("/api/v1/projects/default-projects/ensure", null, Ct))).EnumerateArray().ToArray();

    private static JsonElement RowFor(JsonElement[] rows, Guid? departmentId)
        => rows.First(row => (row.TryGetProperty("departmentId", out JsonElement id) ? id.GetGuid() : (Guid?)null) == departmentId);

    [Fact]
    public async Task EnsuringTwice_CreatesNothingMore()
    {
        using HttpClient admin = await factory.CreateAdminClientAsync();
        Guid department = await CoreHrApi.DepartmentAsync(admin);
        Guid first = RowFor(await EnsureAsync(admin), department).GetProperty("projectId").GetGuid();

        RowFor(await EnsureAsync(admin), department).GetProperty("projectId").GetGuid().ShouldBe(first);
    }

    [Fact]
    public async Task Functions_NeverGetADefaultProject_AndAreNotListed()
    {
        using HttpClient admin = await factory.CreateAdminClientAsync();
        Guid department = await CoreHrApi.DepartmentAsync(admin);
        string functionCode = CoreHrApi.Unique("FN");
        // Asking for one is ignored: a function's people book to their department's project.
        Guid function = await CoreHrApi.CreateAsync(admin, "/api/v1/organizations/departments",
            new { Code = functionCode, Name = "Function " + CoreHrApi.Unique("N"), ParentDepartmentId = department, HasDefaultProject = true });

        JsonElement[] rows = await EnsureAsync(admin);
        RowFor(rows, department).GetProperty("hasDefaultProject").GetBoolean().ShouldBeTrue();
        rows.Any(row => row.TryGetProperty("departmentId", out JsonElement id) && id.GetGuid() == function).ShouldBeFalse();

        JsonElement saved = await admin.GetFromJsonAsync<JsonElement>($"/api/v1/organizations/departments/{function}", Ct);
        saved.GetProperty("hasDefaultProject").GetBoolean().ShouldBeFalse();
        string projectCode = "D_" + functionCode.Replace("-", "", StringComparison.Ordinal);
        (await admin.GetFromJsonAsync<JsonElement>($"/api/v1/projects?type=DepartmentDefault&search={projectCode}&pageSize=200", Ct)).GetProperty("items").EnumerateArray()
            .ShouldNotContain(project => project.GetProperty("code").GetString() == projectCode);
    }

    [Fact]
    public async Task TurningTheDefaultProjectOff_ClosesIt_AndOnAgain_ReopensTheSameOne()
    {
        using HttpClient admin = await factory.CreateAdminClientAsync();
        string code = CoreHrApi.Unique("DEPT");
        string name = "Department " + CoreHrApi.Unique("N");
        Guid department = await CoreHrApi.DepartmentAsync(admin, code: code);
        Guid project = RowFor(await EnsureAsync(admin), department).GetProperty("projectId").GetGuid();

        (await admin.PutAsJsonAsync($"/api/v1/organizations/departments/{department}", new { Code = code, Name = name, HasDefaultProject = false }, Ct)).EnsureSuccessStatusCode();
        JsonElement off = RowFor(await EnsureAsync(admin), department);
        off.GetProperty("hasDefaultProject").GetBoolean().ShouldBeFalse();
        // Its people fall back to the organisation's project.
        (off.TryGetProperty("projectId", out JsonElement fallback) && fallback.GetGuid() == project).ShouldBeFalse();

        (await admin.PutAsJsonAsync($"/api/v1/organizations/departments/{department}", new { Code = code, Name = name, HasDefaultProject = true }, Ct)).EnsureSuccessStatusCode();
        RowFor(await EnsureAsync(admin), department).GetProperty("projectId").GetGuid().ShouldBe(project);
    }

    [Fact]
    public async Task ANewJoiner_HasTheirDepartmentsDefaultProject_WithoutBeingAllocated()
    {
        using HttpClient admin = await factory.CreateAdminClientAsync();
        Guid department = await CoreHrApi.DepartmentAsync(admin);
        // In a function, as most people are: it has no project of its own, so its department's is theirs.
        Guid function = await CoreHrApi.CreateAsync(admin, "/api/v1/organizations/departments",
            new { Code = CoreHrApi.Unique("FN"), Name = "Function " + CoreHrApi.Unique("N"), ParentDepartmentId = department });
        Guid project = RowFor(await EnsureAsync(admin), department).GetProperty("projectId").GetGuid();
        Guid employee = await CoreHrApi.HireAsync(admin, function);

        JsonElement only = (await OkAsync(await admin.GetAsync($"/api/v1/projects/by-employee/{employee}", Ct))).EnumerateArray().ShouldHaveSingleItem();

        only.GetProperty("projectId").GetGuid().ShouldBe(project);
        only.GetProperty("isDefault").GetBoolean().ShouldBeTrue();
        only.GetProperty("allocationPercent").GetInt32().ShouldBe(0);
    }

    [Fact]
    public async Task ItsPeople_SeeTheirDefaultProjectOnTheDashboard_AndOpenIt_ButCannotChangeIt()
    {
        using HttpClient admin = await factory.CreateAdminClientAsync();
        TestOrg org = await OrgAsync(admin);
        Guid elsewhere = await CoreHrApi.DepartmentAsync(admin);
        JsonElement[] rows = await EnsureAsync(admin);
        Guid mine = RowFor(rows, org.Department).GetProperty("projectId").GetGuid();
        Guid other = RowFor(rows, elsewhere).GetProperty("projectId").GetGuid();
        using HttpClient person = await MemberAsync(factory, org.Requester);

        // Asked for by the dashboard only; every other project list and picker stays as it was.
        (await ListedAsync(person, "?includeMyDefault=true")).ShouldBe([mine]);
        (await ListedAsync(person, "?includeMyDefault=true&mine=true")).ShouldBe([mine]);
        (await ListedAsync(person, string.Empty)).ShouldBeEmpty();

        JsonElement detail = await OkAsync(await person.GetAsync($"/api/v1/projects/{mine}", Ct));
        detail.GetProperty("project").GetProperty("id").GetGuid().ShouldBe(mine);
        (await person.GetAsync($"/api/v1/projects/{mine}/tasks", Ct)).StatusCode.ShouldBe(HttpStatusCode.OK);
        (await person.PostAsJsonAsync($"/api/v1/projects/{mine}/tasks", NewTask("Not mine to add"), Ct)).StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        (await person.GetAsync($"/api/v1/projects/{other}", Ct)).StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task CheckingInOnADefaultProject_IsOptional_AndGoesToThePersonsOwnManager()
    {
        using HttpClient admin = await factory.CreateAdminClientAsync();
        TestOrg org = await OrgAsync(admin);
        Guid elsewhere = await CoreHrApi.DepartmentAsync(admin);
        JsonElement[] rows = await EnsureAsync(admin);
        Guid project = RowFor(rows, org.Department).GetProperty("projectId").GetGuid();
        using HttpClient person = await factory.CreateScopedUserClientAsync(Email("person"), org.Requester, (Permissions.Self.CheckInSubmit, DataScope.Own));
        using HttpClient manager = await ReviewerAsync(org.Manager);
        using HttpClient stranger = await ReviewerAsync(org.Deputy);

        // Joined long ago and never checked in, yet nothing is owed: not overdue, not missed, not counted.
        JsonElement before = (await person.GetFromJsonAsync<JsonElement>("/api/v1/me/check-ins", Ct)).GetProperty("projects").EnumerateArray().ShouldHaveSingleItem();
        before.GetProperty("projectId").GetGuid().ShouldBe(project);
        before.GetProperty("optional").GetBoolean().ShouldBeTrue();
        before.GetProperty("pastDue").GetBoolean().ShouldBeFalse();
        before.GetProperty("expected").GetInt32().ShouldBe(0);
        before.GetProperty("periods").EnumerateArray().ShouldAllBe(period => period.GetProperty("state").GetString() == "None");
        (await ReviewItemsAsync(manager, project)).ShouldBeEmpty();

        JsonElement after = (await OkAsync(await person.PostAsJsonAsync("/api/v1/me/check-ins", Answers(project), Ct))).GetProperty("projects").EnumerateArray().ShouldHaveSingleItem();
        after.GetProperty("current").GetProperty("status").GetString().ShouldBe("Submitted");
        after.GetProperty("current").GetProperty("late").GetBoolean().ShouldBeFalse();
        (await person.PostAsJsonAsync("/api/v1/me/check-ins", Answers(RowFor(rows, elsewhere).GetProperty("projectId").GetGuid()), Ct)).StatusCode.ShouldBe(HttpStatusCode.Forbidden);

        JsonElement item = (await ReviewItemsAsync(manager, project)).ShouldHaveSingleItem();
        item.GetProperty("employeeId").GetGuid().ShouldBe(org.Requester);
        item.GetProperty("canReview").GetBoolean().ShouldBeTrue();
        (await ReviewItemsAsync(stranger, project)).ShouldBeEmpty();

        string review = $"/api/v1/projects/check-ins/{item.GetProperty("id").GetGuid()}/review";
        object rating = new { Rating = 4, Delivery = 4, Quality = 4, Communication = 4, Ownership = 4, Fit = "GoodFit", Feedback = "Useful." };
        (await stranger.PostAsJsonAsync(review, rating, Ct)).StatusCode.ShouldBe(HttpStatusCode.NotFound);
        await OkAsync(await manager.PostAsJsonAsync(review, rating, Ct));
        (await person.GetFromJsonAsync<JsonElement>("/api/v1/me/check-ins", Ct)).GetProperty("feedback").EnumerateArray().ShouldHaveSingleItem()
            .GetProperty("feedback").GetString().ShouldBe("Useful.");
    }

    private Task<HttpClient> ReviewerAsync(Guid employee)
        => factory.CreateScopedUserClientAsync(Email("reviewer"), employee, (Permissions.Project.View, DataScope.Own), (Permissions.Project.CheckInReview, DataScope.Own));

    private static object Answers(Guid project) => new { ProjectId = project, Done = "Onboarding training.", Next = "First project.", Blockers = "", NeedsHelp = false, Mood = 4, Workload = "AboutRight" };

    private static async Task<JsonElement[]> ReviewItemsAsync(HttpClient reviewer, Guid project)
        => [.. (await reviewer.GetFromJsonAsync<JsonElement>("/api/v1/projects/check-ins/review", Ct)).GetProperty("items").EnumerateArray().Where(item => item.GetProperty("projectId").GetGuid() == project)];

    private static async Task<Guid[]> ListedAsync(HttpClient client, string query)
        => [.. (await client.GetFromJsonAsync<JsonElement>($"/api/v1/projects{query}", Ct)).GetProperty("items").EnumerateArray().Select(row => row.GetProperty("id").GetGuid())];

    [Fact]
    public async Task DefaultProjects_StayOutOfThePortfolio_AndCannotBeMadeByHand()
    {
        using HttpClient admin = await factory.CreateAdminClientAsync();
        Guid department = await CoreHrApi.DepartmentAsync(admin);
        JsonElement row = RowFor(await EnsureAsync(admin), department);
        Guid projectId = row.GetProperty("projectId").GetGuid();
        string code = row.GetProperty("projectCode").GetString()!;

        // Searched by code: the tests make many departments, and this one may not be on the first page.
        (await admin.GetFromJsonAsync<JsonElement>($"/api/v1/projects?search={code}&pageSize=200", Ct)).GetProperty("items").EnumerateArray()
            .ShouldNotContain(project => project.GetProperty("id").GetGuid() == projectId);
        (await admin.GetFromJsonAsync<JsonElement>($"/api/v1/projects?type=DepartmentDefault&search={code}&pageSize=200", Ct)).GetProperty("items").EnumerateArray()
            .ShouldContain(project => project.GetProperty("id").GetGuid() == projectId);

        HttpResponseMessage byHand = await admin.PostAsJsonAsync("/api/v1/projects", new
        {
            Code = "P" + Guid.NewGuid().ToString("N")[..8].ToUpperInvariant(),
            Name = "By hand",
            Type = "DepartmentDefault",
            StartDate = Iso(Today),
            EndDate = Iso(Today.AddDays(30)),
            Priority = "Medium",
            BillingType = "NonBillable",
            Currency = "INR",
            Confidentiality = "Internal",
            Methodology = "Agile",
        }, Ct);
        (await CoreHrApi.ErrorCodeAsync(byHand)).ShouldBe("PROJECT_DEFAULT_TYPE");
    }
}
