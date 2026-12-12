using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Gggs.BuildingBlocks.Security;
using Shouldly;
using static Gggs.Api.IntegrationTests.DeliveryApi;
using static Gggs.Api.IntegrationTests.PlatformServicesApi;

namespace Gggs.Api.IntegrationTests;

[Collection(nameof(ApiCollection))]
public sealed class BillingTests(PeopleOsApiFactory factory)
{
    private const decimal MonthlyFee = 80000m;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static DateOnly LastMonth => new DateOnly(Today.Year, Today.Month, 1).AddMonths(-1);

    private static DateOnly LastMonthEnd => LastMonth.AddMonths(1).AddDays(-1);

    private static object Body(string billing, Guid manager, DateOnly? start = null) => new
    {
        Code = "B" + Guid.NewGuid().ToString("N")[..8].ToUpperInvariant(),
        Name = "Project " + CoreHrApi.Unique("N"),
        Type = "Implementation",
        ProjectManagerEmployeeId = manager,
        StartDate = Iso(start ?? Today.AddDays(-90)),
        EndDate = Iso(Today.AddDays(90)),
        Priority = "High",
        BillingType = billing,
        Currency = "INR",
        Confidentiality = "Internal",
        Methodology = "Agile",
    };

    private static async Task<Guid> ProjectOfAsync(HttpClient admin, string billing, Guid manager, DateOnly? start = null)
        => (await CreateProjectAsync(admin, Body(billing, manager, start))).GetProperty("id").GetGuid();

    private static async Task StaffAsync(HttpClient admin, Guid project, Guid person, decimal? rate = 2000m, DateOnly? start = null)
        => await OkAsync(await admin.PostAsJsonAsync($"/api/v1/projects/{project}/team", new
        {
            EmployeeId = person,
            ProjectRoleId = await RoleAsync(admin, "DEV"),
            StartDate = Iso(start ?? Today.AddDays(-60)),
            AllocationPercent = 100,
            Billable = true,
            BillingRate = rate,
            CostRate = 1000m,
        }, Ct));

    /// <summary>A retainer from <paramref name="start"/> (the start of last month by default) at a monthly fee: last month is ready to invoice.</summary>
    private static async Task<Guid> RetainerProjectAsync(HttpClient admin, TestOrg org, DateOnly? start = null)
    {
        Guid project = await ProjectOfAsync(admin, "Retainer", org.Manager, start ?? LastMonth);
        await OkAsync(await admin.PutAsJsonAsync($"/api/v1/project-financials/{project}/profile", new { RetainerMonthlyFee = MonthlyFee }, Ct));
        return project;
    }

    private static async Task<JsonElement> PreviewAsync(HttpClient client, Guid project, DateOnly from, DateOnly to)
        => await client.GetFromJsonAsync<JsonElement>($"/api/v1/project-financials/{project}/billing/preview?from={Iso(from)}&to={Iso(to)}", Ct);

    private static async Task<JsonElement> PrepareAsync(HttpClient client, Guid project, DateOnly from, DateOnly to, decimal? tax = null)
        => await OkAsync(await client.PostAsJsonAsync($"/api/v1/project-financials/{project}/invoices/prepare", new { From = Iso(from), To = Iso(to), DueDate = Iso(Today.AddDays(30)), TaxAmount = tax }, Ct));

    private static Task<JsonElement> PrepareMonthAsync(HttpClient client, Guid project, decimal? tax = null) => PrepareAsync(client, project, LastMonth, LastMonthEnd, tax);

    private static async Task<decimal> ReadyAsync(HttpClient client, Guid project) => (await PreviewAsync(client, project, LastMonth, LastMonthEnd)).GetProperty("amount").GetDecimal();

    private static async Task<JsonElement> ActAsync(HttpClient client, Guid project, JsonElement invoice, string action)
        => await OkAsync(await client.PostAsync($"/api/v1/project-financials/{project}/invoices/{invoice.GetProperty("id").GetGuid()}/{action}", null, Ct));

    private static async Task<JsonElement> FinanceAsync(HttpClient client, Guid project)
        => await client.GetFromJsonAsync<JsonElement>($"/api/v1/project-financials/{project}", Ct);

