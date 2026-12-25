using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Shouldly;
using static Gggs.Api.IntegrationTests.DeliveryApi;

namespace Gggs.Api.IntegrationTests;

/// <summary>
/// Everything owed is paid, and only once: an input that arrives after a run was calculated waits for the
/// next month, and nobody is in two runs for the same month.
/// </summary>
[Collection(nameof(ApiCollection))]
public sealed class PayrollPaysOnceTests(PeopleOsApiFactory factory)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static async Task<Guid> PayeeAsync(HttpClient admin)
    {
        Guid person = await CoreHrApi.HireAsync(admin, await CoreHrApi.DepartmentAsync(admin));
        (await admin.PutAsJsonAsync($"/api/v1/employees/{person}/statutory", new { Pan = "ABCDE1234F", Uan = "100200300555", ProfessionalTaxStateCode = "IN-KA" }, Ct)).EnsureSuccessStatusCode();
        (await admin.PutAsJsonAsync($"/api/v1/employees/{person}/bank", new { BankName = "HDFC Bank", Ifsc = "HDFC0001234", AccountHolder = "Paid Once", AccountNumber = "50100111222555" }, Ct)).EnsureSuccessStatusCode();
        Guid structure = (await admin.GetFromJsonAsync<JsonElement[]>("/api/v1/payroll/structures", Ct))!.First(row => row.GetProperty("code").GetString() == "STANDARD").GetProperty("id").GetGuid();
        await OkAsync(await admin.PostAsJsonAsync($"/api/v1/payroll/employees/{person}/salary", new { StructureId = structure, AnnualCtc = 840_000m, EffectiveFrom = "2024-01-15", Reason = "Hire" }, Ct));
        return person;
    }

    /// <summary>Opens and calculates a month's run with everyone but <paramref name="keep"/> on hold.</summary>
    private static async Task<Guid> CalculatedRunAsync(HttpClient admin, string period, Guid keep)
    {
        Guid runId = (await OkAsync(await admin.PostAsJsonAsync("/api/v1/payroll/runs", new { Period = period }, Ct))).GetProperty("id").GetGuid();
        await OkAsync(await admin.PostAsync($"/api/v1/payroll/runs/{runId}/calculate", null, Ct));
        JsonElement page = (await admin.GetFromJsonAsync<JsonElement>($"/api/v1/payroll/runs/{runId}/items?pageSize=500", Ct))!;
        foreach (JsonElement item in page.GetProperty("items").EnumerateArray().Where(item => item.GetProperty("employeeId").GetGuid() != keep && !item.GetProperty("onHold").GetBoolean()))
        {
            await OkAsync(await admin.PostAsJsonAsync($"/api/v1/payroll/runs/{runId}/items/{item.GetProperty("id").GetGuid()}/hold", new { Reason = "Not part of this test" }, Ct));
        }

        return runId;
    }

    [Fact]
    public async Task An_input_added_after_the_run_was_sent_for_approval_is_paid_the_next_month()
    {
        const string month = "2024-07-01";
        const string nextMonth = "2024-08-01";
        using HttpClient admin = await factory.CreateAdminClientAsync();
        Guid person = await PayeeAsync(admin);
        Guid runId = await CalculatedRunAsync(admin, month, person);
        (await OkAsync(await admin.PostAsync($"/api/v1/payroll/runs/{runId}/submit", null, Ct))).GetProperty("status").GetString().ShouldBe("Approved");

        Guid bonus = (await admin.GetFromJsonAsync<JsonElement[]>("/api/v1/payroll/components", Ct))!.First(row => row.GetProperty("code").GetString() == "BONUS").GetProperty("id").GetGuid();
        Guid input = (await OkAsync(await admin.PostAsJsonAsync("/api/v1/payroll/inputs", new { EmployeeId = person, Period = month, ComponentId = bonus, Amount = 7500m, Description = "Late bonus" }, Ct))).GetProperty("id").GetGuid();
        await OkAsync(await admin.PostAsync($"/api/v1/payroll/runs/{runId}/finalize", null, Ct));

        JsonElement[] waiting = (await admin.GetFromJsonAsync<JsonElement[]>($"/api/v1/payroll/inputs?period={nextMonth}&employeeId={person}", Ct))!;
        waiting.ShouldContain(row => row.GetProperty("id").GetGuid() == input && row.GetProperty("status").GetString() == "Pending", "the closed month can never pay it");
    }

    [Fact]
    public async Task A_leaver_paid_by_a_settlement_is_not_paid_again_by_a_run_calculated_before_it()
    {
        const string month = "2024-09-01";
        using HttpClient admin = await factory.CreateAdminClientAsync();
        Guid person = await PayeeAsync(admin);
        Guid runId = await CalculatedRunAsync(admin, month, person);

        JsonElement opened = await OkAsync(await admin.PostAsJsonAsync("/api/v1/separation/cases", new { EmployeeId = person, Type = "Mutual", Reason = "Agreed exit", NoticeDate = "2024-08-21", LastWorkingDay = "2024-09-20" }, Ct));
        Guid caseId = opened.GetProperty("case").GetProperty("id").GetGuid();
        foreach (JsonElement item in opened.GetProperty("clearance").EnumerateArray())
        {
            await OkAsync(await admin.PostAsJsonAsync($"/api/v1/separation/clearance/{item.GetProperty("id").GetGuid()}", new { Status = "Cleared" }, Ct));
        }

        await OkAsync(await admin.PostAsync($"/api/v1/separation/cases/{caseId}/settlement/calculate", null, Ct));
        JsonElement settlement = (await OkAsync(await admin.PostAsync($"/api/v1/separation/cases/{caseId}/settlement/approve", null, Ct))).GetProperty("settlement");
        settlement.GetProperty("payrollSalaryIncluded").GetBoolean().ShouldBeTrue("the settlement pays September's salary");

        (await CoreHrApi.ErrorCodeAsync(await admin.PostAsync($"/api/v1/payroll/runs/{runId}/submit", null, Ct))).ShouldBe("RUN_ALREADY_PAID");

        // Calculating again leaves the leaver to the settlement, so the run can go on.
        await OkAsync(await admin.PostAsync($"/api/v1/payroll/runs/{runId}/calculate", null, Ct));
        (await admin.GetFromJsonAsync<JsonElement>($"/api/v1/payroll/runs/{runId}/items?pageSize=500", Ct))!.GetProperty("items").EnumerateArray()
            .ShouldNotContain(item => item.GetProperty("employeeId").GetGuid() == person);
    }

    [Fact]
    public async Task A_month_has_either_one_run_for_everyone_or_one_for_each_company()
    {
        const string month = "2023-04-01";
        using HttpClient admin = await factory.CreateAdminClientAsync();
        await OkAsync(await admin.PostAsJsonAsync("/api/v1/payroll/runs", new { Period = month }, Ct));

        HttpResponseMessage second = await admin.PostAsJsonAsync("/api/v1/payroll/runs", new { Period = month, CompanyId = Guid.CreateVersion7() }, Ct);

        second.StatusCode.ShouldBe(HttpStatusCode.UnprocessableEntity);
        (await CoreHrApi.ErrorCodeAsync(second)).ShouldBe("RUN_EXISTS");
    }
}
