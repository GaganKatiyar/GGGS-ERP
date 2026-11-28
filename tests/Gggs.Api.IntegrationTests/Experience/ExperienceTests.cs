using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Gggs.BuildingBlocks.Security;
using Gggs.Modules.Separation.Application;
using Microsoft.Extensions.DependencyInjection;
using Shouldly;
using static Gggs.Api.IntegrationTests.DeliveryApi;
using static Gggs.Api.IntegrationTests.PlatformServicesApi;

namespace Gggs.Api.IntegrationTests;

/// <summary>
/// M10 end to end: the asset register, expense claims and travel through reimbursement and
/// settlement, the helpdesk with SLA and a knowledge base, anonymous surveys with eNPS, rewards
/// with a points wallet and catalogue, and separation from resignation to settlement and alumni.
/// </summary>
[Collection(nameof(ApiCollection))]
public sealed class ExperienceTests(PeopleOsApiFactory factory)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static readonly (string, DataScope)[] Employee =
    [
        (Permissions.Self.AssetView, DataScope.Own),
        (Permissions.Self.ExpenseClaimCreate, DataScope.Own),
        (Permissions.Self.TravelRequestCreate, DataScope.Own),
        (Permissions.Self.TicketCreate, DataScope.Own),
        (Permissions.Self.SurveyRespond, DataScope.Own),
        (Permissions.Self.RewardView, DataScope.Own),
        (Permissions.Self.RecognitionGive, DataScope.Own),
        (Permissions.Self.ResignationSubmit, DataScope.Own),
    ];

    private async Task<(HttpClient Admin, Guid Department, Guid Person, HttpClient Self)> PersonAsync()
    {
        HttpClient admin = await factory.CreateAdminClientAsync();
        Guid department = await CoreHrApi.DepartmentAsync(admin);
        Guid person = await CoreHrApi.HireAsync(admin, department);
        HttpClient self = await factory.CreateScopedUserClientAsync(Email("emp"), person, Employee);
        return (admin, department, person, self);
    }

    private static JsonElement[] Rows(JsonElement array) => [.. array.EnumerateArray()];

    /// <summary>Null properties are left out of responses, so a missing one reads as null.</summary>
    private static bool Absent(JsonElement element, string name) => !element.TryGetProperty(name, out JsonElement value) || value.ValueKind == JsonValueKind.Null;

    private static async Task<Guid> CategoryAsync(HttpClient client, string path, string code)
        => (await client.GetFromJsonAsync<JsonElement[]>(path, Ct))!.First(row => row.GetProperty("code").GetString() == code).GetProperty("id").GetGuid();

    private static async Task<Guid> AssignLaptopAsync(HttpClient admin, Guid employee, decimal cost)
    {
        Guid laptop = await CategoryAsync(admin, "/api/v1/assets/categories", "LAPTOP");
        JsonElement registered = await OkAsync(await admin.PostAsJsonAsync("/api/v1/assets", new
        {
            Details = new { CategoryId = laptop, Name = "ThinkPad T14", Make = "Lenovo", Model = "T14", SerialNumber = $"SN-{Guid.NewGuid():N}"[..14], PurchaseDate = Iso(Today.AddMonths(-6)), PurchaseCost = cost },
        }, Ct));
        Guid id = registered.GetProperty("asset").GetProperty("id").GetGuid();
        await OkAsync(await admin.PostAsJsonAsync($"/api/v1/assets/{id}/assign", new { EmployeeId = employee }, Ct));
        return id;
    }

    [Fact]
    public async Task The_home_banner_shows_published_slides_in_their_window_to_their_audience_in_order()
    {
        using HttpClient admin = await factory.CreateAdminClientAsync();
        Guid department = await CoreHrApi.DepartmentAsync(admin);
        Guid elsewhere = await CoreHrApi.DepartmentAsync(admin);
        Guid person = await CoreHrApi.HireAsync(admin, department);
        using HttpClient self = await factory.CreateScopedUserClientAsync(Email("banner"), person, [(Permissions.Self.ProfileView, DataScope.Own)]);

        string today = DateOnly.FromDateTime(DateTime.UtcNow).ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);
        string yesterday = DateOnly.FromDateTime(DateTime.UtcNow.AddDays(-2)).ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);
        string marker = Guid.NewGuid().ToString("N");

        async Task<Guid> SlideAsync(string title, int position, string startsOn, string? endsOn, Guid[] departments, bool publish)
        {
            JsonElement saved = await OkAsync(await admin.PostAsJsonAsync("/api/v1/engagement/banners", new
            {
                title = $"{marker} {title}",
                body = "Sample",
                kind = "Holiday",
                actionLabel = "Open",
                actionLink = "/me/leave",
                startsOn,
                endsOn,
                position,
                audienceDepartmentIds = departments,
            }, Ct));
            Guid id = saved.GetProperty("id").GetGuid();
            if (publish)
            {
                await OkAsync(await admin.PostAsync($"/api/v1/engagement/banners/{id}/publish", null, Ct));
            }

            return id;
        }

        await SlideAsync("second", 20, today, null, [], publish: true);
        Guid first = await SlideAsync("first", 10, today, null, [department], publish: true);
        await SlideAsync("other department", 5, today, null, [elsewhere], publish: true);
        await SlideAsync("draft", 5, today, null, [], publish: false);
        await SlideAsync("ended", 5, yesterday, yesterday, [], publish: true);

        async Task<string[]> MineAsync() =>
            [.. (await self.GetFromJsonAsync<JsonElement[]>("/api/v1/me/banners", Ct))!
                .Select(row => row.GetProperty("title").GetString()!)
                .Where(title => title.StartsWith(marker, StringComparison.Ordinal))];

        (await MineAsync()).ShouldBe([$"{marker} first", $"{marker} second"]);

        (await self.PostAsJsonAsync("/api/v1/engagement/banners", new { title = "Not allowed" }, Ct)).StatusCode.ShouldBe(HttpStatusCode.Forbidden);

        (await admin.DeleteAsync($"/api/v1/engagement/banners/{first}", Ct)).StatusCode.ShouldBe(HttpStatusCode.NoContent);
        (await MineAsync()).ShouldBe([$"{marker} second"]);
    }

    [Fact]
    public async Task A_banner_picture_is_checked_stored_and_shown_only_to_its_audience()
    {
        using HttpClient admin = await factory.CreateAdminClientAsync();
        Guid department = await CoreHrApi.DepartmentAsync(admin);
        Guid elsewhere = await CoreHrApi.DepartmentAsync(admin);
        using HttpClient self = await factory.CreateScopedUserClientAsync(Email("banner-in"), await CoreHrApi.HireAsync(admin, department), [(Permissions.Self.ProfileView, DataScope.Own)]);
        using HttpClient other = await factory.CreateScopedUserClientAsync(Email("banner-out"), await CoreHrApi.HireAsync(admin, elsewhere), [(Permissions.Self.ProfileView, DataScope.Own)]);

        JsonElement saved = await OkAsync(await admin.PostAsJsonAsync("/api/v1/engagement/banners", new
        {
            title = "With a picture",
            kind = "Announcement",
            startsOn = DateOnly.FromDateTime(DateTime.UtcNow.AddDays(-1)).ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture),
            position = 1,
            audienceDepartmentIds = new[] { department },
        }, Ct));
        Guid id = saved.GetProperty("id").GetGuid();
        await OkAsync(await admin.PostAsync($"/api/v1/engagement/banners/{id}/publish", null, Ct));

        static MultipartFormDataContent Upload(byte[] bytes)
        {
            MultipartFormDataContent form = [];
            form.Add(new ByteArrayContent(bytes), "file", "picture.jpg");
            return form;
        }

        // Named .jpg, but not a picture: judged by its bytes, not its name.
        (await admin.PutAsync($"/api/v1/engagement/banners/{id}/image", Upload("<svg onload=alert(1)>"u8.ToArray()), Ct)).StatusCode.ShouldNotBe(HttpStatusCode.OK);

        byte[] jpeg = [0xFF, 0xD8, 0xFF, 0xE0, 0x00, 0x10, 0x4A, 0x46, 0x49, 0x46, 0x00, 0x01, 0x01, 0x00, 0x00, 0x01, 0x00, 0x01];
        JsonElement withImage = await OkAsync(await admin.PutAsync($"/api/v1/engagement/banners/{id}/image", Upload(jpeg), Ct));
        withImage.GetProperty("imageUrl").GetString()!.ShouldContain($"/banners/{id}/image?v=");

        (await self.PutAsync($"/api/v1/engagement/banners/{id}/image", Upload(jpeg), Ct)).StatusCode.ShouldBe(HttpStatusCode.Forbidden);

        JsonElement mine = (await self.GetFromJsonAsync<JsonElement[]>("/api/v1/me/banners", Ct))!.Single(row => row.GetProperty("id").GetGuid() == id);
        string url = mine.GetProperty("imageUrl").GetString()!;

        HttpResponseMessage shown = await self.GetAsync(url, Ct);
        shown.StatusCode.ShouldBe(HttpStatusCode.OK);
        shown.Content.Headers.ContentType!.MediaType.ShouldBe("image/jpeg");
        (await shown.Content.ReadAsByteArrayAsync(Ct)).ShouldBe(jpeg);

        (await other.GetAsync(url, Ct)).StatusCode.ShouldBe(HttpStatusCode.NotFound);

        await OkAsync(await admin.DeleteAsync($"/api/v1/engagement/banners/{id}/image", Ct));
        (await self.GetAsync(url, Ct)).StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task An_asset_is_assigned_seen_by_its_holder_and_returned()
    {
        (HttpClient admin, _, Guid person, HttpClient self) = await PersonAsync();
        using (admin)
        using (self)
        {
            Guid asset = await AssignLaptopAsync(admin, person, 90000m);
            JsonElement[] mine = (await self.GetFromJsonAsync<JsonElement[]>("/api/v1/me/assets", Ct))!;
            mine.ShouldContain(row => row.GetProperty("id").GetGuid() == asset);

            JsonElement returned = await OkAsync(await admin.PostAsJsonAsync($"/api/v1/assets/{asset}/return", new { Condition = "Good", Note = "Back in stock" }, Ct));
            returned.GetProperty("asset").GetProperty("status").GetString().ShouldBe("InStock");
            (await self.GetFromJsonAsync<JsonElement[]>("/api/v1/me/assets", Ct))!.ShouldNotContain(row => row.GetProperty("id").GetGuid() == asset);
        }
    }

    [Fact]
    public async Task A_claim_is_checked_against_policy_approved_and_reimbursed_through_payroll()
    {
        (HttpClient admin, _, Guid person, HttpClient self) = await PersonAsync();
        using (admin)
        using (self)
        {
            Guid meals = await CategoryAsync(self, "/api/v1/expenses/categories", "MEALS");
            JsonElement draft = await OkAsync(await self.PostAsJsonAsync("/api/v1/me/expenses", new { Title = "Client visit, Pune" }, Ct));
            Guid claim = draft.GetProperty("claim").GetProperty("id").GetGuid();

            object over = new { CategoryId = meals, Date = Iso(Today), Description = "Team dinner", Amount = 2400m, HasReceipt = true, Billable = false };
            HttpResponseMessage refused = await self.PutAsJsonAsync($"/api/v1/me/expenses/{claim}/lines", new[] { over }, Ct);
            refused.StatusCode.ShouldBe(HttpStatusCode.UnprocessableEntity);
            (await CoreHrApi.ErrorCodeAsync(refused)).ShouldBe("EXPENSE_POLICY");

            JsonElement saved = await OkAsync(await self.PutAsJsonAsync($"/api/v1/me/expenses/{claim}/lines", new object[]
            {
                new { CategoryId = meals, Date = Iso(Today), Description = "Team dinner", Amount = 2400m, HasReceipt = true, Billable = false, Justification = "Client dinner for six" },
                new { CategoryId = meals, Date = Iso(Today), Description = "Lunch", Amount = 400m, HasReceipt = false, Billable = true },
            }, Ct));
            saved.GetProperty("claim").GetProperty("total").GetDecimal().ShouldBe(2800m);
            saved.GetProperty("claim").GetProperty("policyFlags").GetInt32().ShouldBe(1);

            JsonElement submitted = await OkAsync(await self.PostAsync($"/api/v1/me/expenses/{claim}/submit", null, Ct));
            submitted.GetProperty("claim").GetProperty("status").GetString().ShouldBe("Approved");
            (await self.PostAsJsonAsync($"/api/v1/expenses/claims/{claim}/pay", new { Mode = "Payroll" }, Ct)).StatusCode.ShouldBe(HttpStatusCode.Forbidden);

            JsonElement paid = await OkAsync(await admin.PostAsJsonAsync($"/api/v1/expenses/claims/{claim}/pay", new { Mode = "Payroll" }, Ct));
            paid.GetProperty("claim").GetProperty("status").GetString().ShouldBe("Paid");
            JsonElement[] inputs = (await admin.GetFromJsonAsync<JsonElement[]>($"/api/v1/payroll/inputs?period={Iso(new DateOnly(Today.Year, Today.Month, 1))}&employeeId={person}", Ct))!;
            inputs.ShouldContain(input => input.GetProperty("kind").GetString() == "Reimbursement" && input.GetProperty("amount").GetDecimal() == 2800m);
        }
    }

    [Fact]
    public async Task A_trip_is_advanced_and_settled_against_its_claims()
    {
        (HttpClient admin, _, Guid person, HttpClient self) = await PersonAsync();
        using (admin)
        using (self)
        {
            JsonElement trip = await OkAsync(await self.PostAsJsonAsync("/api/v1/me/travel", new
            {
                Details = new { Purpose = "Client workshop", FromCity = "Bengaluru", ToCity = "Mumbai", DepartOn = Iso(Today.AddDays(-3)), ReturnOn = Iso(Today.AddDays(-1)), Mode = "Air", EstimatedCost = 20000m, AdvanceRequested = 5000m },
                Submit = true,
            }, Ct));
            Guid tripId = trip.GetProperty("id").GetGuid();
            trip.GetProperty("status").GetString().ShouldBe("Approved");
            await OkAsync(await admin.PostAsJsonAsync($"/api/v1/expenses/travel/{tripId}/advance", new { Amount = 5000m }, Ct));

            Guid hotel = await CategoryAsync(self, "/api/v1/expenses/categories", "HOTEL");
            Guid claim = (await OkAsync(await self.PostAsJsonAsync("/api/v1/me/expenses", new { Title = "Mumbai trip", TravelRequestId = tripId }, Ct))).GetProperty("claim").GetProperty("id").GetGuid();
            await OkAsync(await self.PutAsJsonAsync($"/api/v1/me/expenses/{claim}/lines", new[]
            {
                new { CategoryId = hotel, Date = Iso(Today.AddDays(-2)), Description = "Hotel, two nights", Amount = 3000m, HasReceipt = true, Billable = true },
            }, Ct));
            await OkAsync(await self.PostAsync($"/api/v1/me/expenses/{claim}/submit", null, Ct));

            JsonElement settled = await OkAsync(await admin.PostAsync($"/api/v1/expenses/travel/{tripId}/settle", null, Ct));
            settled.GetProperty("status").GetString().ShouldBe("Settled");
            settled.GetProperty("settlementAmount").GetDecimal().ShouldBe(-2000m);
            JsonElement[] inputs = (await admin.GetFromJsonAsync<JsonElement[]>($"/api/v1/payroll/inputs?period={Iso(new DateOnly(Today.Year, Today.Month, 1))}&employeeId={person}", Ct))!;
            inputs.ShouldContain(input => input.GetProperty("kind").GetString() == "Deduction" && input.GetProperty("amount").GetDecimal() == 2000m);
            JsonElement settledClaim = await OkAsync(await self.GetAsync($"/api/v1/expenses/claims/{claim}", Ct));
            settledClaim.GetProperty("claim").GetProperty("status").GetString().ShouldBe("Paid");
        }
    }

    [Fact]
    public async Task A_ticket_is_worked_with_internal_notes_resolved_rated_and_closed()
    {
        (HttpClient admin, _, _, HttpClient self) = await PersonAsync();
        using (admin)
        using (self)
        {
            JsonElement[] articles = (await self.GetFromJsonAsync<JsonElement[]>("/api/v1/helpdesk/knowledge?search=password", Ct))!;
            articles.ShouldNotBeEmpty();
            articles[0].GetProperty("title").GetString()!.ShouldContain("password", Case.Insensitive);

            Guid it = await CategoryAsync(self, "/api/v1/helpdesk/categories", "IT");
            JsonElement raised = await OkAsync(await self.PostAsJsonAsync("/api/v1/me/tickets", new { CategoryId = it, Subject = "VPN keeps dropping", Description = "Disconnects every 10 minutes.", Priority = "High" }, Ct));
            Guid ticket = raised.GetProperty("ticket").GetProperty("id").GetGuid();
            raised.GetProperty("ticket").GetProperty("number").GetString()!.ShouldStartWith("TKT-");
            DateTime created = raised.GetProperty("ticket").GetProperty("createdDate").GetDateTime();
            (raised.GetProperty("ticket").GetProperty("responseDueAt").GetDateTime() - created).TotalHours.ShouldBe(2, 0.1);

            await OkAsync(await admin.PostAsJsonAsync($"/api/v1/helpdesk/tickets/{ticket}/comments", new { Body = "Likely the old client version.", IsInternal = true }, Ct));
            (await self.PostAsJsonAsync($"/api/v1/helpdesk/tickets/{ticket}/comments", new { Body = "Sneaky note", IsInternal = true }, Ct)).StatusCode.ShouldBe(HttpStatusCode.Forbidden);
            JsonElement replied = await OkAsync(await admin.PostAsJsonAsync($"/api/v1/helpdesk/tickets/{ticket}/comments", new { Body = "Please update the VPN client to 5.2.", IsInternal = false }, Ct));
            replied.GetProperty("ticket").GetProperty("status").GetString().ShouldBe("InProgress");
            replied.GetProperty("ticket").GetProperty("firstRespondedAt").ValueKind.ShouldNotBe(JsonValueKind.Null);

            JsonElement requesterView = await OkAsync(await self.GetAsync($"/api/v1/helpdesk/tickets/{ticket}", Ct));
            requesterView.GetProperty("comments").GetArrayLength().ShouldBe(1);

            (await admin.PostAsJsonAsync($"/api/v1/helpdesk/tickets/{ticket}/status", new { Status = "Resolved" }, Ct)).StatusCode.ShouldBe(HttpStatusCode.UnprocessableEntity);
            await OkAsync(await admin.PostAsJsonAsync($"/api/v1/helpdesk/tickets/{ticket}/status", new { Status = "Resolved", Resolution = "Client updated to 5.2." }, Ct));
            await OkAsync(await self.PostAsJsonAsync($"/api/v1/me/tickets/{ticket}/rate", new { Rating = 5, Comment = "Quick fix" }, Ct));
            JsonElement closed = await OkAsync(await self.PostAsync($"/api/v1/me/tickets/{ticket}/close", null, Ct));
            closed.GetProperty("ticket").GetProperty("status").GetString().ShouldBe("Closed");
            closed.GetProperty("ticket").GetProperty("satisfactionRating").GetInt32().ShouldBe(5);
        }
    }

    [Fact]
    public async Task Inventory_goes_to_desks_and_rooms_by_category_and_stock_is_issued_from_a_store()
    {
        using HttpClient admin = await factory.CreateAdminClientAsync();
        string suffix = Guid.NewGuid().ToString("N")[..6];
        Guid PlaceId(JsonElement[] places, string name) => places.First(row => row.GetProperty("name").GetString() == name).GetProperty("id").GetGuid();

        JsonElement[] places = Rows(await OkAsync(await admin.PostAsJsonAsync("/api/v1/assets/places", new { Kind = "Office", Name = $"QA office {suffix}" }, Ct)));
        Guid office = PlaceId(places, $"QA office {suffix}");
        places = Rows(await OkAsync(await admin.PostAsJsonAsync("/api/v1/assets/places", new { ParentId = office, Kind = "Floor", Name = "Floor 3" }, Ct)));
        Guid floor = places.First(row => row.GetProperty("name").GetString() == "Floor 3" && row.GetProperty("parentId").GetGuid() == office).GetProperty("id").GetGuid();
        (await admin.PostAsJsonAsync("/api/v1/assets/places", new { ParentId = floor, Kind = "Floor", Name = "Nested floor" }, Ct)).StatusCode.ShouldBe(HttpStatusCode.UnprocessableEntity);
        await OkAsync(await admin.PostAsJsonAsync("/api/v1/assets/places", new { ParentId = floor, Kind = "Desk", Name = $"D-{suffix}" }, Ct));
        await OkAsync(await admin.PostAsJsonAsync("/api/v1/assets/places", new { ParentId = floor, Kind = "Room", Name = $"Room {suffix}", Capacity = 8 }, Ct));
        places = Rows(await OkAsync(await admin.PostAsJsonAsync("/api/v1/assets/places", new { ParentId = floor, Kind = "Store", Name = $"Store {suffix}" }, Ct)));
        Guid desk = PlaceId(places, $"D-{suffix}");
        Guid room = PlaceId(places, $"Room {suffix}");
        Guid store = PlaceId(places, $"Store {suffix}");
        places.First(row => row.GetProperty("id").GetGuid() == desk).GetProperty("path").GetString().ShouldBe($"QA office {suffix} › Floor 3");

        JsonElement[] categories = Rows(await OkAsync(await admin.GetAsync("/api/v1/assets/categories", Ct)));
        JsonElement monitorCategory = categories.First(row => row.GetProperty("code").GetString() == "MONITOR");
        monitorCategory.GetProperty("module").GetString().ShouldBe("It");
        Guid monitor = monitorCategory.GetProperty("id").GetGuid();
        Guid card = categories.First(row => row.GetProperty("code").GetString() == "ACCESS_CARD").GetProperty("id").GetGuid();
        JsonElement stationeryCategory = categories.First(row => row.GetProperty("code").GetString() == "STATIONERY");
        stationeryCategory.GetProperty("tracking").GetString().ShouldBe("Quantity");

        // A monitor bought into the store, placed on a desk, then back to the store.
        JsonElement registered = await OkAsync(await admin.PostAsJsonAsync("/api/v1/assets", new
        {
            Details = new { CategoryId = monitor, Name = "Dell U2723QE", SerialNumber = $"MON-{suffix}", PurchaseDate = Iso(Today.AddMonths(-2)), PurchaseCost = 32000m },
            StorePlaceId = store,
        }, Ct));
        Guid asset = registered.GetProperty("asset").GetProperty("id").GetGuid();
        registered.GetProperty("asset").GetProperty("storeName").GetString().ShouldBe($"Store {suffix}");
        JsonElement placed = await OkAsync(await admin.PostAsJsonAsync($"/api/v1/assets/{asset}/assign", new { Kind = "Place", PlaceId = desk, Accessories = "HDMI cable" }, Ct));
        placed.GetProperty("asset").GetProperty("holderKind").GetString().ShouldBe("Place");
        placed.GetProperty("asset").GetProperty("placeName").GetString().ShouldBe($"D-{suffix}");
        Rows(await OkAsync(await admin.GetAsync($"/api/v1/assets?placeId={desk}", Ct))).ShouldContain(row => row.GetProperty("id").GetGuid() == asset);
        Rows(await OkAsync(await admin.GetAsync("/api/v1/assets?module=Admin", Ct))).ShouldNotContain(row => row.GetProperty("id").GetGuid() == asset);
        JsonElement back = await OkAsync(await admin.PostAsJsonAsync($"/api/v1/assets/{asset}/return", new { Condition = "Good", StorePlaceId = store }, Ct));
        back.GetProperty("asset").GetProperty("status").GetString().ShouldBe("InStock");
        back.GetProperty("asset").GetProperty("holderKind").GetString().ShouldBe("None");

        // Access cards go to people only.
        Guid cardId = (await OkAsync(await admin.PostAsJsonAsync("/api/v1/assets", new { Details = new { CategoryId = card, Name = "Access card" } }, Ct))).GetProperty("asset").GetProperty("id").GetGuid();
        (await admin.PostAsJsonAsync($"/api/v1/assets/{cardId}/assign", new { Kind = "Place", PlaceId = room }, Ct)).StatusCode.ShouldBe(HttpStatusCode.UnprocessableEntity);

        // Stationery counted in the store and issued to a room, never below zero.
        JsonElement[] stock = Rows(await OkAsync(await admin.PostAsJsonAsync("/api/v1/assets/stock", new { CategoryId = stationeryCategory.GetProperty("id").GetGuid(), Name = $"A4 paper {suffix}", Unit = "reams", StorePlaceId = store, ReorderLevel = 5, OpeningQuantity = 10 }, Ct)));
        Guid paper = stock.First(row => row.GetProperty("name").GetString() == $"A4 paper {suffix}").GetProperty("id").GetGuid();
        JsonElement issued = await OkAsync(await admin.PostAsJsonAsync($"/api/v1/assets/stock/{paper}/issue", new { Quantity = 4, Target = "Room", PlaceId = room, Purpose = "Workshop" }, Ct));
        issued.GetProperty("quantity").GetDecimal().ShouldBe(6);
        (await admin.PostAsJsonAsync($"/api/v1/assets/stock/{paper}/issue", new { Quantity = 7, Target = "Room", PlaceId = room }, Ct)).StatusCode.ShouldBe(HttpStatusCode.UnprocessableEntity);
        JsonElement received = await OkAsync(await admin.PostAsJsonAsync($"/api/v1/assets/stock/{paper}/receive", new { Quantity = 20, UnitCost = 245m, Vendor = "Office Mart" }, Ct));
        received.GetProperty("quantity").GetDecimal().ShouldBe(26);
        Rows(await OkAsync(await admin.GetAsync($"/api/v1/assets/stock/movements?stockItemId={paper}", Ct)))
            .ShouldContain(row => row.GetProperty("kind").GetString() == "Issued" && row.GetProperty("targetName").GetString() == $"Room {suffix}");
        (await OkAsync(await admin.GetAsync("/api/v1/assets/dashboard?module=Admin", Ct))).GetProperty("stockItems").GetInt32().ShouldBeGreaterThan(0);
    }

    [Fact]
    public async Task A_request_type_routes_to_its_team_waits_for_the_manager_and_pauses_while_waiting_on_the_requester()
    {
        using HttpClient admin = await factory.CreateAdminClientAsync();
        Guid department = await CoreHrApi.DepartmentAsync(admin);
        Guid managerId = await CoreHrApi.HireAsync(admin, department);
        Guid person = await CoreHrApi.HireAsync(admin, department, managerId);
        Guid firstAgent = await CoreHrApi.HireAsync(admin, department);
        Guid secondAgent = await CoreHrApi.HireAsync(admin, department);
        using HttpClient self = await factory.CreateScopedUserClientAsync(Email("req"), person, Employee);
        using HttpClient manager = await factory.CreateScopedUserClientAsync(Email("mgr"), managerId, Employee);
        using HttpClient agent = await factory.CreateScopedUserClientAsync(Email("hd-agent"), secondAgent, (Permissions.Helpdesk.TicketView, DataScope.Own));

        string suffix = Guid.NewGuid().ToString("N")[..6].ToUpperInvariant();
        JsonElement[] teams = Rows(await OkAsync(await admin.PostAsJsonAsync("/api/v1/helpdesk/teams", new { Name = $"Desktop {suffix}", LeadEmployeeId = firstAgent, Assignment = "RoundRobin", MemberEmployeeIds = new[] { firstAgent, secondAgent } }, Ct)));
        Guid team = teams.First(row => row.GetProperty("name").GetString() == $"Desktop {suffix}").GetProperty("id").GetGuid();
        JsonElement[] desks = Rows(await OkAsync(await admin.PostAsJsonAsync("/api/v1/helpdesk/categories", new { Code = $"QA{suffix}", Name = $"QA desk {suffix}", ResponseHours = 4, ResolutionHours = 24, IsConfidential = false, DefaultTeamId = team, Color = "#2f6fd6", Icon = "desktop" }, Ct)));
        Guid desk = desks.First(row => row.GetProperty("code").GetString() == $"QA{suffix}").GetProperty("id").GetGuid();
        await OkAsync(await admin.PostAsJsonAsync($"/api/v1/helpdesk/categories/{desk}/request-types", new { Name = "Mouse or keyboard", Approval = "None" }, Ct));
        desks = Rows(await OkAsync(await admin.PostAsJsonAsync($"/api/v1/helpdesk/categories/{desk}/request-types", new
        {
            Name = "Software installation",
            Approval = "ReportingManager",
            ResponseHours = 2,
            ResolutionHours = 8,
            Fields = new[] { new { Label = "Software", Kind = "Text", Required = true } },
        }, Ct)));
        JsonElement[] types = [.. desks.First(row => row.GetProperty("id").GetGuid() == desk).GetProperty("requestTypes").EnumerateArray()];
        Guid mouse = types.First(row => row.GetProperty("name").GetString() == "Mouse or keyboard").GetProperty("id").GetGuid();
        Guid software = types.First(row => row.GetProperty("name").GetString() == "Software installation").GetProperty("id").GetGuid();

        // No approval: straight to the team's first member.
        JsonElement plain = await OkAsync(await self.PostAsJsonAsync("/api/v1/me/tickets", new { CategoryId = desk, RequestTypeId = mouse, Subject = "Mouse broken", Description = "Left click fails." }, Ct));
        plain.GetProperty("ticket").GetProperty("assigneeEmployeeId").GetGuid().ShouldBe(firstAgent);
        plain.GetProperty("ticket").GetProperty("teamId").GetGuid().ShouldBe(team);

        // Needs the manager first, and its own fields filled in.
        (await self.PostAsJsonAsync("/api/v1/me/tickets", new { CategoryId = desk, RequestTypeId = software, Subject = "Install SSMS", Description = "For reports." }, Ct)).StatusCode.ShouldBe(HttpStatusCode.UnprocessableEntity);
        JsonElement pending = await OkAsync(await self.PostAsJsonAsync("/api/v1/me/tickets", new
        {
            CategoryId = desk,
            RequestTypeId = software,
            Subject = "Install SSMS",
            Description = "For reports.",
            Fields = new Dictionary<string, string> { ["Software"] = "SSMS 21" },
            Cc = new[] { managerId },
        }, Ct));
        Guid ticket = pending.GetProperty("ticket").GetProperty("id").GetGuid();
        pending.GetProperty("ticket").GetProperty("status").GetString().ShouldBe("PendingApproval");
        pending.GetProperty("ticket").GetProperty("approverEmployeeId").GetGuid().ShouldBe(managerId);
        Absent(pending.GetProperty("ticket"), "assigneeEmployeeId").ShouldBeTrue();
        pending.GetProperty("fields")[0].GetProperty("value").GetString().ShouldBe("SSMS 21");

        Rows(await OkAsync(await manager.GetAsync("/api/v1/me/tickets/approvals", Ct))).ShouldContain(row => row.GetProperty("id").GetGuid() == ticket);
        (await self.PostAsJsonAsync($"/api/v1/me/tickets/{ticket}/approve", new { Note = "Self-approval" }, Ct)).StatusCode.ShouldBe(HttpStatusCode.NotFound);
        JsonElement approved = await OkAsync(await manager.PostAsJsonAsync($"/api/v1/me/tickets/{ticket}/approve", new { Note = "Fine" }, Ct));
        approved.GetProperty("ticket").GetProperty("status").GetString().ShouldBe("Open");
        approved.GetProperty("ticket").GetProperty("approval").GetString().ShouldBe("Approved");
        approved.GetProperty("ticket").GetProperty("assigneeEmployeeId").GetGuid().ShouldBe(secondAgent);

        // The second agent works it as a team member: asking the requester pauses the clock.
        JsonElement waiting = await OkAsync(await agent.PostAsJsonAsync($"/api/v1/helpdesk/tickets/{ticket}/status", new { Status = "WaitingOnRequester", Note = "Which edition?" }, Ct));
        Absent(waiting.GetProperty("ticket"), "pausedAt").ShouldBeFalse();
        JsonElement answered = await OkAsync(await self.PostAsJsonAsync($"/api/v1/helpdesk/tickets/{ticket}/comments", new { Body = "Developer edition." }, Ct));
        answered.GetProperty("ticket").GetProperty("status").GetString().ShouldBe("InProgress");
        Absent(answered.GetProperty("ticket"), "pausedAt").ShouldBeTrue();

        // Files and people copied in.
        using var upload = new MultipartFormDataContent();
        var png = new ByteArrayContent([0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 1, 2, 3, 4]);
        png.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue("image/png");
        upload.Add(png, "file", "error.png");
        JsonElement file = await OkAsync(await self.PostAsync($"/api/v1/helpdesk/tickets/{ticket}/attachments", upload, Ct));
        file.GetProperty("contentType").GetString().ShouldBe("image/png");
        (await agent.GetByteArrayAsync($"/api/v1/helpdesk/tickets/{ticket}/attachments/{file.GetProperty("id").GetGuid()}/content", Ct)).Length.ShouldBe(12);
        JsonElement view = await OkAsync(await manager.GetAsync($"/api/v1/helpdesk/tickets/{ticket}", Ct));
        view.GetProperty("cc")[0].GetProperty("id").GetGuid().ShouldBe(managerId);
        view.GetProperty("attachments").GetArrayLength().ShouldBe(1);

        JsonElement dashboard = await OkAsync(await admin.GetAsync("/api/v1/helpdesk/dashboard", Ct));
        dashboard.GetProperty("desks").EnumerateArray().ShouldContain(row => row.GetProperty("categoryId").GetGuid() == desk && row.GetProperty("open").GetInt32() == 2);
        dashboard.GetProperty("trend").GetArrayLength().ShouldBe(14);
    }

    [Fact]
    public async Task Confidential_tickets_are_hidden_from_helpdesk_viewers()
    {
        (HttpClient admin, _, Guid person, HttpClient self) = await PersonAsync();
        Guid agentId = await CoreHrApi.HireAsync(admin, await CoreHrApi.DepartmentAsync(admin));
        using HttpClient agent = await factory.CreateScopedUserClientAsync(Email("agent"), agentId, (Permissions.Helpdesk.TicketView, DataScope.Tenant));
        using (admin)
        using (self)
        {
            Guid grievance = await CategoryAsync(self, "/api/v1/helpdesk/categories", "GRIEVANCE");
            Guid hr = await CategoryAsync(self, "/api/v1/helpdesk/categories", "HR");
            Guid secret = (await OkAsync(await self.PostAsJsonAsync("/api/v1/me/tickets", new { CategoryId = grievance, Subject = "A concern", Description = "Details." }, Ct))).GetProperty("ticket").GetProperty("id").GetGuid();
            Guid open = (await OkAsync(await self.PostAsJsonAsync("/api/v1/me/tickets", new { CategoryId = hr, Subject = "Address letter", Description = "For a visa." }, Ct))).GetProperty("ticket").GetProperty("id").GetGuid();

            JsonElement[] seen = (await agent.GetFromJsonAsync<JsonElement[]>("/api/v1/helpdesk/tickets", Ct))!;
            seen.ShouldContain(row => row.GetProperty("id").GetGuid() == open);
            seen.ShouldNotContain(row => row.GetProperty("id").GetGuid() == secret);
            (await agent.GetAsync($"/api/v1/helpdesk/tickets/{secret}", Ct)).StatusCode.ShouldBe(HttpStatusCode.NotFound);
            (await admin.GetFromJsonAsync<JsonElement[]>("/api/v1/helpdesk/tickets", Ct))!.ShouldContain(row => row.GetProperty("id").GetGuid() == secret);
            _ = person;
        }
    }

    [Fact]
    public async Task An_anonymous_survey_reports_only_once_enough_people_answer()
    {
        HttpClient admin = await factory.CreateAdminClientAsync();
        Guid department = await CoreHrApi.DepartmentAsync(admin);
        List<HttpClient> people = [];
        for (int index = 0; index < 3; index++)
        {
            Guid employee = await CoreHrApi.HireAsync(admin, department);
            people.Add(await factory.CreateScopedUserClientAsync(Email($"s{index}"), employee, Employee));
        }

        using (admin)
        {
            JsonElement[] pulse = (await admin.GetFromJsonAsync<JsonElement[]>("/api/v1/engagement/templates/pulse", Ct))!;
            JsonElement draft = await OkAsync(await admin.PostAsJsonAsync("/api/v1/engagement/surveys", new
            {
                Title = $"Pulse {Guid.NewGuid():N}"[..14],
                IsAnonymous = true,
                Questions = pulse,
                AudienceDepartmentIds = new[] { department },
                OpensOn = Iso(Today),
                ClosesOn = Iso(Today.AddDays(14)),
            }, Ct));
            Guid survey = draft.GetProperty("survey").GetProperty("id").GetGuid();
            JsonElement published = await OkAsync(await admin.PostAsync($"/api/v1/engagement/surveys/{survey}/publish", null, Ct));
            published.GetProperty("survey").GetProperty("status").GetString().ShouldBe("Open");
            published.GetProperty("survey").GetProperty("invitedCount").GetInt32().ShouldBe(3);

            int[] scores = [10, 9, 3];
            for (int index = 0; index < 3; index++)
            {
                HttpClient person = people[index];
                (await person.GetFromJsonAsync<JsonElement[]>("/api/v1/me/surveys", Ct))!.ShouldContain(row => row.GetProperty("id").GetGuid() == survey && !row.GetProperty("responded").GetBoolean());
                var answers = new Dictionary<string, string> { ["enps"] = scores[index].ToString(System.Globalization.CultureInfo.InvariantCulture), ["manager"] = "4", ["workload"] = "3", ["recognition"] = "4", ["tools"] = "5", ["stay"] = "Yes" };
                (await person.PostAsJsonAsync($"/api/v1/me/surveys/{survey}/respond", new { Answers = answers }, Ct)).StatusCode.ShouldBe(HttpStatusCode.NoContent);
                if (index == 1)
                {
                    JsonElement early = await OkAsync(await admin.GetAsync($"/api/v1/engagement/surveys/{survey}/results", Ct));
                    early.GetProperty("suppressed").GetBoolean().ShouldBeTrue();
                }
            }

            (await people[0].PostAsJsonAsync($"/api/v1/me/surveys/{survey}/respond", new { Answers = new Dictionary<string, string> { ["enps"] = "5" } }, Ct)).StatusCode.ShouldBe(HttpStatusCode.UnprocessableEntity);
            JsonElement results = await OkAsync(await admin.GetAsync($"/api/v1/engagement/surveys/{survey}/results", Ct));
            results.GetProperty("suppressed").GetBoolean().ShouldBeFalse();
            results.GetProperty("promoters").GetInt32().ShouldBe(2);
            results.GetProperty("detractors").GetInt32().ShouldBe(1);
            results.GetProperty("enps").GetDouble().ShouldBe(33.3, 0.05);
            results.GetProperty("byDepartment").GetArrayLength().ShouldBe(1);
        }

        foreach (HttpClient person in people)
        {
            person.Dispose();
        }
    }

    [Fact]
    public async Task Recognition_fills_the_wallet_within_the_allowance_and_points_buy_rewards()
    {
        HttpClient admin = await factory.CreateAdminClientAsync();
        Guid department = await CoreHrApi.DepartmentAsync(admin);
        Guid giverId = await CoreHrApi.HireAsync(admin, department);
        Guid receiverId = await CoreHrApi.HireAsync(admin, department);
        using HttpClient giver = await factory.CreateScopedUserClientAsync(Email("giver"), giverId, Employee);
        using HttpClient receiver = await factory.CreateScopedUserClientAsync(Email("receiver"), receiverId, Employee);
        using (admin)
        {
            JsonElement[] types = (await giver.GetFromJsonAsync<JsonElement[]>("/api/v1/rewards/types", Ct))!;
            Guid teamPlayer = types.First(type => type.GetProperty("code").GetString() == "TEAM_PLAYER").GetProperty("id").GetGuid();
            Guid customerHero = types.First(type => type.GetProperty("code").GetString() == "CUSTOMER_HERO").GetProperty("id").GetGuid();

            for (int index = 0; index < 5; index++)
            {
                JsonElement given = await OkAsync(await giver.PostAsJsonAsync("/api/v1/rewards/recognitions", new { RecipientEmployeeId = receiverId, TypeId = teamPlayer, Message = $"Thanks for the help #{index}" }, Ct));
                given.GetProperty("status").GetString().ShouldBe("Approved");
            }

            HttpResponseMessage overAllowance = await giver.PostAsJsonAsync("/api/v1/rewards/recognitions", new { RecipientEmployeeId = receiverId, TypeId = teamPlayer, Message = "One more" }, Ct);
            (await CoreHrApi.ErrorCodeAsync(overAllowance)).ShouldBe("RECOGNITION_ALLOWANCE");
            (await giver.PostAsJsonAsync("/api/v1/rewards/recognitions", new { RecipientEmployeeId = receiverId, TypeId = customerHero, Message = "Not my report" }, Ct)).StatusCode.ShouldBe(HttpStatusCode.Forbidden);
            (await giver.PostAsJsonAsync("/api/v1/rewards/recognitions", new { RecipientEmployeeId = giverId, TypeId = teamPlayer, Message = "Me" }, Ct)).StatusCode.ShouldBe(HttpStatusCode.UnprocessableEntity);

            JsonElement wallet = await OkAsync(await receiver.GetAsync("/api/v1/me/rewards", Ct));
            wallet.GetProperty("balance").GetInt32().ShouldBe(500);
            (await receiver.GetFromJsonAsync<JsonElement[]>("/api/v1/rewards/feed", Ct))!.ShouldContain(row => row.GetProperty("recipientEmployeeId").GetGuid() == receiverId);

            JsonElement[] catalog = (await receiver.GetFromJsonAsync<JsonElement[]>("/api/v1/rewards/catalog", Ct))!;
            Guid voucher = catalog.First(item => item.GetProperty("pointsCost").GetInt32() == 500).GetProperty("id").GetGuid();
            Guid hoodie = catalog.First(item => item.GetProperty("pointsCost").GetInt32() == 1200).GetProperty("id").GetGuid();
            (await CoreHrApi.ErrorCodeAsync(await receiver.PostAsJsonAsync("/api/v1/me/rewards/redeem", new { ItemId = hoodie }, Ct))).ShouldBe("POINTS_INSUFFICIENT");

            JsonElement redemption = await OkAsync(await receiver.PostAsJsonAsync("/api/v1/me/rewards/redeem", new { ItemId = voucher }, Ct));
            (await OkAsync(await receiver.GetAsync("/api/v1/me/rewards", Ct))).GetProperty("balance").GetInt32().ShouldBe(0);
            await OkAsync(await admin.PostAsJsonAsync($"/api/v1/rewards/redemptions/{redemption.GetProperty("id").GetGuid()}/cancel", new { Note = "Out of vouchers" }, Ct));
            (await OkAsync(await receiver.GetAsync("/api/v1/me/rewards", Ct))).GetProperty("balance").GetInt32().ShouldBe(500);

            await OkAsync(await admin.PostAsJsonAsync("/api/v1/rewards/points/adjust", new { EmployeeId = receiverId, Points = 700, Note = "Hackathon winner" }, Ct));
            JsonElement hoodieRedemption = await OkAsync(await receiver.PostAsJsonAsync("/api/v1/me/rewards/redeem", new { ItemId = hoodie }, Ct));
            JsonElement fulfilled = await OkAsync(await admin.PostAsJsonAsync($"/api/v1/rewards/redemptions/{hoodieRedemption.GetProperty("id").GetGuid()}/fulfil", new { Note = "Size M" }, Ct));
            fulfilled.GetProperty("status").GetString().ShouldBe("Fulfilled");
            JsonElement[] ledger = (await receiver.GetFromJsonAsync<JsonElement[]>("/api/v1/me/rewards/ledger", Ct))!;
            ledger.Sum(entry => entry.GetProperty("points").GetInt32()).ShouldBe(0);
        }
    }

    [Fact]
    public async Task A_resignation_runs_through_clearance_settlement_and_letters()
    {
        (HttpClient admin, _, Guid person, HttpClient self) = await PersonAsync();
        using (admin)
        using (self)
        {
            Guid structure = (await admin.GetFromJsonAsync<JsonElement[]>("/api/v1/payroll/structures", Ct))!
                .First(row => row.GetProperty("code").GetString() == "STANDARD").GetProperty("id").GetGuid();
            await OkAsync(await admin.PostAsJsonAsync($"/api/v1/payroll/employees/{person}/salary", new { StructureId = structure, AnnualCtc = 1200000m, EffectiveFrom = "2024-01-15", Reason = "Hire" }, Ct));
            await AssignLaptopAsync(admin, person, 60000m);

            DateOnly lastDay = Today.AddDays(30);
            JsonElement resigned = await OkAsync(await self.PostAsJsonAsync("/api/v1/me/separation", new { Reason = "Moving to another city", RequestedLastDay = Iso(lastDay) }, Ct));
            Guid caseId = resigned.GetProperty("case").GetProperty("id").GetGuid();
            resigned.GetProperty("case").GetProperty("status").GetString().ShouldBe("Approved");
            resigned.GetProperty("case").GetProperty("shortfallDays").GetInt32().ShouldBe(30);
            JsonElement[] clearance = [.. resigned.GetProperty("clearance").EnumerateArray()];
            clearance.ShouldContain(item => item.GetProperty("area").GetString() == "Assets" && item.GetProperty("recoveryAmount").GetDecimal() > 0);
            (await CoreHrApi.ErrorCodeAsync(await self.PostAsJsonAsync("/api/v1/me/separation", new { Reason = "Again" }, Ct))).ShouldBe("SEPARATION_OPEN");
            (await admin.GetFromJsonAsync<JsonElement>($"/api/v1/employees/{person}", Ct)).GetProperty("status").GetString().ShouldBe("OnNotice");

            await OkAsync(await self.PutAsJsonAsync("/api/v1/me/separation/interview", new { PrimaryReason = "Relocation", OverallRating = 4, WouldRecommend = true, WouldReturn = true, WhatWentWell = "The team" }, Ct));
            JsonElement calculated = await OkAsync(await admin.PostAsync($"/api/v1/separation/cases/{caseId}/settlement/calculate", null, Ct));
            string[] codes = [.. calculated.GetProperty("settlement").GetProperty("lines").EnumerateArray().Select(line => line.GetProperty("code").GetString()!)];
            codes.ShouldContain("SALARY");
            codes.ShouldContain("NOTICE_RECOVERY");
            codes.ShouldContain("RECOVERY");
            (await CoreHrApi.ErrorCodeAsync(await admin.PostAsync($"/api/v1/separation/cases/{caseId}/settlement/approve", null, Ct))).ShouldBe("SETTLEMENT_CLEARANCE");

            foreach (JsonElement item in clearance)
            {
                string status = item.GetProperty("area").GetString() == "Assets" ? "Waived" : "Cleared";
                await OkAsync(await admin.PostAsJsonAsync($"/api/v1/separation/clearance/{item.GetProperty("id").GetGuid()}", new { Status = status }, Ct));
            }

            await OkAsync(await admin.PutAsJsonAsync($"/api/v1/separation/cases/{caseId}/terms", new { LastWorkingDay = Iso(lastDay), ShortfallWaived = true, EligibleForRehire = true }, Ct));
            JsonElement recalculated = await OkAsync(await admin.PostAsync($"/api/v1/separation/cases/{caseId}/settlement/calculate", null, Ct));
            codes = [.. recalculated.GetProperty("settlement").GetProperty("lines").EnumerateArray().Select(line => line.GetProperty("code").GetString()!)];
            codes.ShouldNotContain("NOTICE_RECOVERY");
            codes.ShouldNotContain("RECOVERY");
            await OkAsync(await admin.PostAsJsonAsync($"/api/v1/separation/cases/{caseId}/settlement/lines", new { Code = "BONUS", Label = "Pro-rata bonus", IsDeduction = false, Amount = 15000m }, Ct));
            await OkAsync(await admin.PostAsync($"/api/v1/separation/cases/{caseId}/settlement/approve", null, Ct));
            JsonElement paid = await SettlementPayroll.PayAsync(factory, admin, caseId, "NEFT-123");
            paid.GetProperty("status").GetString().ShouldBe("Paid");
            paid.GetProperty("net").GetDecimal().ShouldBeGreaterThan(15000m);

            JsonElement lettered = await OkAsync(await admin.PostAsync($"/api/v1/separation/cases/{caseId}/letters", null, Ct));
            lettered.GetProperty("case").GetProperty("relievingLetterId").ValueKind.ShouldNotBe(JsonValueKind.Null);
            lettered.GetProperty("case").GetProperty("experienceLetterId").ValueKind.ShouldNotBe(JsonValueKind.Null);
            JsonElement mine = await OkAsync(await self.GetAsync("/api/v1/me/separation", Ct));
            mine.GetProperty("settlement").GetProperty("status").GetString().ShouldBe("Paid");
        }
    }

    [Fact]
    public async Task An_exit_takes_effect_after_the_last_day_and_joins_the_alumni()
    {
        HttpClient admin = await factory.CreateAdminClientAsync();
        Guid person = await CoreHrApi.HireAsync(admin, await CoreHrApi.DepartmentAsync(admin));
        using (admin)
        {
            JsonElement started = await OkAsync(await admin.PostAsJsonAsync("/api/v1/separation/cases", new
            {
                EmployeeId = person,
                Type = "ContractEnd",
                Reason = "Fixed-term contract ended",
                NoticeDate = Iso(Today.AddDays(-30)),
                LastWorkingDay = Iso(Today.AddDays(-1)),
            }, Ct));
            Guid caseId = started.GetProperty("case").GetProperty("id").GetGuid();

            int exited = 0;
            await factory.RunAsWorkerAsync(PeopleOsApiFactory.SeededTenantId, async services => exited = await services.GetRequiredService<SeparationService>().SweepAsync(Ct));
            exited.ShouldBeGreaterThanOrEqualTo(1);

            (await admin.GetFromJsonAsync<JsonElement>($"/api/v1/separation/cases/{caseId}", Ct)).GetProperty("case").GetProperty("status").GetString().ShouldBe("Completed");
            (await admin.GetFromJsonAsync<JsonElement>($"/api/v1/employees/{person}", Ct)).GetProperty("status").GetString().ShouldBe("Exited");
            (await admin.GetFromJsonAsync<JsonElement[]>("/api/v1/separation/alumni", Ct))!.ShouldContain(row => row.GetProperty("employeeId").GetGuid() == person);
        }
    }

    [Theory]
    [InlineData("/api/v1/assets/dashboard")]
    [InlineData("/api/v1/assets")]
    [InlineData("/api/v1/expenses/dashboard")]
    [InlineData("/api/v1/expenses/claims")]
    [InlineData("/api/v1/expenses/travel")]
    [InlineData("/api/v1/helpdesk/dashboard")]
    [InlineData("/api/v1/helpdesk/tickets")]
    [InlineData("/api/v1/helpdesk/knowledge")]
    [InlineData("/api/v1/engagement/dashboard")]
    [InlineData("/api/v1/engagement/surveys")]
    [InlineData("/api/v1/rewards/dashboard")]
    [InlineData("/api/v1/rewards/settings")]
    [InlineData("/api/v1/rewards/rules")]
    [InlineData("/api/v1/rewards/budgets")]
    [InlineData("/api/v1/rewards/recognitions")]
    [InlineData("/api/v1/rewards/redemptions")]
    [InlineData("/api/v1/separation/dashboard")]
    [InlineData("/api/v1/separation/cases")]
    [InlineData("/api/v1/separation/clearance")]
    [InlineData("/api/v1/separation/alumni")]
    public async Task Every_experience_list_and_dashboard_answers_an_administrator(string path)
    {
        using HttpClient admin = await factory.CreateAdminClientAsync();
        (await admin.GetAsync(path, Ct)).StatusCode.ShouldBe(HttpStatusCode.OK);
    }
}
