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
