using System.Net.Http.Json;
using System.Text.Json;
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