    private static Task<HttpResponseMessage> CreditAsync(HttpClient client, Guid project, JsonElement invoice, object body)
        => client.PostAsJsonAsync($"/api/v1/project-financials/{project}/invoices/{invoice.GetProperty("id").GetGuid()}/credit", body, Ct);

    // ----- Invoices from the work: a retainer's monthly fee ----------------------------------------

    [Fact]
    public async Task AMonthsFee_GoesOnAnInvoiceOnce_AndCancellingPutsItBackUpForBilling()
    {
        using HttpClient admin = await factory.CreateAdminClientAsync();
        TestOrg org = await OrgAsync(admin);
        Guid project = await RetainerProjectAsync(admin, org);
        (await ReadyAsync(admin, project)).ShouldBe(MonthlyFee);

        JsonElement invoice = await PrepareMonthAsync(admin, project);
        invoice.GetProperty("amount").GetDecimal().ShouldBe(MonthlyFee);
        invoice.GetProperty("lines").EnumerateArray().Single().GetProperty("kind").GetString().ShouldBe("MonthlyFee");
        (await ReadyAsync(admin, project)).ShouldBe(0m);

        await OkAsync(await admin.PostAsync($"/api/v1/project-financials/{project}/invoices/{invoice.GetProperty("id").GetGuid()}/cancel", null, Ct));

        (await ReadyAsync(admin, project)).ShouldBe(MonthlyFee);
        (await PrepareMonthAsync(admin, project)).GetProperty("amount").GetDecimal().ShouldBe(MonthlyFee);
    }

    [Fact]
    public async Task ACreditNote_TakesBackTheMonth_WhichCanThenBeBilledAgain()
    {
        using HttpClient admin = await factory.CreateAdminClientAsync();
        TestOrg org = await OrgAsync(admin);
        Guid project = await RetainerProjectAsync(admin, org);
        JsonElement invoice = await PrepareMonthAsync(admin, project, tax: 14400m);

        (await CoreHrApi.ErrorCodeAsync(await CreditAsync(admin, project, invoice, new { Reason = "Too soon" }))).ShouldBe("INVOICE_STATE");
        await ActAsync(admin, project, invoice, "send");

        JsonElement note = await OkAsync(await CreditAsync(admin, project, invoice, new { Reason = "Billed to the wrong project" }));
        note.GetProperty("number").GetString()!.ShouldStartWith("CN-");
        note.GetProperty("amount").GetDecimal().ShouldBe(MonthlyFee);
        note.GetProperty("taxAmount").GetDecimal().ShouldBe(14400m);

        JsonElement finance = await FinanceAsync(admin, project);
        finance.GetProperty("summary").GetProperty("billed").GetDecimal().ShouldBe(0m);
        JsonElement credited = finance.GetProperty("invoices").EnumerateArray().Single();
        credited.GetProperty("creditedAmount").GetDecimal().ShouldBe(MonthlyFee);
        credited.GetProperty("lines").EnumerateArray().Single().GetProperty("isCredited").GetBoolean().ShouldBeTrue();
        (await ReadyAsync(admin, project)).ShouldBe(MonthlyFee);

        JsonElement[] notes = (await admin.GetFromJsonAsync<JsonElement[]>($"/api/v1/project-financials/{project}/credit-notes", Ct))!;
        notes.Single().GetProperty("reason").GetString().ShouldBe("Billed to the wrong project");

        (await CoreHrApi.ErrorCodeAsync(await CreditAsync(admin, project, invoice, new { Reason = "Twice", Amount = 1m }))).ShouldBe("INVOICE_CREDIT_AMOUNT");
    }

