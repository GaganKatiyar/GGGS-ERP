using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Gggs.BuildingBlocks.Security;
using Shouldly;

namespace Gggs.Api.IntegrationTests;

[Collection(nameof(ApiCollection))]
public sealed class EmployeeTests(PeopleOsApiFactory factory)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task AnyoneWhoMayNameAColleague_FindsThemByName_AndLearnsNothingElse()
    {
        using HttpClient admin = await factory.CreateAdminClientAsync();
        Guid department = await CoreHrApi.DepartmentAsync(admin);
        Guid elsewhere = await CoreHrApi.DepartmentAsync(admin);
        Guid colleague = await CoreHrApi.HireAsync(admin, department);
        Guid me = await CoreHrApi.HireAsync(admin, elsewhere);
        string code = (await admin.GetFromJsonAsync<JsonElement>($"/api/v1/employees/{colleague}", Ct)).GetProperty("employeeCode").GetString()!;

        using HttpClient giver = await factory.CreateScopedUserClientAsync($"{CoreHrApi.Unique("giver")}@example.com".ToLowerInvariant(), me, (Permissions.Self.RecognitionGive, DataScope.Own));
        (await giver.GetAsync($"/api/v1/employees?search={code}", Ct)).StatusCode.ShouldBe(HttpStatusCode.Forbidden);

        JsonElement found = (await giver.GetFromJsonAsync<JsonElement[]>($"/api/v1/employees/people?search={code}", Ct))!.ShouldHaveSingleItem();
        found.GetProperty("id").GetGuid().ShouldBe(colleague);
        found.EnumerateObject().Select(property => property.Name).ShouldBeSubsetOf(["id", "employeeCode", "displayName", "designation"]);
        (await giver.GetFromJsonAsync<JsonElement[]>($"/api/v1/employees/people?id={colleague}", Ct))!.ShouldHaveSingleItem();
        (await giver.GetFromJsonAsync<JsonElement[]>("/api/v1/employees/people?search=e", Ct))!.ShouldBeEmpty("one letter would list everyone");

        // The Sales Head approves bookings for every department, so may name a project manager from any of them.
        Guid salesHead = await CoreHrApi.HireAsync(admin, elsewhere);
        using HttpClient sales = await factory.CreateScopedUserClientAsync($"{CoreHrApi.Unique("sales")}@example.com".ToLowerInvariant(), salesHead, (Permissions.Employee.View, DataScope.Department), (Permissions.Sales.BookingApprove, DataScope.Tenant));
        (await sales.GetFromJsonAsync<JsonElement>($"/api/v1/employees?search={code}", Ct)).GetProperty("items").GetArrayLength().ShouldBe(0);
        (await sales.GetFromJsonAsync<JsonElement[]>($"/api/v1/employees/people?search={code}", Ct))!.ShouldHaveSingleItem();
    }

    [Fact]
    public async Task AHire_HasARoleDesignationAndLevel_AndWorksUnderTheOfficesCostCenter()
    {
        using HttpClient admin = await factory.CreateAdminClientAsync();
        Guid department = await CoreHrApi.DepartmentAsync(admin);
        Guid job = await CoreHrApi.AnyRoleAsync(admin);
        Guid level = await CoreHrApi.LevelAsync(admin);
        Guid designation = await CoreHrApi.DesignationAsync(admin, "Senior Software Engineer", level);
        Guid costCenter = await CoreHrApi.CreateAsync(admin, "/api/v1/organizations/cost-centers", new { Code = CoreHrApi.Unique("CC"), Name = "Acme Infotech" });
        Guid office = await CoreHrApi.CreateAsync(admin, "/api/v1/organizations/locations", new { Code = CoreHrApi.Unique("LOC"), Name = "Pune", CostCenterId = costCenter });

        HttpResponseMessage response = await admin.PostAsJsonAsync("/api/v1/employees", new
        {
            FirstName = "Role",
            LastName = CoreHrApi.Unique("Test"),
            JoiningDate = "2024-01-15",
            Assignment = new
            {
                DepartmentId = department,
                RoleId = job,
                LevelId = level,
                DesignationId = designation,
                LocationId = office,
                EmploymentTypeCode = "FULL_TIME",
                WorkModeCode = "OFFICE",
            },
        }, Ct);
        response.StatusCode.ShouldBe(HttpStatusCode.Created, await response.Content.ReadAsStringAsync(Ct));
        Guid hired = (await response.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("id").GetGuid();

        JsonElement assignment = (await admin.GetFromJsonAsync<JsonElement>($"/api/v1/employees/{hired}", Ct)).GetProperty("assignment");
        assignment.GetProperty("role").GetProperty("id").GetGuid().ShouldBe(job);
        assignment.GetProperty("level").GetProperty("id").GetGuid().ShouldBe(level);
        assignment.GetProperty("designation").GetString().ShouldBe("Senior Software Engineer");
        assignment.GetProperty("costCenter").GetProperty("id").GetGuid().ShouldBe(costCenter);
    }

    [Fact]
    public async Task ARole_IsOpenToItsDepartmentsFunctions_AndRefusedElsewhere_AndItsDesignationFillsTheRoleAndLevel()
    {
        using HttpClient admin = await factory.CreateAdminClientAsync();
        Guid level = await CoreHrApi.LevelAsync(admin, rank: 2);
        Guid department = await CoreHrApi.DepartmentAsync(admin);
        Guid function = await CoreHrApi.DepartmentAsync(admin, parentId: department);
        Guid elsewhere = await CoreHrApi.DepartmentAsync(admin);
        Guid role = await CoreHrApi.RoleAsync(admin, department);

        // The role came with a designation per active level; pick this level's.
        JsonElement designations = await admin.GetFromJsonAsync<JsonElement>("/api/v1/organizations/designations?active=true&pageSize=200&search=Business", Ct);
        Guid designation = designations.GetProperty("items").EnumerateArray()
            .Single(row => row.GetProperty("roleId").GetString() == role.ToString() && row.GetProperty("levelId").GetString() == level.ToString())
            .GetProperty("id").GetGuid();

        Task<HttpResponseMessage> Hire(Guid where, Guid? roleId, Guid? designationId) => admin.PostAsJsonAsync("/api/v1/employees", new
        {
            FirstName = "Fit",
            LastName = CoreHrApi.Unique("Test"),
            JoiningDate = "2024-01-15",
            Assignment = new { DepartmentId = where, RoleId = roleId, DesignationId = designationId, EmploymentTypeCode = "FULL_TIME", WorkModeCode = "OFFICE" },
        }, Ct);

        HttpResponseMessage refused = await Hire(elsewhere, role, null);
        refused.StatusCode.ShouldBe(HttpStatusCode.UnprocessableEntity);
        (await CoreHrApi.ErrorCodeAsync(refused)).ShouldBe("ROLE_NOT_IN_DEPARTMENT");

        // In a function of the role's department, with only the designation: role and level follow from it.
        HttpResponseMessage hired = await Hire(function, null, designation);
        hired.StatusCode.ShouldBe(HttpStatusCode.Created, await hired.Content.ReadAsStringAsync(Ct));
        Guid id = (await hired.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("id").GetGuid();
        JsonElement assignment = (await admin.GetFromJsonAsync<JsonElement>($"/api/v1/employees/{id}", Ct)).GetProperty("assignment");
        assignment.GetProperty("role").GetProperty("id").GetGuid().ShouldBe(role);
        assignment.GetProperty("level").GetProperty("id").GetGuid().ShouldBe(level);
    }

    [Fact]
    public async Task AStructureFile_IsPreviewedWithoutSaving_ThenApplied()
    {
        using HttpClient admin = await factory.CreateAdminClientAsync();
        string department = CoreHrApi.Unique("D");
        string function = CoreHrApi.Unique("F");
        string role = CoreHrApi.Unique("R");
        string content = $"""
            | DepartmentCode | Department | FunctionName | FunctionCode | RoleName | RoleCode | RoleLevelCode |
            | --- | --- | --- | --- | --- | --- | --- |
            | {department} | Imported {department} | Practice | {function} | Analyst | {role} | NULL |
            | {department} | Imported {department} | Practice | {function} | Analyst | {role} | NULL |
            | Empty one | Empty one | NULL | NULL | NULL | NULL | NULL |
            """;

        JsonElement plan = await (await admin.PostAsJsonAsync("/api/v1/organizations/structure-imports/preview", new { Content = content }, Ct)).Content.ReadFromJsonAsync<JsonElement>(Ct);
        plan.GetProperty("canApply").GetBoolean().ShouldBeTrue(plan.ToString());
        plan.GetProperty("duplicateRows").GetInt32().ShouldBe(1);
        plan.GetProperty("departments").GetArrayLength().ShouldBe(1);
        (await admin.GetFromJsonAsync<JsonElement>($"/api/v1/organizations/departments?search={department}", Ct)).GetProperty("items").GetArrayLength().ShouldBe(0);

        HttpResponseMessage applied = await admin.PostAsJsonAsync("/api/v1/organizations/structure-imports/apply", new { Content = content }, Ct);
        applied.StatusCode.ShouldBe(HttpStatusCode.OK, await applied.Content.ReadAsStringAsync(Ct));
        (await admin.GetFromJsonAsync<JsonElement>($"/api/v1/organizations/departments?search={function}", Ct)).GetProperty("items").GetArrayLength().ShouldBe(1);
        (await admin.GetFromJsonAsync<JsonElement>($"/api/v1/organizations/roles?search={role}", Ct)).GetProperty("items").GetArrayLength().ShouldBe(1);
    }

    [Fact]
    public async Task ADesignationLeftBlank_IsTheJobsName_AndOneTypedInIsKept()
    {
        using HttpClient admin = await factory.CreateAdminClientAsync();
        Guid department = await CoreHrApi.DepartmentAsync(admin);
        Guid job = await CoreHrApi.CreateAsync(admin, "/api/v1/organizations/roles", new { Code = CoreHrApi.Unique("JOB"), Name = "Platform Engineer II", JobFamilyCode = "ENGINEERING" });

        async Task<string?> HireAsync(string? designation)
        {
            HttpResponseMessage response = await admin.PostAsJsonAsync("/api/v1/employees", new
            {
                FirstName = "Title",
                LastName = CoreHrApi.Unique("Test"),
                JoiningDate = "2024-01-15",
                Assignment = new { DepartmentId = department, RoleId = job, EmploymentTypeCode = "FULL_TIME", WorkModeCode = "HYBRID", Designation = designation },
            }, Ct);
            response.StatusCode.ShouldBe(HttpStatusCode.Created, await response.Content.ReadAsStringAsync(Ct));
            Guid id = (await response.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("id").GetGuid();
            JsonElement assignment = (await admin.GetFromJsonAsync<JsonElement>($"/api/v1/employees/{id}", Ct)).GetProperty("assignment");
            return assignment.TryGetProperty("designation", out JsonElement title) ? title.GetString() : null;
        }

        (await HireAsync(null)).ShouldBe("Platform Engineer II");
        (await HireAsync("   ")).ShouldBe("Platform Engineer II");
        (await HireAsync("Staff engineer, payments")).ShouldBe("Staff engineer, payments");
    }

    [Fact]
    public async Task ATransfer_ClosesTheOldRecordTheDayBeforeAndOpensANewOne()
    {
        using HttpClient admin = await factory.CreateAdminClientAsync();
        Guid from = await CoreHrApi.DepartmentAsync(admin);
        Guid to = await CoreHrApi.DepartmentAsync(admin);
        Guid employee = await CoreHrApi.HireAsync(admin, from);

        HttpResponseMessage transfer = await admin.PostAsJsonAsync($"/api/v1/employees/{employee}/assignment-changes", new
        {
            ChangeType = "Transfer",
            EffectiveFrom = "2024-06-01",
            Reason = "Team restructure",
            Assignment = new { DepartmentId = to, EmploymentTypeCode = "FULL_TIME", WorkModeCode = "OFFICE", Designation = "Engineer" },
        }, Ct);
        transfer.StatusCode.ShouldBe(HttpStatusCode.Created, await transfer.Content.ReadAsStringAsync(Ct));

        JsonElement[] history = (await admin.GetFromJsonAsync<JsonElement[]>($"/api/v1/employees/{employee}/history", Ct))!;
        history.Length.ShouldBe(2);
        history[0].GetProperty("changeType").GetString().ShouldBe("Transfer");
        (history[0].TryGetProperty("effectiveTo", out JsonElement openEnd) ? openEnd.ValueKind : JsonValueKind.Null).ShouldBe(JsonValueKind.Null, "the current record is open-ended");
        history[1].GetProperty("effectiveTo").GetString().ShouldBe("2024-05-31");

        JsonElement detail = (await admin.GetFromJsonAsync<JsonElement>($"/api/v1/employees/{employee}", Ct))!;
        detail.GetProperty("assignment").GetProperty("department").GetProperty("id").GetGuid().ShouldBe(to);
    }

    [Fact]
    public async Task AFutureDatedChange_IsRefusedForNow()
    {
        using HttpClient admin = await factory.CreateAdminClientAsync();
        Guid department = await CoreHrApi.DepartmentAsync(admin);
        Guid employee = await CoreHrApi.HireAsync(admin, department);

        HttpResponseMessage response = await admin.PostAsJsonAsync($"/api/v1/employees/{employee}/assignment-changes", new
        {
            ChangeType = "Redesignation",
            EffectiveFrom = DateTime.UtcNow.AddDays(30).ToString("yyyy-MM-dd"),
            Assignment = new { DepartmentId = department, EmploymentTypeCode = "FULL_TIME", WorkModeCode = "OFFICE", Designation = "Senior engineer" },
        }, Ct);

        response.StatusCode.ShouldBe(HttpStatusCode.UnprocessableEntity);
        (await CoreHrApi.ErrorCodeAsync(response)).ShouldBe("EMPLOYEE_CHANGE_IN_FUTURE");
    }

    [Fact]
    public async Task AReportingLine_CannotLoop()
    {
        using HttpClient admin = await factory.CreateAdminClientAsync();
        Guid department = await CoreHrApi.DepartmentAsync(admin);
        Guid boss = await CoreHrApi.HireAsync(admin, department);
        Guid report = await CoreHrApi.HireAsync(admin, department, managerId: boss);

        HttpResponseMessage response = await admin.PostAsJsonAsync($"/api/v1/employees/{boss}/assignment-changes", new
        {
            ChangeType = "ManagerChange",
            EffectiveFrom = DateTime.UtcNow.ToString("yyyy-MM-dd"),
            Assignment = new { DepartmentId = department, ManagerEmployeeId = report, EmploymentTypeCode = "FULL_TIME", WorkModeCode = "OFFICE" },
        }, Ct);

        response.StatusCode.ShouldBe(HttpStatusCode.UnprocessableEntity);
        (await CoreHrApi.ErrorCodeAsync(response)).ShouldBe("EMPLOYEE_MANAGER_CYCLE");
    }

    [Fact]
    public async Task StatutoryIdentifiers_AreMaskedOnTheProfile_AndRevealedOnlyWithThePermission()
    {
        using HttpClient admin = await factory.CreateAdminClientAsync();
        Guid department = await CoreHrApi.DepartmentAsync(admin);
        Guid employee = await CoreHrApi.HireAsync(admin, department);

        (await admin.PutAsJsonAsync($"/api/v1/employees/{employee}/statutory", new { Pan = "abcde1234f", Uan = "100200300400" }, Ct))
            .StatusCode.ShouldBe(HttpStatusCode.NoContent);

        JsonElement detail = (await admin.GetFromJsonAsync<JsonElement>($"/api/v1/employees/{employee}", Ct))!;
        detail.GetProperty("sensitive").GetProperty("panHint").GetString().ShouldBe("XXXXXX234F");
        detail.GetRawText().ShouldNotContain("ABCDE1234F");

        JsonElement revealed = (await admin.GetFromJsonAsync<JsonElement>($"/api/v1/employees/{employee}/statutory", Ct))!;
        revealed.GetProperty("pan").GetString().ShouldBe("ABCDE1234F");

        using HttpClient hr = factory.CreateClientFor(Permissions.Employee.View);
        (await hr.GetAsync($"/api/v1/employees/{employee}/statutory", Ct)).StatusCode.ShouldBe(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task AMalformedPan_IsRefusedBeforeAnythingIsStored()
    {
        using HttpClient admin = await factory.CreateAdminClientAsync();
        Guid employee = await CoreHrApi.HireAsync(admin, await CoreHrApi.DepartmentAsync(admin));

        HttpResponseMessage response = await admin.PutAsJsonAsync($"/api/v1/employees/{employee}/statutory", new { Pan = "1234" }, Ct);

        response.StatusCode.ShouldBe(HttpStatusCode.UnprocessableEntity);
        (await CoreHrApi.ErrorCodeAsync(response)).ShouldBe("EMPLOYEE_FIELD_INVALID");
    }

    [Fact]
    public async Task BankDetails_RoundTripEncrypted()
    {
        using HttpClient admin = await factory.CreateAdminClientAsync();
        Guid employee = await CoreHrApi.HireAsync(admin, await CoreHrApi.DepartmentAsync(admin));

        (await admin.PutAsJsonAsync($"/api/v1/employees/{employee}/bank", new { BankName = "HDFC Bank", Ifsc = "HDFC0001234", AccountHolder = "Test", AccountNumber = "50100123456789" }, Ct))
            .StatusCode.ShouldBe(HttpStatusCode.NoContent);

        JsonElement detail = (await admin.GetFromJsonAsync<JsonElement>($"/api/v1/employees/{employee}", Ct))!;
        detail.GetProperty("sensitive").GetProperty("bankAccountHint").GetString().ShouldBe("XXXXXXXXXX6789");

        JsonElement bank = (await admin.GetFromJsonAsync<JsonElement>($"/api/v1/employees/{employee}/bank", Ct))!;
        bank.GetProperty("accountNumber").GetString().ShouldBe("50100123456789");
    }

    [Fact]
    public async Task AManagerWithReports_CannotExitUntilTheyAreMoved()
    {
        using HttpClient admin = await factory.CreateAdminClientAsync();
        Guid department = await CoreHrApi.DepartmentAsync(admin);
        Guid boss = await CoreHrApi.HireAsync(admin, department);
        await CoreHrApi.HireAsync(admin, department, managerId: boss);

        HttpResponseMessage response = await admin.PostAsJsonAsync($"/api/v1/employees/{boss}/exit", new { ExitDate = "2025-01-31", ExitReasonCode = "RESIGNATION" }, Ct);

        response.StatusCode.ShouldBe(HttpStatusCode.UnprocessableEntity);
        (await CoreHrApi.ErrorCodeAsync(response)).ShouldBe("EMPLOYEE_HAS_REPORTS");
    }

    [Fact]
    public async Task AnExitedEmployee_LeavesTheDirectoryButKeepsTheirHistory()
    {
        using HttpClient admin = await factory.CreateAdminClientAsync();
        Guid department = await CoreHrApi.DepartmentAsync(admin);
        Guid employee = await CoreHrApi.HireAsync(admin, department);

        (await admin.PostAsJsonAsync($"/api/v1/employees/{employee}/exit", new { ExitDate = "2025-01-31", ExitReasonCode = "RESIGNATION" }, Ct))
            .StatusCode.ShouldBe(HttpStatusCode.NoContent);

        JsonElement page = (await admin.GetFromJsonAsync<JsonElement>($"/api/v1/employees?departmentId={department}", Ct))!;
        page.GetProperty("items").GetArrayLength().ShouldBe(0);

        JsonElement withExited = (await admin.GetFromJsonAsync<JsonElement>($"/api/v1/employees?departmentId={department}&includeExited=true", Ct))!;
        withExited.GetProperty("items").GetArrayLength().ShouldBe(1);

        JsonElement[] history = (await admin.GetFromJsonAsync<JsonElement[]>($"/api/v1/employees/{employee}/history", Ct))!;
        history.ShouldHaveSingleItem().GetProperty("effectiveTo").GetString().ShouldBe("2025-01-31");
    }

    [Fact]
    public async Task Employee360_MapsEverySection_AndLightsUpOnlyWhatIsBuilt()
    {
        using HttpClient admin = await factory.CreateAdminClientAsync();
        Guid employee = await CoreHrApi.HireAsync(admin, await CoreHrApi.DepartmentAsync(admin));

        JsonElement view = (await admin.GetFromJsonAsync<JsonElement>($"/api/v1/employees/{employee}/360", Ct))!;
        JsonElement[] sections = [.. view.GetProperty("sections").EnumerateArray()];

        sections.Single(section => section.GetProperty("key").GetString() == "employment").GetProperty("available").GetBoolean().ShouldBeTrue();
        sections.Single(section => section.GetProperty("key").GetString() == "payroll").GetProperty("available").GetBoolean().ShouldBeTrue();
        // Performance is built (no milestone) but this tenant's plan does not license it.
        JsonElement performance = sections.Single(section => section.GetProperty("key").GetString() == "performance");
        performance.GetProperty("available").GetBoolean().ShouldBeFalse();
        performance.TryGetProperty("milestone", out _).ShouldBeFalse();
        JsonElement rewards = sections.Single(section => section.GetProperty("key").GetString() == "rewards");
        rewards.GetProperty("available").GetBoolean().ShouldBeFalse();
        rewards.TryGetProperty("milestone", out _).ShouldBeFalse();
        sections.Where(section => section.TryGetProperty("milestone", out _)).ShouldBeEmpty();
    }

    [Fact]
    public async Task AManagerScopedToDirectReports_SeesTheirTeamAndNoOneElse()
    {
        using HttpClient admin = await factory.CreateAdminClientAsync();
        Guid department = await CoreHrApi.DepartmentAsync(admin);
        Guid manager = await CoreHrApi.HireAsync(admin, department);
        Guid report = await CoreHrApi.HireAsync(admin, department, managerId: manager);
        Guid stranger = await CoreHrApi.HireAsync(admin, department);

        using HttpClient managerClient = await factory.CreateScopedUserClientAsync(
            $"{CoreHrApi.Unique("mgr").ToLowerInvariant()}@testco.example",
            manager,
            (Permissions.Employee.View, DataScope.DirectReports));

        JsonElement page = (await managerClient.GetFromJsonAsync<JsonElement>("/api/v1/employees?pageSize=200", Ct))!;
        Guid[] visible = [.. page.GetProperty("items").EnumerateArray().Select(item => item.GetProperty("id").GetGuid())];

        visible.ShouldBe([manager, report], ignoreOrder: true);
        (await managerClient.GetAsync($"/api/v1/employees/{stranger}", Ct)).StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task ImportPreview_ReportsEveryBadRow_AndCommitIsAllOrNothing()
    {
        using HttpClient admin = await factory.CreateAdminClientAsync();
        string departmentCode = CoreHrApi.Unique("IMP");
        await CoreHrApi.DepartmentAsync(admin, code: departmentCode);
        string managerCode = CoreHrApi.Unique("M");

        object Row(string? code, string? first, string date, string department, string? manager = null)
            => new { EmployeeCode = code, FirstName = first, LastName = "Imported", JoiningDate = date, DepartmentCode = department, ManagerEmployeeCode = manager, EmploymentTypeCode = "FULL_TIME", WorkModeCode = "OFFICE" };

        var bad = new
        {
            Rows = new[]
            {
                Row(managerCode, "Lead", "2024-02-01", departmentCode),
                Row(null, "Report", "2024-02-01", departmentCode, managerCode),
                Row(null, null, "not-a-date", "NO-SUCH-DEPT"),
            },
        };

        JsonElement preview = (await (await admin.PostAsJsonAsync("/api/v1/employees/import/preview", bad, Ct)).Content.ReadFromJsonAsync<JsonElement>(Ct))!;
        preview.GetProperty("committed").GetBoolean().ShouldBeFalse();
        preview.GetProperty("succeeded").GetInt32().ShouldBe(2, "the second row's manager comes from the first row");
        preview.GetProperty("rows")[2].GetProperty("errors").GetArrayLength().ShouldBe(3);

        JsonElement failedCommit = (await (await admin.PostAsJsonAsync("/api/v1/employees/import", bad, Ct)).Content.ReadFromJsonAsync<JsonElement>(Ct))!;
        failedCommit.GetProperty("committed").GetBoolean().ShouldBeFalse();
        (await admin.GetFromJsonAsync<JsonElement>($"/api/v1/employees?search={managerCode}", Ct))!.GetProperty("items").GetArrayLength().ShouldBe(0, "nothing is kept when a row fails");

        var good = new { Rows = bad.Rows.Take(2).ToArray() };
        JsonElement committed = (await (await admin.PostAsJsonAsync("/api/v1/employees/import", good, Ct)).Content.ReadFromJsonAsync<JsonElement>(Ct))!;
        committed.GetProperty("committed").GetBoolean().ShouldBeTrue();
        (await admin.GetFromJsonAsync<JsonElement>($"/api/v1/employees?search={managerCode}", Ct))!.GetProperty("items").GetArrayLength().ShouldBe(1);
    }
}
