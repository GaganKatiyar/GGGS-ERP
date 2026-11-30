using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Gggs.BuildingBlocks.Security;
using Shouldly;
using static Gggs.Api.IntegrationTests.DeliveryApi;

namespace Gggs.Api.IntegrationTests;

[Collection(nameof(ApiCollection))]
public sealed class SalesBookingTests(PeopleOsApiFactory factory)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    /// <summary>The department the bookings of a test belong to.</summary>
    private Guid bookedDepartment;

    /// <summary>Our company the contracts of a test are signed with.</summary>
    private Guid company;

    private async Task UnitAsync(HttpClient admin)
    {
        bookedDepartment = await CoreHrApi.DepartmentAsync(admin);
        company = await CoreHrApi.CreateAsync(admin, "/api/v1/organizations/companies", new { Code = CoreHrApi.Unique("CO"), Name = "Sales Co " + CoreHrApi.Unique("N"), CountryCode = "IN", CurrencyCode = "INR" });
    }

    private object Body(
        Guid? existingClient = null,
        Guid? existingProject = null,
        string model = "FixedPrice",
        string customerName = "",
        decimal value = 120_000m,
        object[]? milestones = null,
        object[]? rates = null,
        Dictionary<string, string>? custom = null,
        Guid? owner = null,
        Guid? sourceDeal = null)
        => new
        {
            SourceDealId = sourceDeal,
            TypeCode = existingProject is null ? "NEW_ORDER" : "CHANGE_REQUEST",
            OwnerEmployeeId = owner,
            ContractCompanyId = company,
            ExistingClientId = existingClient,
            Customer = existingClient is null
                ? new
                {
                    Name = customerName.Length == 0 ? "Seaboard " + CoreHrApi.Unique("N") : customerName,
                    Website = "seaboard.example",
                    GeographyCode = "CARIBBEAN",
                    DomainCode = "MANUFACTURING",
                    Address = "9000 W 67th Street",
                    City = "Shawnee",
                    CountryCode = "US",
                    NewsletterOptOut = false,
                }
                : null,
            Contacts = new[]
            {
                new { Salutation = "Mr.", Name = "Doug Engleman", JobTitle = "Director", Email = "doug@seaboard.example", RelationshipCode = "DELIVERY_SPOC" },
            },
            ExistingProjectId = existingProject,
            ProjectTitle = "Support AS 400 ERP",
            StartDate = Iso(new DateOnly(2021, 5, 1)),
            EndDate = Iso(new DateOnly(2021, 7, 31)),
            DepartmentId = bookedDepartment,
            Model = model,
            DeliveryLocationCode = "OFFSHORE",
            OfferingCodes = new[] { "INDUSTRY_INSURANCE" },
            Currency = "USD",
            PaymentTermDays = 30,
            BookedValue = value,
            BudgetedHours = 960m,
            BillingPeriod = model == "FixedPrice" ? null : "Monthly",
            Milestones = milestones ??
            [
                new { Description = "Kick-off advance", SharePercent = 40m, DueRule = "Immediate" },
                new { Description = "Go-live", SharePercent = 60m, DueRule = "SpecificDate", DueDate = Iso(new DateOnly(2021, 7, 31)) },
            ],
            Rates = rates ?? [],
            CustomValues = custom ?? [],
        };

    private static object Setup(string? code, Guid department, Guid pm) => new
    {
        CustomerCode = code,
        DepartmentId = department,
        CategoryCode = "DELIVERY",
        TechStackCodes = new[] { "JAVA" },
        SubTechStackCodes = Array.Empty<string>(),
        Team = new { ProjectManagerEmployeeId = pm },
    };

    private static async Task AttachAsync(HttpClient client, Guid bookingId, string purpose, string? type, string fileName = "signed.pdf")
    {
        using var file = new ByteArrayContent(Encoding.ASCII.GetBytes("%PDF-1.4\n% booking document\n"));
        file.Headers.ContentType = new MediaTypeHeaderValue("application/pdf");
        using var form = new MultipartFormDataContent { { file, "file", fileName }, { new StringContent(purpose), "purpose" } };
        if (type is not null)
        {
            form.Add(new StringContent(type), "documentTypeCode");
        }

        await OkAsync(await client.PostAsync($"/api/v1/sales/bookings/{bookingId}/attachments", form, Ct));
    }

    private static Task<HttpClient> SalesUserAsync(PeopleOsApiFactory factory, Guid employeeId)
        => factory.CreateScopedUserClientAsync(
            PlatformServicesApi.Email("sales"),
            employeeId,
            (Permissions.Sales.BookingCreate, DataScope.Own),
            (Permissions.Notification.InboxView, DataScope.Own));

    private static async Task<Guid> CreateAsync(HttpClient client, object body)
        => (await OkAsync(await client.PostAsJsonAsync("/api/v1/sales/bookings", body, Ct))).GetProperty("booking").GetProperty("id").GetGuid();

    /// <summary>The inbox of someone without a sign-in yet.</summary>
    private static async Task<string> InboxAsync(PeopleOsApiFactory factory, Guid employeeId)
    {
        using HttpClient person = await PlatformServicesApi.PersonAsync(factory, employeeId);
        return await InboxAsync(factory, person);
    }

    private static async Task<string> InboxAsync(PeopleOsApiFactory factory, HttpClient person)
    {
        await factory.DeliverEventsAsync();
        return (await person.GetFromJsonAsync<JsonElement>("/api/v1/notifications", Ct)).ToString();
    }

    [Fact]
    public async Task A_new_customer_booking_creates_the_customer_project_and_billing_milestones_on_approval()
    {
        using HttpClient admin = await factory.CreateAdminClientAsync();
        TestOrg org = await PlatformServicesApi.OrgAsync(admin);
        await UnitAsync(admin);
        await OkAsync(await admin.PutAsJsonAsync("/api/v1/master-data/currency-rates", new { Month = "2021-04-01", FromCurrency = "USD", ToCurrency = "INR", Rate = 74.5m }, Ct));

        using HttpClient sales = await SalesUserAsync(factory, org.Requester);
        string name = "Seaboard " + CoreHrApi.Unique("N");
        Guid id = await CreateAsync(sales, Body(customerName: name));

        JsonElement draft = await sales.GetFromJsonAsync<JsonElement>($"/api/v1/sales/bookings/{id}", Ct);
        draft.GetProperty("booking").GetProperty("category").GetString().ShouldBe("NN");
        // The server dates the booking today (the organisation's today, so allow a day either side of UTC).
        JsonElement saved = draft.GetProperty("booking");
        DateOnly bookedOn = DateOnly.Parse(saved.GetProperty("bookingDate").GetString()!, CultureInfo.InvariantCulture);
        Math.Abs(bookedOn.DayNumber - DateOnly.FromDateTime(DateTime.UtcNow).DayNumber).ShouldBeLessThanOrEqualTo(1);
        int fiscalYear = saved.GetProperty("fiscalYear").GetInt32();
        fiscalYear.ShouldBe(bookedOn.Month >= 4 ? bookedOn.Year : bookedOn.Year - 1);
        saved.GetProperty("reference").GetString()!.ShouldStartWith($"{fiscalYear}-{(fiscalYear + 1) % 100:D2}/Q{saved.GetProperty("quarter").GetInt32()}/SEA_");
        string[] missing = [.. draft.GetProperty("problems").EnumerateArray().Select(problem => problem.GetString()!)];
        missing.ShouldContain("Attach the MSA (required for a new customer)");
        missing.ShouldContain("Attach the documents for delivery");
        (await CoreHrApi.ErrorCodeAsync(await sales.PostAsync($"/api/v1/sales/bookings/{id}/submit", null, Ct))).ShouldBe("BOOKING_INCOMPLETE");

        await AttachAsync(sales, id, "Contract", "MSA");
        await AttachAsync(sales, id, "Delivery", null, "handover.pdf");
        (await OkAsync(await sales.PostAsync($"/api/v1/sales/bookings/{id}/submit", null, Ct))).GetProperty("booking").GetProperty("status").GetString().ShouldBe("Submitted");

        // A sales owner cannot approve, and cannot change a booking once it is submitted.
        (await sales.PostAsJsonAsync($"/api/v1/sales/approvals/{id}/approve", new { }, Ct)).StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        (await CoreHrApi.ErrorCodeAsync(await sales.PutAsJsonAsync($"/api/v1/sales/bookings/{id}", Body(customerName: name), Ct))).ShouldBe("BOOKING_LOCKED");

        // The approver reviews on the booking screen and may correct the value while it is pending.
        await OkAsync(await admin.PutAsJsonAsync($"/api/v1/sales/bookings/{id}", Body(customerName: name, value: 150_000m, owner: org.Requester), Ct));

        // The approver names only the project manager; they build the rest of the team in the project.
        JsonElement suggested = await admin.GetFromJsonAsync<JsonElement>($"/api/v1/sales/approvals/{id}/setup", Ct);
        suggested.GetProperty("setup").GetProperty("customerCode").GetString().ShouldNotBeNullOrWhiteSpace();
        string[] setupProblems = [.. suggested.GetProperty("problems").EnumerateArray().Select(problem => problem.GetString()!)];
        setupProblems.ShouldContain("Choose the project manager");
        setupProblems.ShouldNotContain(problem => problem.Contains("delivery manager", StringComparison.OrdinalIgnoreCase));

        HttpResponseMessage withoutTeam = await admin.PostAsJsonAsync($"/api/v1/sales/approvals/{id}/approve", new { }, Ct);
        (await CoreHrApi.ErrorCodeAsync(withoutTeam)).ShouldBe("BOOKING_SETUP");

        string code = CoreHrApi.Unique("SB").Replace("-", "", StringComparison.Ordinal);
        JsonElement approved = await OkAsync(await admin.PostAsJsonAsync($"/api/v1/sales/approvals/{id}/approve", new
        {
            Comment = "Welcome aboard",
            Setup = Setup(code, org.Department, org.Manager),
        }, Ct));
        JsonElement booking = approved.GetProperty("booking");
        booking.GetProperty("status").GetString().ShouldBe("Approved");
        booking.GetProperty("valueUsd").GetDecimal().ShouldBe(150_000m);
        booking.GetProperty("valueInr").GetDecimal().ShouldBe(11_175_000m, "May has no rate, so April's carries over");
        Guid clientId = booking.GetProperty("clientId").GetGuid();
        Guid projectId = booking.GetProperty("projectId").GetGuid();
        approved.GetProperty("can").GetProperty("delete").GetBoolean().ShouldBeFalse();
        (await CoreHrApi.ErrorCodeAsync(await admin.DeleteAsync($"/api/v1/sales/bookings/{id}", Ct))).ShouldBe("BOOKING_NOT_DRAFT");

        JsonElement customer = (await OkAsync(await admin.GetAsync($"/api/v1/clients/{clientId}", Ct))).GetProperty("client");
        customer.GetProperty("code").GetString().ShouldBe(code);
        customer.GetProperty("name").GetString().ShouldBe(name);
        customer.GetProperty("hasDeliveryContact").GetBoolean().ShouldBeTrue();

        JsonElement[] milestones = [.. (await admin.GetFromJsonAsync<JsonElement>($"/api/v1/projects/{projectId}/milestones", Ct)).EnumerateArray()];
        milestones.Select(milestone => milestone.GetProperty("name").GetString()).ShouldBe(["Kick-off advance", "Go-live"], ignoreOrder: true);
        milestones.Single(milestone => milestone.GetProperty("name").GetString() == "Kick-off advance").GetProperty("plannedDate").GetString().ShouldBe(Iso(bookedOn), "an immediate milestone falls due on the booking date");

        JsonElement finance = await admin.GetFromJsonAsync<JsonElement>($"/api/v1/project-financials/{projectId}", Ct);
        finance.GetProperty("contractValueOverride").GetDecimal().ShouldBe(150_000m);
        finance.GetProperty("milestones").EnumerateArray().Select(row => row.GetProperty("amount").GetDecimal()).Order().ShouldBe([60_000m, 90_000m]);

        // Approved bookings are locked; changes go in a new booking.
        (await CoreHrApi.ErrorCodeAsync(await admin.PutAsJsonAsync($"/api/v1/sales/bookings/{id}", Body(customerName: name, owner: org.Requester), Ct))).ShouldBe("BOOKING_NOT_OWNER");

        (await InboxAsync(factory, org.Manager)).ShouldContain("project.assigned");
        JsonElement project = (await admin.GetFromJsonAsync<JsonElement>($"/api/v1/projects/{projectId}", Ct)).GetProperty("project");
        project.GetProperty("projectManagerEmployeeId").GetGuid().ShouldBe(org.Manager);
        (project.TryGetProperty("deliveryManagerEmployeeId", out JsonElement deliveryManager) && deliveryManager.ValueKind != JsonValueKind.Null)
            .ShouldBeFalse("the project manager names the rest of the team in the project");
        (await InboxAsync(factory, sales)).ShouldContain("sales.booking-decided");

        JsonElement list = await sales.GetFromJsonAsync<JsonElement>($"/api/v1/sales/bookings?fiscalYear={fiscalYear}", Ct);
        JsonElement row = list.GetProperty("items").EnumerateArray().Single(item => item.GetProperty("id").GetGuid() == id);
        row.GetProperty("status").GetString().ShouldBe("Approved");
        row.TryGetProperty("projectStatus", out _).ShouldBeFalse("bookings show only their own status");
        row.GetProperty("bookedInr").GetDecimal().ShouldBe(11_175_000m);

        // Billing milestones: the booking's milestones with their project, amounts and billing state.
        JsonElement[] billing = [.. (await sales.GetFromJsonAsync<JsonElement>("/api/v1/sales/milestones", Ct)).GetProperty("items").EnumerateArray()
            .Where(item => item.GetProperty("bookingId").GetGuid() == id)];
        billing.Length.ShouldBe(2);
        billing.ShouldAllBe(item => item.GetProperty("projectId").GetGuid() == projectId && !item.GetProperty("estimated").GetBoolean());
        billing.Select(item => item.GetProperty("amount").GetDecimal()).Order().ShouldBe([60_000m, 90_000m]);
        JsonElement advance = billing.Single(item => item.GetProperty("name").GetString() == "Kick-off advance");
        advance.GetProperty("billing").GetString().ShouldBe("ReadyToBill", "an immediate milestone can be invoiced on the booking date");
        advance.GetProperty("delivery").GetString().ShouldBe("Planned");
        billing.Single(item => item.GetProperty("name").GetString() == "Go-live").GetProperty("billing").GetString().ShouldNotBe("NotApproved");
    }

    [Fact]
    public async Task A_won_crm_deal_follows_its_booking_to_the_customer_and_project_it_creates()
    {
        using HttpClient admin = await factory.CreateAdminClientAsync();
        TestOrg org = await PlatformServicesApi.OrgAsync(admin);
        await UnitAsync(admin);
        string name = "Seaboard " + CoreHrApi.Unique("N");
        Guid companyId = (await OkAsync(await admin.PostAsJsonAsync("/api/v1/crm/companies", new { Name = name, Lifecycle = "Opportunity", OwnerEmployeeId = org.Requester }, Ct)))
            .GetProperty("row").GetProperty("id").GetGuid();
        Guid dealId = (await OkAsync(await admin.PostAsJsonAsync("/api/v1/crm/deals", new { Name = "Support AS 400 ERP", CompanyId = companyId, Amount = 120_000m, Currency = "USD", CloseOn = Iso(DateOnly.FromDateTime(DateTime.UtcNow)), OwnerEmployeeId = org.Requester }, Ct)))
            .GetProperty("row").GetProperty("id").GetGuid();
        await OkAsync(await admin.PostAsJsonAsync($"/api/v1/crm/deals/{dealId}/win", new { }, Ct));
        (await admin.GetFromJsonAsync<JsonElement>($"/api/v1/crm/deals/{dealId}/booking-prefill", Ct)).GetProperty("customerName").GetString().ShouldBe(name);

        // The sales owner records the booking from the deal; the deal points at it at once.
        using HttpClient sales = await SalesUserAsync(factory, org.Requester);
        Guid id = await CreateAsync(sales, Body(customerName: name, sourceDeal: dealId));
        JsonElement deal = await admin.GetFromJsonAsync<JsonElement>($"/api/v1/crm/deals/{dealId}", Ct);
        deal.GetProperty("row").GetProperty("bookingId").GetGuid().ShouldBe(id);
        deal.GetProperty("row").GetProperty("bookingReference").GetString().ShouldNotBeNullOrWhiteSpace();
        deal.TryGetProperty("projectId", out JsonElement noProject).ShouldBeFalse(noProject.ToString());

        await AttachAsync(sales, id, "Contract", "MSA");
        await AttachAsync(sales, id, "Delivery", null, "handover.pdf");
        await OkAsync(await sales.PostAsync($"/api/v1/sales/bookings/{id}/submit", null, Ct));
        string code = CoreHrApi.Unique("SB").Replace("-", "", StringComparison.Ordinal);
        JsonElement booking = (await OkAsync(await admin.PostAsJsonAsync($"/api/v1/sales/approvals/{id}/approve", new { Setup = Setup(code, org.Department, org.Manager) }, Ct))).GetProperty("booking");

        // Approving it created the customer and project; the deal, its company and its handover all know.
        deal = await admin.GetFromJsonAsync<JsonElement>($"/api/v1/crm/deals/{dealId}", Ct);
        deal.GetProperty("clientId").GetGuid().ShouldBe(booking.GetProperty("clientId").GetGuid());
        deal.GetProperty("projectId").GetGuid().ShouldBe(booking.GetProperty("projectId").GetGuid());
        JsonElement company = await admin.GetFromJsonAsync<JsonElement>($"/api/v1/crm/companies/{companyId}", Ct);
        company.GetProperty("row").GetProperty("clientId").GetGuid().ShouldBe(booking.GetProperty("clientId").GetGuid());
        company.GetProperty("row").GetProperty("lifecycle").GetString().ShouldBe("Customer");
        Guid handoverId = deal.GetProperty("handover").GetProperty("id").GetGuid();
        JsonElement handover = await admin.GetFromJsonAsync<JsonElement>($"/api/v1/crm/handovers/{handoverId}", Ct);
        handover.GetProperty("items").EnumerateArray().Single(item => item.GetProperty("text").GetString()!.StartsWith("Booking approved", StringComparison.Ordinal)).GetProperty("done").GetBoolean().ShouldBeTrue();
        handover.GetProperty("row").GetProperty("projectId").GetGuid().ShouldBe(booking.GetProperty("projectId").GetGuid());
    }

    [Fact]
    public async Task An_existing_customer_and_project_get_a_new_booking_with_more_milestones()
    {
        using HttpClient admin = await factory.CreateAdminClientAsync();
        TestOrg org = await PlatformServicesApi.OrgAsync(admin);
        await UnitAsync(admin);
        Guid clientId = (await ClientAsync(admin)).GetProperty("client").GetProperty("id").GetGuid();
        using HttpClient owner = await SalesUserAsync(factory, org.Requester);

        // EN: an existing customer with a new project.
        Guid en = await CreateAsync(owner, Body(existingClient: clientId));
        JsonElement enView = await admin.GetFromJsonAsync<JsonElement>($"/api/v1/sales/bookings/{en}", Ct);
        enView.GetProperty("booking").GetProperty("category").GetString().ShouldBe("EN");
        enView.GetProperty("problems").EnumerateArray().Select(problem => problem.GetString()).ShouldContain("Attach the signed contract");

        await AttachAsync(owner, en, "Contract", "SOW");
        await AttachAsync(owner, en, "Delivery", null);
        await OkAsync(await owner.PostAsync($"/api/v1/sales/bookings/{en}/submit", null, Ct));

        JsonElement approved = (await OkAsync(await admin.PostAsJsonAsync($"/api/v1/sales/approvals/{en}/approve", new
        {
            Setup = Setup(null, org.Department, org.Manager),
        }, Ct))).GetProperty("booking");
        approved.GetProperty("clientId").GetGuid().ShouldBe(clientId);
        Guid projectId = approved.GetProperty("projectId").GetGuid();

        // EE: a T&M change booking on the same project adds its calendar milestones there.
        JsonElement generated = await OkAsync(await owner.PostAsJsonAsync("/api/v1/sales/billing-calendar", new { StartDate = "2021-05-01", EndDate = "2021-07-31", Period = "Monthly" }, Ct));
        object[] calendar = [.. generated.EnumerateArray().Select(item => (object)new
        {
            Description = item.GetProperty("description").GetString(),
            DueRule = "MilestoneCompletion",
            DueDate = item.GetProperty("dueDate").GetString(),
        })];
        calendar.Length.ShouldBe(3);
        object[] rateCard = [new { Role = "Developer", Unit = "PerMonth", Rate = 8000m, UnitsPerMonth = 1m, ContractUnits = 3m }];
        Guid ee = await CreateAsync(owner, Body(existingClient: clientId, existingProject: projectId, model: "TimeAndMaterial", milestones: calendar, rates: rateCard));
        JsonElement eeView = await admin.GetFromJsonAsync<JsonElement>($"/api/v1/sales/bookings/{ee}", Ct);
        eeView.GetProperty("booking").GetProperty("category").GetString().ShouldBe("EE");
        eeView.GetProperty("booking").GetProperty("bookedValue").GetDecimal().ShouldBe(24_000m);

        await AttachAsync(owner, ee, "Contract", "CHANGE_REQUEST");
        await AttachAsync(owner, ee, "Delivery", null);
        await OkAsync(await owner.PostAsync($"/api/v1/sales/bookings/{ee}/submit", null, Ct));

        await OkAsync(await admin.PostAsJsonAsync($"/api/v1/sales/approvals/{ee}/approve", new
        {
            Setup = Setup(null, org.Department, org.Finance),
        }, Ct));

        JsonElement[] milestones = [.. (await admin.GetFromJsonAsync<JsonElement>($"/api/v1/projects/{projectId}/milestones", Ct)).EnumerateArray()];
        milestones.Length.ShouldBe(5, "two from the first booking, three monthly ones from the change");
        (await InboxAsync(factory, org.Finance)).ShouldContain("project.assigned");
    }

    [Fact]
    public async Task Return_and_reject_need_a_reason_and_sales_owners_see_only_their_own_bookings()
    {
        using HttpClient admin = await factory.CreateAdminClientAsync();
        TestOrg org = await PlatformServicesApi.OrgAsync(admin);
        await UnitAsync(admin);
        using HttpClient mine = await SalesUserAsync(factory, org.Requester);
        using HttpClient other = await SalesUserAsync(factory, org.Deputy);

        Guid id = await CreateAsync(mine, Body());
        await AttachAsync(mine, id, "Contract", "MSA");
        await AttachAsync(mine, id, "Delivery", null);
        await OkAsync(await mine.PostAsync($"/api/v1/sales/bookings/{id}/submit", null, Ct));

        (await other.GetAsync($"/api/v1/sales/bookings/{id}", Ct)).StatusCode.ShouldBe(HttpStatusCode.NotFound);
        (await other.GetFromJsonAsync<JsonElement>("/api/v1/sales/bookings", Ct)).GetProperty("items").EnumerateArray()
            .ShouldNotContain(item => item.GetProperty("id").GetGuid() == id);
        (await mine.GetFromJsonAsync<JsonElement>("/api/v1/sales/bookings", Ct)).GetProperty("items").EnumerateArray()
            .ShouldContain(item => item.GetProperty("id").GetGuid() == id);

        (await CoreHrApi.ErrorCodeAsync(await admin.PostAsJsonAsync($"/api/v1/sales/approvals/{id}/return", new { Comment = " " }, Ct))).ShouldBe("BOOKING_COMMENT");
        (await OkAsync(await admin.PostAsJsonAsync($"/api/v1/sales/approvals/{id}/return", new { Comment = "Split the go-live milestone" }, Ct)))
            .GetProperty("booking").GetProperty("status").GetString().ShouldBe("Returned");

        // Returned: the owner edits and submits again; then it is rejected for good.
        await OkAsync(await mine.PutAsJsonAsync($"/api/v1/sales/bookings/{id}", Body(value: 130_000m), Ct));
        await OkAsync(await mine.PostAsync($"/api/v1/sales/bookings/{id}/submit", null, Ct));
        (await CoreHrApi.ErrorCodeAsync(await admin.PostAsJsonAsync($"/api/v1/sales/approvals/{id}/reject", new { }, Ct))).ShouldBe("BOOKING_COMMENT");
        JsonElement rejected = (await OkAsync(await admin.PostAsJsonAsync($"/api/v1/sales/approvals/{id}/reject", new { Comment = "Customer went elsewhere" }, Ct))).GetProperty("booking");
        rejected.GetProperty("status").GetString().ShouldBe("Rejected");
        rejected.GetProperty("decisionComment").GetString().ShouldBe("Customer went elsewhere");
        (await InboxAsync(factory, mine)).ShouldContain("Customer went elsewhere");

        // Only a draft can be deleted: not a rejected booking, even by a tenant administrator.
        (await admin.GetFromJsonAsync<JsonElement>($"/api/v1/sales/bookings/{id}", Ct)).GetProperty("can").GetProperty("delete").GetBoolean().ShouldBeFalse();
        (await CoreHrApi.ErrorCodeAsync(await admin.DeleteAsync($"/api/v1/sales/bookings/{id}", Ct))).ShouldBe("BOOKING_NOT_DRAFT");
        (await CoreHrApi.ErrorCodeAsync(await mine.DeleteAsync($"/api/v1/sales/bookings/{id}", Ct))).ShouldBe("BOOKING_NOT_DRAFT");

        // A tenant administrator deletes anyone's draft.
        Guid draft = await CreateAsync(mine, Body());
        (await admin.GetFromJsonAsync<JsonElement>($"/api/v1/sales/bookings/{draft}", Ct)).GetProperty("can").GetProperty("delete").GetBoolean().ShouldBeTrue();
        (await admin.GetFromJsonAsync<JsonElement>("/api/v1/sales/bookings", Ct)).GetProperty("items").EnumerateArray()
            .First(item => item.GetProperty("id").GetGuid() == draft).GetProperty("canDelete").GetBoolean().ShouldBeTrue();
        (await admin.DeleteAsync($"/api/v1/sales/bookings/{draft}", Ct)).StatusCode.ShouldBe(HttpStatusCode.NoContent);
        (await admin.GetAsync($"/api/v1/sales/bookings/{draft}", Ct)).StatusCode.ShouldBe(HttpStatusCode.NotFound);

        // Recorded on a colleague's behalf: whoever recorded it still sees it, edits it and submits it.
        Guid forColleague = await CreateAsync(mine, Body(owner: org.Deputy));
        (await mine.GetFromJsonAsync<JsonElement>("/api/v1/sales/bookings", Ct)).GetProperty("items").EnumerateArray()
            .ShouldContain(item => item.GetProperty("id").GetGuid() == forColleague);
        JsonElement recorder = (await mine.GetFromJsonAsync<JsonElement>($"/api/v1/sales/bookings/{forColleague}", Ct)).GetProperty("can");
        recorder.GetProperty("edit").GetBoolean().ShouldBeTrue();
        recorder.GetProperty("submit").GetBoolean().ShouldBeTrue();
        await OkAsync(await mine.PutAsJsonAsync($"/api/v1/sales/bookings/{forColleague}", Body(owner: org.Deputy, value: 90_000m), Ct));
        (await other.GetFromJsonAsync<JsonElement>($"/api/v1/sales/bookings/{forColleague}", Ct)).GetProperty("can").GetProperty("submit").GetBoolean().ShouldBeTrue();

        // Its own users delete their draft; a sales user who is not one of them never sees it.
        recorder.GetProperty("delete").GetBoolean().ShouldBeTrue();
        (await mine.GetFromJsonAsync<JsonElement>("/api/v1/sales/bookings", Ct)).GetProperty("items").EnumerateArray()
            .First(item => item.GetProperty("id").GetGuid() == forColleague).GetProperty("canDelete").GetBoolean().ShouldBeTrue();
        using HttpClient outsider = await SalesUserAsync(factory, org.Finance);
        (await outsider.DeleteAsync($"/api/v1/sales/bookings/{forColleague}", Ct)).StatusCode.ShouldBe(HttpStatusCode.NotFound);
        (await mine.DeleteAsync($"/api/v1/sales/bookings/{forColleague}", Ct)).StatusCode.ShouldBe(HttpStatusCode.NoContent);
        (await other.GetAsync($"/api/v1/sales/bookings/{forColleague}", Ct)).StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task A_required_custom_field_is_asked_and_a_removed_one_keeps_its_value()
    {
        using HttpClient admin = await factory.CreateAdminClientAsync();
        TestOrg org = await PlatformServicesApi.OrgAsync(admin);
        await UnitAsync(admin);
        string label = "Campaign " + CoreHrApi.Unique("F");
        JsonElement saved = await OkAsync(await admin.PostAsJsonAsync("/api/v1/sales/form-fields", new
        {
            Section = "Additional details", Label = label, Type = "Dropdown", Required = true, Options = new[] { "Website", "Event" },
        }, Ct));
        JsonElement field = saved.EnumerateArray().Single(row => row.GetProperty("label").GetString() == label);
        Guid fieldId = field.GetProperty("id").GetGuid();
        string key = field.GetProperty("key").GetString()!;

        try
        {
            JsonElement[] fields = [.. (await admin.GetFromJsonAsync<JsonElement>("/api/v1/sales/form-fields", Ct)).EnumerateArray()];
            fields.ShouldContain(row => row.GetProperty("key").GetString() == "customer.code" && !row.GetProperty("visible").GetBoolean());
            Guid core = fields.First(row => row.GetProperty("kind").GetString() == "Core").GetProperty("id").GetGuid();
            (await CoreHrApi.ErrorCodeAsync(await admin.PutAsJsonAsync($"/api/v1/sales/form-fields/{core}/config", new { Visible = false, Required = false }, Ct))).ShouldBe("FORM_FIELD_CORE");

            Guid id = await CreateAsync(admin, Body(owner: org.Requester));
            (await admin.GetFromJsonAsync<JsonElement>($"/api/v1/sales/bookings/{id}", Ct)).GetProperty("problems").EnumerateArray()
                .Select(problem => problem.GetString()).ShouldContain($"Fill in {label}");

            using HttpClient owner = await SalesUserAsync(factory, org.Requester);
            await OkAsync(await owner.PutAsJsonAsync($"/api/v1/sales/bookings/{id}", Body(custom: new() { [key] = "Event" }), Ct));
            (await owner.GetFromJsonAsync<JsonElement>($"/api/v1/sales/bookings/{id}", Ct)).GetProperty("problems").EnumerateArray()
                .Select(problem => problem.GetString()).ShouldNotContain($"Fill in {label}");

            await OkAsync(await admin.PostAsync($"/api/v1/sales/form-fields/{fieldId}/remove", null, Ct));
            (await admin.GetFromJsonAsync<JsonElement>("/api/v1/sales/form-fields", Ct)).EnumerateArray()
                .ShouldNotContain(row => row.GetProperty("id").GetGuid() == fieldId);
            (await admin.GetFromJsonAsync<JsonElement>($"/api/v1/sales/bookings/{id}", Ct)).GetProperty("booking").GetProperty("customValues").GetProperty(key).GetString().ShouldBe("Event");
        }
        finally
        {
            await admin.PostAsync($"/api/v1/sales/form-fields/{fieldId}/remove", null, Ct);
        }
    }

    [Fact]
    public async Task Currency_rates_are_entered_per_month_and_listed_by_financial_year()
    {
        using HttpClient admin = await factory.CreateAdminClientAsync();
        await OkAsync(await admin.PutAsJsonAsync("/api/v1/master-data/currency-rates", new { Month = "2019-06-17", FromCurrency = "usd", ToCurrency = "inr", Rate = 69.4m }, Ct));
        await OkAsync(await admin.PutAsJsonAsync("/api/v1/master-data/currency-rates", new { Month = "2019-06-01", FromCurrency = "USD", ToCurrency = "INR", Rate = 69.9m }, Ct));
        (await CoreHrApi.ErrorCodeAsync(await admin.PutAsJsonAsync("/api/v1/master-data/currency-rates", new { Month = "2019-06-01", FromCurrency = "USD", ToCurrency = "INR", Rate = 0m }, Ct)))
            .ShouldBe("CURRENCY_RATE_INVALID");

        JsonElement[] year = [.. (await admin.GetFromJsonAsync<JsonElement>("/api/v1/master-data/currency-rates?year=2019", Ct)).EnumerateArray()];
        JsonElement june = year.Single(rate => rate.GetProperty("month").GetString() == "2019-06-01");
        june.GetProperty("rate").GetDecimal().ShouldBe(69.9m, "the second save updates the month");
        june.GetProperty("fromCurrency").GetString().ShouldBe("USD");
        (await admin.GetFromJsonAsync<JsonElement>("/api/v1/master-data/currency-rates?year=2018", Ct)).EnumerateArray()
            .ShouldNotContain(rate => rate.GetProperty("month").GetString() == "2019-06-01");
    }
}