    [Fact]
    public async Task ACreditNote_ForAnAmount_KeepsTheMonthBilled_AndAnUnknownLineIsRefused()
    {
        using HttpClient admin = await factory.CreateAdminClientAsync();
        TestOrg org = await OrgAsync(admin);
        Guid project = await RetainerProjectAsync(admin, org);
        JsonElement invoice = await PrepareMonthAsync(admin, project);
        await ActAsync(admin, project, invoice, "send");

        HttpResponseMessage unknown = await CreditAsync(admin, project, invoice, new { Reason = "Oops", LineIds = new[] { Guid.NewGuid() } });
        (await CoreHrApi.ErrorCodeAsync(unknown)).ShouldBe("INVOICE_CREDIT_LINES");
        (await FinanceAsync(admin, project)).GetProperty("summary").GetProperty("billed").GetDecimal().ShouldBe(MonthlyFee, "a refused credit note changes nothing");

        await OkAsync(await CreditAsync(admin, project, invoice, new { Reason = "Goodwill", Amount = 5000m }));

        (await FinanceAsync(admin, project)).GetProperty("summary").GetProperty("billed").GetDecimal().ShouldBe(MonthlyFee - 5000m);
        (await ReadyAsync(admin, project)).ShouldBe(0m);
    }

    [Fact]
    public async Task ALineComingOffADraft_LowersIt_AndPutsItsMonthBackUpForBilling()
    {
        using HttpClient admin = await factory.CreateAdminClientAsync();
        TestOrg org = await OrgAsync(admin);
        DateOnly monthBefore = LastMonth.AddMonths(-1);
        Guid project = await RetainerProjectAsync(admin, org, monthBefore);

        JsonElement invoice = await PrepareAsync(admin, project, monthBefore, LastMonthEnd);
        invoice.GetProperty("amount").GetDecimal().ShouldBe(MonthlyFee * 2);
        Guid id = invoice.GetProperty("id").GetGuid();
        Guid[] lines = [.. invoice.GetProperty("lines").EnumerateArray().Select(line => line.GetProperty("id").GetGuid())];
        lines.Length.ShouldBe(2);

        JsonElement lowered = await OkAsync(await admin.DeleteAsync($"/api/v1/project-financials/{project}/invoices/{id}/lines/{lines[0]}", Ct));
        lowered.GetProperty("amount").GetDecimal().ShouldBe(MonthlyFee);
        (await PreviewAsync(admin, project, monthBefore, LastMonthEnd)).GetProperty("amount").GetDecimal().ShouldBe(MonthlyFee);

        (await CoreHrApi.ErrorCodeAsync(await admin.DeleteAsync($"/api/v1/project-financials/{project}/invoices/{id}/lines/{lines[1]}", Ct))).ShouldBe("INVOICE_LAST_LINE");

        JsonElement moved = await OkAsync(await admin.PutAsJsonAsync($"/api/v1/project-financials/{project}/invoices/{id}", new
        {
            Details = new { InvoiceDate = Iso(Today), DueDate = Iso(Today.AddDays(45)), Amount = 1m, TaxAmount = 100m },
        }, Ct));
        moved.GetProperty("amount").GetDecimal().ShouldBe(MonthlyFee, "an invoice built from the work adds up its lines");
        moved.GetProperty("taxAmount").GetDecimal().ShouldBe(100m);
    }

    [Fact]
    public async Task TimeAndMaterial_HasNothingToInvoiceHere_ItIsRaisedWithTheHoursEntered()
    {
        using HttpClient admin = await factory.CreateAdminClientAsync();
        TestOrg org = await OrgAsync(admin);
        Guid project = await ProjectOfAsync(admin, "TimeAndMaterial", org.Manager);
        await StaffAsync(admin, project, org.Requester);

        (await PreviewAsync(admin, project, LastMonth, LastMonthEnd)).GetProperty("amount").GetDecimal().ShouldBe(0m);
    }

    // ----- The other engagement models ------------------------------------------------------------

