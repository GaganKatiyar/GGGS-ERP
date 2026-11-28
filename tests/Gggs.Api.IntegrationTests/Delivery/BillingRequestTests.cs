using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Gggs.BuildingBlocks.Security;
using Shouldly;
using static Gggs.Api.IntegrationTests.DeliveryApi;
using static Gggs.Api.IntegrationTests.PlatformServicesApi;

namespace Gggs.Api.IntegrationTests;

/// <summary>Billing from the plan: the project manager raises, the billing approver decides, accounts invoice and send.</summary>
[Collection(nameof(ApiCollection))]
public sealed class BillingRequestTests(PeopleOsApiFactory factory)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static DateOnly LastWeek => Today.AddDays(-(((int)Today.DayOfWeek + 6) % 7)).AddDays(-7);

    private static async Task<Guid> ProjectAsync(HttpClient admin, string billing, Guid manager)
        => (await CreateProjectAsync(admin, new
        {
            Code = "R" + Guid.NewGuid().ToString("N")[..8].ToUpperInvariant(),
            Name = "Billing " + CoreHrApi.Unique("N"),
            Type = "Implementation",
            ProjectManagerEmployeeId = manager,
            StartDate = Iso(Today.AddDays(-90)),
            EndDate = Iso(Today.AddDays(90)),
            Priority = "High",
            BillingType = billing,
            Currency = "USD",
            Confidentiality = "Internal",
            Methodology = "Agile",
        })).GetProperty("id").GetGuid();

    private static async Task<Guid> MilestoneAsync(HttpClient admin, Guid project, string name, DateOnly date, bool acceptance = false)
        => (await OkAsync(await admin.PostAsJsonAsync($"/api/v1/projects/{project}/milestones", new
        {
            Name = name,
            PlannedDate = Iso(date),
            IsBillable = true,
            RequiresAcceptance = acceptance,
        }, Ct))).GetProperty("id").GetGuid();

    private static async Task StaffAsync(HttpClient admin, Guid project, Guid person, decimal rate)
        => await OkAsync(await admin.PostAsJsonAsync($"/api/v1/projects/{project}/team", new
        {
            EmployeeId = person,
            ProjectRoleId = await RoleAsync(admin, "DEV"),
            StartDate = Iso(Today.AddDays(-60)),
            AllocationPercent = 100,
            Billable = true,
            BillingRate = rate,
            CostRate = 10m,
        }, Ct));

    private static async Task<JsonElement> TriggerAsync(HttpClient client, Guid project, Guid milestone)
        => (await client.GetFromJsonAsync<JsonElement>($"/api/v1/billing/triggers?projectId={project}", Ct))
            .GetProperty("items").EnumerateArray().Single(item => item.GetProperty("milestoneId").GetGuid() == milestone);

    private static Task<HttpResponseMessage> RaiseAsync(HttpClient client, Guid project, Guid milestone, Guid[]? leftOut = null)
        => client.PostAsJsonAsync("/api/v1/billing/requests", new { ProjectId = project, MilestoneId = milestone, LeftOut = leftOut, Note = "Cost centre 42" }, Ct);

    private static Task<HttpResponseMessage> DecideAsync(HttpClient client, Guid request, string decision, string? comment = null)
        => client.PostAsJsonAsync($"/api/v1/billing/requests/{request}/{decision}", new { Comment = comment }, Ct);

    [Fact]
    public async Task AFixedPriceMilestone_IsRaisedApprovedInvoicedAndSent()
    {
        using HttpClient admin = await factory.CreateAdminClientAsync();
        TestOrg org = await OrgAsync(admin);
        Guid project = await ProjectAsync(admin, "FixedPrice", org.Manager);
        Guid milestone = await MilestoneAsync(admin, project, "Build phase 1", Today.AddDays(-5), acceptance: true);
        await OkAsync(await admin.PutAsJsonAsync($"/api/v1/project-financials/{project}/profile", new
        {
            ContractValue = 120000m,
            MilestoneAmounts = new Dictionary<Guid, decimal> { [milestone] = 36000m },
        }, Ct));

        JsonElement trigger = await TriggerAsync(admin, project, milestone);
        trigger.GetProperty("state").GetString().ShouldBe("NotDue");
        trigger.GetProperty("amount").GetDecimal().ShouldBe(36000m);
        trigger.GetProperty("daysLate").GetInt32().ShouldBe(5);
        (await CoreHrApi.ErrorCodeAsync(await RaiseAsync(admin, project, milestone))).ShouldBe("BILLING_NOT_READY");

        await OkAsync(await admin.PostAsJsonAsync($"/api/v1/projects/{project}/milestones/{milestone}/achieve", new { On = Iso(Today.AddDays(-3)) }, Ct));
        (await CoreHrApi.ErrorCodeAsync(await RaiseAsync(admin, project, milestone))).ShouldBe("BILLING_NOT_READY", "the client has not accepted it");
        await OkAsync(await admin.PostAsJsonAsync($"/api/v1/projects/{project}/milestones/{milestone}/accept", new { AcceptedBy = "Jordan Carter", Evidence = "Sign-off form" }, Ct));
        (await TriggerAsync(admin, project, milestone)).GetProperty("state").GetString().ShouldBe("Ready");

        JsonElement raised = await OkAsync(await RaiseAsync(admin, project, milestone));
        Guid request = raised.GetProperty("id").GetGuid();
        raised.GetProperty("status").GetString().ShouldBe("PendingApproval");
        raised.GetProperty("amount").GetDecimal().ShouldBe(36000m);
        raised.GetProperty("lines").EnumerateArray().Single().GetProperty("description").GetString()!.ShouldContain("30% of the contract");
        raised.GetProperty("checks").EnumerateArray().ShouldContain(check => check.GetProperty("text").GetString()!.Contains("Accepted by Jordan Carter"));
        (await CoreHrApi.ErrorCodeAsync(await RaiseAsync(admin, project, milestone))).ShouldBe("BILLING_ALREADY_RAISED");

        // Only the billing approver decides.
        using (HttpClient manager = await factory.CreateScopedUserClientAsync(Email("raise-pm"), org.Manager, (Permissions.Project.View, DataScope.Own), (Permissions.Project.BillingRaise, DataScope.Own)))
        {
            (await DecideAsync(manager, request, "approve")).StatusCode.ShouldBe(HttpStatusCode.Forbidden);
            (await TriggerAsync(manager, project, milestone)).GetProperty("state").GetString().ShouldBe("PendingApproval", "the project manager sees their own project");
        }

        (await admin.GetFromJsonAsync<JsonElement>("/api/v1/billing/requests?view=pending", Ct)).EnumerateArray().ShouldContain(item => item.GetProperty("id").GetGuid() == request);
        (await CoreHrApi.ErrorCodeAsync(await DecideAsync(admin, request, "return"))).ShouldBe("BILLING_REQUEST_COMMENT");
        (await OkAsync(await DecideAsync(admin, request, "return", "Attach the signed form"))).GetProperty("status").GetString().ShouldBe("Returned");
        (await TriggerAsync(admin, project, milestone)).GetProperty("state").GetString().ShouldBe("Returned");

        (await OkAsync(await RaiseAsync(admin, project, milestone))).GetProperty("id").GetGuid().ShouldBe(request, "raising again reuses the returned request");
        (await OkAsync(await DecideAsync(admin, request, "approve"))).GetProperty("status").GetString().ShouldBe("Approved");
        (await admin.GetFromJsonAsync<JsonElement>("/api/v1/billing/requests?view=queue", Ct)).EnumerateArray().ShouldContain(item => item.GetProperty("id").GetGuid() == request);

        JsonElement invoice = await OkAsync(await admin.PostAsJsonAsync($"/api/v1/billing/requests/{request}/invoice", new { TaxPercent = 18m }, Ct));
        Guid invoiceId = invoice.GetProperty("id").GetGuid();
        invoice.GetProperty("status").GetString().ShouldBe("Draft");
        invoice.GetProperty("amount").GetDecimal().ShouldBe(36000m);
        invoice.GetProperty("taxAmount").GetDecimal().ShouldBe(6480m);
        invoice.GetProperty("milestoneId").GetGuid().ShouldBe(milestone);
        invoice.GetProperty("lines").EnumerateArray().Single().GetProperty("kind").GetString().ShouldBe("Milestone");
        (await TriggerAsync(admin, project, milestone)).GetProperty("state").GetString().ShouldBe("Invoiced");
        (await CoreHrApi.ErrorCodeAsync(await admin.PostAsJsonAsync($"/api/v1/billing/requests/{request}/invoice", new { }, Ct))).ShouldBe("BILLING_REQUEST_STATE");

        JsonElement document = await admin.GetFromJsonAsync<JsonElement>($"/api/v1/billing/invoices/{invoiceId}", Ct);
        document.GetProperty("title").GetString().ShouldBe("Build phase 1");
        document.GetProperty("requestId").GetGuid().ShouldBe(request);
        document.GetProperty("canManage").GetBoolean().ShouldBeTrue();
        string number = document.GetProperty("invoice").GetProperty("number").GetString()!;
        number.ShouldMatch(@"^[A-Z0-9]{1,3}/\d{4}/\d{4}$", "customer code / YYMM / sequence");
        document.GetProperty("approvedAmount").GetDecimal().ShouldBe(36000m);

        // The invoice editor: change the milestone line, add an expense, choose IGST; then generate, which locks it.
        Guid milestoneLine = document.GetProperty("invoice").GetProperty("lines").EnumerateArray().Single().GetProperty("id").GetGuid();
        var draft = new
        {
            Number = number,
            InvoiceDate = Iso(Today),
            PayTermDays = 30,
            Title = "Build phase 1 - delivery",
            PoNumber = "PO-1001",
            TaxMode = "Igst",
            PaymentInstructions = "Wire transfer to [bank].",
            Lines = new object[]
            {
                new { Id = milestoneLine, Description = "Milestone: Build phase 1", Quantity = 1m, Unit = "Fixed", Rate = 36000m },
                new { Description = "Travel and stay", Quantity = 1m, Unit = "Fixed", Rate = 500m },
            },
        };
        JsonElement saved = await OkAsync(await admin.PutAsJsonAsync($"/api/v1/billing/invoices/{invoiceId}/draft", draft, Ct));
        saved.GetProperty("invoice").GetProperty("amount").GetDecimal().ShouldBe(36500m);
        saved.GetProperty("invoice").GetProperty("taxAmount").GetDecimal().ShouldBe(6570m);
        saved.GetProperty("invoice").GetProperty("dueDate").GetString().ShouldBe(Iso(Today.AddDays(30)));
        saved.GetProperty("invoice").GetProperty("lines").GetArrayLength().ShouldBe(2);
        saved.GetProperty("title").GetString().ShouldBe("Build phase 1 - delivery");
        saved.GetProperty("poNumber").GetString().ShouldBe("PO-1001");
        saved.GetProperty("taxMode").GetString().ShouldBe("Igst");
        (await OkAsync(await admin.PostAsync($"/api/v1/billing/invoices/{invoiceId}/issue", null, Ct))).GetProperty("invoice").GetProperty("issuedOn").GetString().ShouldBe(Iso(Today));
        (await CoreHrApi.ErrorCodeAsync(await admin.PutAsJsonAsync($"/api/v1/billing/invoices/{invoiceId}/draft", draft, Ct))).ShouldBe("INVOICE_STATE");

        (await CoreHrApi.ErrorCodeAsync(await admin.PostAsJsonAsync($"/api/v1/billing/invoices/{invoiceId}/send", new { To = new[] { "not an address" } }, Ct))).ShouldBe("INVOICE_TO");
        JsonElement sent = await OkAsync(await admin.PostAsJsonAsync($"/api/v1/billing/invoices/{invoiceId}/send", new { To = new[] { "ap@customer.example" }, Message = "Thank you." }, Ct));
        sent.GetProperty("status").GetString().ShouldBe("Sent");
        (await TriggerAsync(admin, project, milestone)).GetProperty("state").GetString().ShouldBe("Sent");
        JsonElement listed = (await admin.GetFromJsonAsync<JsonElement>("/api/v1/billing/invoices", Ct)).EnumerateArray().Single(item => item.GetProperty("id").GetGuid() == invoiceId);
        listed.GetProperty("sentTo").GetString().ShouldBe("ap@customer.example");
        listed.GetProperty("requestId").GetGuid().ShouldBe(request);

        // Collecting it: a part payment with TDS, a dispute settled by a credit note, the last payment and a small write-off.
        string collection = $"/api/v1/billing/invoices/{invoiceId}";
        JsonElement paid = await OkAsync(await admin.PostAsJsonAsync($"{collection}/payments", new { ReceivedOn = Iso(Today), Mode = "Wire transfer", Amount = 20000m, Tds = 1000m, BankCharges = 0m, Reference = "UTR-1" }, Ct));
        paid.GetProperty("status").GetString().ShouldBe("Sent");
        paid.GetProperty("received").GetDecimal().ShouldBe(21000m);
        paid.GetProperty("outstanding").GetDecimal().ShouldBe(22070m);

        (await OkAsync(await admin.PostAsJsonAsync($"{collection}/dispute", new { Reason = "Hours or quantity", Amount = 5900m, Note = "Two days were not worked." }, Ct)))
            .GetProperty("disputed").GetBoolean().ShouldBeTrue();
        (await CoreHrApi.ErrorCodeAsync(await admin.PostAsJsonAsync($"{collection}/write-off", new { Amount = 10m, Reason = "Small balance" }, Ct))).ShouldBe("DISPUTE_STATE");
        JsonElement resolved = await OkAsync(await admin.PostAsJsonAsync($"{collection}/dispute/resolve", new { Outcome = "CreditNote", Amount = 5900m, Note = "Agreed with the customer." }, Ct));
        resolved.GetProperty("disputed").GetBoolean().ShouldBeFalse();
        resolved.GetProperty("outstanding").GetDecimal().ShouldBe(16170m);
        resolved.GetProperty("disputes").EnumerateArray().Single().GetProperty("outcome").GetString().ShouldBe("CreditNote");

        await OkAsync(await admin.PostAsJsonAsync($"{collection}/payments", new { ReceivedOn = Iso(Today), Amount = 16000m, Tds = 0m, BankCharges = 0m }, Ct));
        JsonElement settled = await OkAsync(await admin.PostAsJsonAsync($"{collection}/write-off", new { Amount = 170m, Reason = "Bank charges deducted by the customer's bank" }, Ct));
        settled.GetProperty("status").GetString().ShouldBe("Paid");
        settled.GetProperty("writtenOff").GetDecimal().ShouldBe(170m);
        settled.GetProperty("payments").GetArrayLength().ShouldBe(2);

        JsonElement row = (await admin.GetFromJsonAsync<JsonElement>("/api/v1/billing/invoices", Ct)).EnumerateArray().Single(item => item.GetProperty("id").GetGuid() == invoiceId);
        row.GetProperty("receivedAmount").GetDecimal().ShouldBe(37000m);
        row.GetProperty("writtenOffAmount").GetDecimal().ShouldBe(170m);
        row.GetProperty("outstanding").GetDecimal().ShouldBe(0m);
    }

    [Fact]
    public async Task ATimeAndMaterialPeriod_BillsTheHoursEnteredByPerson_AndCancellingTheInvoiceSendsItBackToTheQueue()
    {
        using HttpClient admin = await factory.CreateAdminClientAsync();
        TestOrg org = await OrgAsync(admin);
        Guid project = await ProjectAsync(admin, "TimeAndMaterial", org.Manager);
        await StaffAsync(admin, project, org.Requester, 50m);
        await StaffAsync(admin, project, org.Finance, 40m);
        Guid period = await MilestoneAsync(admin, project, "Last week", LastWeek.AddDays(6));

        // No timesheets: the draft lists the billable team at their rates, with no hours until the project manager enters them.
        JsonElement draft = await admin.GetFromJsonAsync<JsonElement>($"/api/v1/billing/draft?projectId={project}&milestoneId={period}", Ct);
        draft.GetProperty("ready").GetBoolean().ShouldBeTrue();
        draft.GetProperty("hours").GetDecimal().ShouldBe(0m);
        draft.GetProperty("amount").GetDecimal().ShouldBe(0m);
        JsonElement[] people = [.. draft.GetProperty("roles").EnumerateArray().SelectMany(role => role.GetProperty("people").EnumerateArray())];
        people.Length.ShouldBe(2);
        people.Single(person => person.GetProperty("employeeId").GetGuid() == org.Requester).GetProperty("rate").GetDecimal().ShouldBe(50m);
        draft.GetProperty("canRaise").GetBoolean().ShouldBeTrue();
        JsonElement trigger = await TriggerAsync(admin, project, period);
        (trigger.TryGetProperty("amount", out JsonElement amount) && amount.ValueKind == JsonValueKind.Number).ShouldBeFalse("no amount until hours are entered");

        // Nothing entered is nothing to bill.
        (await CoreHrApi.ErrorCodeAsync(await admin.PostAsJsonAsync("/api/v1/billing/requests", new { ProjectId = project, MilestoneId = period, NoDocumentReason = "Agreed by email" }, Ct)))
            .ShouldBe("BILLING_REQUEST_EMPTY");

        // A time-and-material trigger needs the customer-approved timesheet (or a reason).
        (await CoreHrApi.ErrorCodeAsync(await RaiseAsync(admin, project, period, [org.Finance]))).ShouldBe("BILLING_SUPPORT_DOCUMENT");
        using (var form = new MultipartFormDataContent())
        {
            var pdf = new ByteArrayContent("%PDF-1.4 customer timesheet"u8.ToArray());
            pdf.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue("application/pdf");
            form.Add(pdf, "file", "timesheet.pdf");
            await OkAsync(await admin.PostAsync($"/api/v1/billing/projects/{project}/milestones/{period}/files", form, Ct));
        }

        // The requester worked 40 hours and 36 are billed: 4 are banked. The second person is not billed.
        JsonElement raised = await OkAsync(await admin.PostAsJsonAsync("/api/v1/billing/requests", new
        {
            ProjectId = project,
            MilestoneId = period,
            LeftOut = new[] { org.Finance },
            People = new[] { new { EmployeeId = org.Requester, CustomerHours = 40m, BillHours = 36m, AddHours = 0m } },
        }, Ct));
        Guid request = raised.GetProperty("id").GetGuid();
        raised.GetProperty("amount").GetDecimal().ShouldBe(1800m, "36 h at 50; the second person was left out");
        raised.GetProperty("hours").GetDecimal().ShouldBe(36m);
        JsonElement raisedLine = raised.GetProperty("lines").EnumerateArray().Single();
        raisedLine.GetProperty("customerHours").GetDecimal().ShouldBe(40m);
        raisedLine.GetProperty("billedHours").GetDecimal().ShouldBe(36m);
        raised.GetProperty("checks").EnumerateArray().ShouldContain(check => check.GetProperty("text").GetString()!.StartsWith("Not billed this period", StringComparison.Ordinal));
        raised.GetProperty("checks").EnumerateArray().ShouldContain(check => check.GetProperty("text").GetString()!.Contains("entered by the project manager"));
        raised.GetProperty("files").EnumerateArray().Single().GetProperty("fileName").GetString().ShouldBe("timesheet.pdf");
        JsonElement banked = (await admin.GetFromJsonAsync<JsonElement>($"/api/v1/billing/draft?projectId={project}&milestoneId={period}", Ct))
            .GetProperty("roles").EnumerateArray().SelectMany(role => role.GetProperty("people").EnumerateArray()).Single(person => person.GetProperty("employeeId").GetGuid() == org.Requester);
        banked.GetProperty("banked").GetDecimal().ShouldBe(0m, "the request's own banked hours are not offered back to itself");

        // Activities: who works on the period and what they work on.
        await OkAsync(await admin.PutAsJsonAsync($"/api/v1/projects/{project}/milestones/{period}/activities", new
        {
            Activities = new[] { new { EmployeeId = org.Requester, PlannedHours = 40m, Tasks = new[] { "Coding", "Customer meetings" } } },
        }, Ct));
        JsonElement plan = (await admin.GetFromJsonAsync<JsonElement>($"/api/v1/projects/{project}/activities", Ct))
            .GetProperty("milestones").EnumerateArray().Single(row => row.GetProperty("milestoneId").GetGuid() == period);
        JsonElement activity = plan.GetProperty("activities").EnumerateArray().Single();
        activity.GetProperty("plannedHours").GetDecimal().ShouldBe(40m);
        activity.GetProperty("tasks").GetArrayLength().ShouldBe(2);
        (await CoreHrApi.ErrorCodeAsync(await admin.PutAsJsonAsync($"/api/v1/projects/{project}/milestones/{period}/activities", new
        {
            Activities = new[] { new { EmployeeId = org.Requester, PlannedHours = 40m, Tasks = new[] { "Juggling" } } },
        }, Ct))).ShouldBe("ACTIVITY_TASK");

        await OkAsync(await DecideAsync(admin, request, "approve"));
        JsonElement invoice = await OkAsync(await admin.PostAsJsonAsync($"/api/v1/billing/requests/{request}/invoice", new { }, Ct));
        Guid invoiceId = invoice.GetProperty("id").GetGuid();
        invoice.GetProperty("amount").GetDecimal().ShouldBe(1800m);
        JsonElement line = invoice.GetProperty("lines").EnumerateArray().Single();
        line.GetProperty("kind").GetString().ShouldBe("Hours");
        line.GetProperty("quantity").GetDecimal().ShouldBe(36m);

        await OkAsync(await admin.PostAsync($"/api/v1/project-financials/{project}/invoices/{invoiceId}/cancel", null, Ct));
        JsonElement back = await admin.GetFromJsonAsync<JsonElement>($"/api/v1/billing/requests/{request}", Ct);
        back.GetProperty("status").GetString().ShouldBe("Approved");
        (await TriggerAsync(admin, project, period)).GetProperty("state").GetString().ShouldBe("Approved");
        (await OkAsync(await admin.PostAsJsonAsync($"/api/v1/billing/requests/{request}/invoice", new { }, Ct))).GetProperty("amount").GetDecimal().ShouldBe(1800m, "the request can be invoiced again");
    }
}