    [Fact]
    public async Task ARetainerMonth_IsBilledOnce_WithItsOverage()
    {
        using HttpClient admin = await factory.CreateAdminClientAsync();
        TestOrg org = await OrgAsync(admin);
        Guid project = await ProjectOfAsync(admin, "Retainer", org.Manager, LastMonth);
        await OkAsync(await admin.PutAsJsonAsync($"/api/v1/project-financials/{project}/profile", new { RetainerMonthlyFee = 100000m, Terms = new { IncludedHoursPerMonth = 40m, OverageRate = 2000m } }, Ct));

        DateOnly end = LastMonth.AddMonths(1).AddDays(-1);
        JsonElement invoice = await PrepareAsync(admin, project, LastMonth, end);
        JsonElement line = invoice.GetProperty("lines").EnumerateArray().Single();
        line.GetProperty("kind").GetString().ShouldBe("MonthlyFee");
        invoice.GetProperty("amount").GetDecimal().ShouldBe(100000m);

        (await PreviewAsync(admin, project, LastMonth, end)).GetProperty("lines").GetArrayLength().ShouldBe(0);
        (await PreviewAsync(admin, project, LastMonth, Today)).GetProperty("lines").EnumerateArray().Single().GetProperty("kind").GetString().ShouldBe("MonthlyFee", "this month is still to come");
    }

    // ----- Approval -------------------------------------------------------------------------------

    [Theory]
    [InlineData("approve", "Sent", true)]
    [InlineData("reject", "Draft", false)]
    public async Task WithAWorkflow_AnInvoiceWaitsForItsApprover(string decision, string outcome, bool wentOut)
    {
        using HttpClient admin = await factory.CreateAdminClientAsync();
        TestOrg org = await OrgAsync(admin);
        Guid project = await RetainerProjectAsync(admin, org);
        JsonElement invoice = await PrepareMonthAsync(admin, project);

        await using ActiveDefinition definition = await DefinitionAsync(admin, [Stage("Finance", [Rule("Employee", org.Finance)])], subject: "project.invoice");
        await ActAsync(admin, project, invoice, "send");

        JsonElement waiting = (await FinanceAsync(admin, project)).GetProperty("invoices").EnumerateArray().Single();
        waiting.GetProperty("status").GetString().ShouldBe("PendingApproval");
        (await FinanceAsync(admin, project)).GetProperty("summary").GetProperty("billed").GetDecimal().ShouldBe(0m, "it has not gone out");

        using HttpClient approver = await PersonAsync(factory, org.Finance);
        JsonElement task = (await PendingTasksAsync(approver)).Single(row => row.GetProperty("title").GetString()!.Contains(invoice.GetProperty("number").GetString()!, StringComparison.Ordinal));
        await DecideAsync(approver, await TaskForAsync(approver, task.GetProperty("instanceId").GetGuid()), decision, decision == "reject" ? "Wrong period" : null);
        await factory.DeliverEventsAsync();

        JsonElement finance = await FinanceAsync(admin, project);
        finance.GetProperty("invoices").EnumerateArray().Single().GetProperty("status").GetString().ShouldBe(outcome);
        finance.GetProperty("summary").GetProperty("billed").GetDecimal().ShouldBe(wentOut ? MonthlyFee : 0m);
    }

    // ----- Across the portfolio -------------------------------------------------------------------

    [Fact]
    public async Task TheBillingRun_ListsWhatIsReady_AndWhatIsOverdue()
    {
        using HttpClient admin = await factory.CreateAdminClientAsync();
        TestOrg org = await OrgAsync(admin);
        Guid ready = await RetainerProjectAsync(admin, org);

        Guid late = await ProjectOfAsync(admin, "TimeAndMaterial", org.Manager);
        JsonElement overdue = await OkAsync(await admin.PostAsJsonAsync($"/api/v1/project-financials/{late}/invoices", new
        {
            Details = new { InvoiceDate = Iso(Today.AddDays(-40)), DueDate = Iso(Today.AddDays(-10)), Amount = 1000m, TaxAmount = 0m },
        }, Ct));
        await ActAsync(admin, late, overdue, "send");

        JsonElement run = await admin.GetFromJsonAsync<JsonElement>($"/api/v1/project-financials/billing/run?month={Iso(LastMonth)}", Ct);

        JsonElement row = run.GetProperty("ready").EnumerateArray().Single(item => item.GetProperty("projectId").GetGuid() == ready);
        row.GetProperty("amount").GetDecimal().ShouldBeGreaterThan(0m);
        JsonElement owed = run.GetProperty("overdue").EnumerateArray().Single(item => item.GetProperty("invoiceId").GetGuid() == overdue.GetProperty("id").GetGuid());
        owed.GetProperty("daysOverdue").GetInt32().ShouldBe(10);
    }

    [Fact]
    public async Task SomeoneWithoutAccess_CannotSeeBillOrExportAProject()
    {
        using HttpClient admin = await factory.CreateAdminClientAsync();
        TestOrg org = await OrgAsync(admin);
        Guid project = await RetainerProjectAsync(admin, org);
        JsonElement invoice = await PrepareMonthAsync(admin, project);
        await ActAsync(admin, project, invoice, "send");

        using HttpClient outsider = await factory.CreateScopedUserClientAsync(Email("bill-out"), org.SkipLevel, (Permissions.Project.FinancialsView, DataScope.Own));

        (await outsider.GetAsync($"/api/v1/project-financials/{project}/billing/preview?from={Iso(LastMonth)}&to={Iso(LastMonthEnd)}", Ct)).StatusCode.ShouldBe(HttpStatusCode.NotFound);
        (await outsider.PostAsJsonAsync($"/api/v1/project-financials/{project}/invoices/prepare", new { From = Iso(LastMonth), To = Iso(LastMonth) }, Ct)).StatusCode.ShouldBe(HttpStatusCode.Forbidden);

        JsonElement run = await outsider.GetFromJsonAsync<JsonElement>($"/api/v1/project-financials/billing/run?month={Iso(LastMonth)}", Ct);
        run.GetProperty("ready").EnumerateArray().ShouldNotContain(row => row.GetProperty("projectId").GetGuid() == project);

        string csv = await outsider.GetStringAsync($"/api/v1/project-financials/billing/export?from={Iso(Today.AddDays(-2))}&to={Iso(Today.AddDays(2))}", Ct);
        csv.ShouldNotContain(invoice.GetProperty("number").GetString()!);
    }

    [Fact]
    public async Task TheExport_CarriesWhatWentOutAndItsCreditNotes_NotDrafts()
    {
        using HttpClient admin = await factory.CreateAdminClientAsync();
        TestOrg org = await OrgAsync(admin);
        Guid project = await RetainerProjectAsync(admin, org);
        JsonElement invoice = await PrepareMonthAsync(admin, project, tax: 14400m);
        string number = invoice.GetProperty("number").GetString()!;
        string range = $"from={Iso(Today.AddDays(-2))}&to={Iso(Today.AddDays(2))}";

        (await admin.GetStringAsync($"/api/v1/project-financials/billing/export?{range}", Ct)).ShouldNotContain(number);

        await ActAsync(admin, project, invoice, "send");
        JsonElement note = await OkAsync(await CreditAsync(admin, project, invoice, new { Reason = "Wrong rate", Amount = 8000m, TaxAmount = 1440m }));

        (await admin.GetAsync($"/api/v1/project-financials/billing/export?{range}&format=tally", Ct)).StatusCode.ShouldBe(HttpStatusCode.UnprocessableEntity);

        HttpResponseMessage tally = await admin.GetAsync($"/api/v1/project-financials/billing/export?{range}&format=tally&company=GGGS", Ct);
        tally.Content.Headers.ContentType!.MediaType.ShouldBe("application/xml");
        string xml = await tally.Content.ReadAsStringAsync(Ct);
        xml.ShouldContain($"<VOUCHERNUMBER>{number}</VOUCHERNUMBER>");
        xml.ShouldContain($"<VOUCHERNUMBER>{note.GetProperty("number").GetString()}</VOUCHERNUMBER>");
        xml.ShouldContain("<SVCURRENTCOMPANY>GGGS</SVCURRENTCOMPANY>");
        xml.ShouldContain("<AMOUNT>-94400.00</AMOUNT>", customMessage: "the client owes the invoice with its tax");

        string csv = await admin.GetStringAsync($"/api/v1/project-financials/billing/export?{range}", Ct);
        csv.ShouldContain($"Against {number}: Wrong rate");
        csv.ShouldContain("-8000.00,-1440.00,-9440.00");
    }
}
