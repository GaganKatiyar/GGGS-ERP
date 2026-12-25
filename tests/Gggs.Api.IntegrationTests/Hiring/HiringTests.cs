using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.RegularExpressions;
using Gggs.BuildingBlocks.Security;
using Gggs.Data;
using Gggs.Modules.Notification.Domain;
using Gggs.Modules.Onboarding.Application;
using Gggs.Modules.Recruitment.Application;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Shouldly;
using static Gggs.Api.IntegrationTests.DeliveryApi;
using static Gggs.Api.IntegrationTests.PlatformServicesApi;

namespace Gggs.Api.IntegrationTests;

/// <summary>
/// M8 end to end: a workforce plan, a manpower request checked against it and approved into a
/// requisition, the recruitment pipeline from posting and referral through interviews, scorecards and
/// an offer to a hire, and the onboarding that follows.
/// </summary>
[Collection(nameof(ApiCollection))]
public sealed class HiringTests(PeopleOsApiFactory factory)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    internal static object Candidate(string first, string? email = null, string? mobile = null, string[]? skills = null, decimal? experience = 5, decimal? expected = 1_400_000) => new
    {
        FirstName = first,
        LastName = CoreHrApi.Unique("Cand"),
        Email = email ?? Email(first.ToLowerInvariant()),
        Mobile = mobile,
        CurrentCompany = "Elsewhere Ltd",
        CurrentTitle = "Engineer",
        ExperienceYears = experience,
        CurrentCtc = 1_100_000m,
        ExpectedCtc = expected,
        NoticePeriodDays = 30,
        Location = "Bengaluru",
        Skills = skills ?? new[] { "C#", "SQL" },
    };

    internal static object Requisition(Guid department, int openings = 1, Guid? hiringManager = null) => new
    {
        Title = "Backend Engineer " + CoreHrApi.Unique("R"),
        DepartmentId = department,
        Openings = openings,
        EmploymentTypeCode = "FULL_TIME",
        WorkModeCode = "HYBRID",
        MinExperienceYears = 3m,
        MaxExperienceYears = 8m,
        SalaryMin = 1_000_000m,
        SalaryMax = 1_500_000m,
        Skills = new[] { "C#", "SQL", "Azure" },
        Description = "Build and run our APIs.",
        HiringManagerEmployeeId = hiringManager,
    };

    [Fact]
    public async Task A_plan_and_an_approved_manpower_request_open_a_requisition_that_a_hire_fulfils()
    {
        using HttpClient admin = await factory.CreateAdminClientAsync();
        Guid department = await CoreHrApi.DepartmentAsync(admin);
        Guid manager = await CoreHrApi.HireAsync(admin, department);
        int year = Today.Year;

        // The plan: three people in the department, one there today.
        JsonElement plan = await OkAsync(await admin.PostAsJsonAsync("/api/v1/workforce/plans", new { Name = "Plan " + CoreHrApi.Unique("P"), Year = year, EffectiveDate = Iso(new DateOnly(year, 1, 1)) }, Ct));
        Guid planId = plan.GetProperty("plan").GetProperty("id").GetGuid();
        JsonElement lined = await OkAsync(await admin.PutAsJsonAsync($"/api/v1/workforce/plans/{planId}/lines", new
        {
            Lines = new[] { new { DepartmentId = department, PlannedHeadcount = 3, SalaryBudget = 4_500_000m, HiringBudget = 300_000m } },
        }, Ct));
        JsonElement line = lined.GetProperty("lines")[0];
        line.GetProperty("currentHeadcount").GetInt32().ShouldBe(1);
        line.GetProperty("headcountGap").GetInt32().ShouldBe(2);

        JsonElement submitted = await OkAsync(await admin.PostAsync($"/api/v1/workforce/plans/{planId}/submit", null, Ct));
        submitted.GetProperty("plan").GetProperty("status").GetString().ShouldBe("Approved");
        (await admin.PutAsJsonAsync($"/api/v1/workforce/plans/{planId}/lines", new { Lines = Array.Empty<object>() }, Ct)).StatusCode.ShouldBe(HttpStatusCode.UnprocessableEntity);

        // The manager raises a request for one engineer; it fits the plan and, with no approval chain set up, is approved.
        using HttpClient lead = await factory.CreateScopedUserClientAsync(
            Email("lead"), manager, (Permissions.Workforce.RequestView, DataScope.Own), (Permissions.Workforce.RequestManage, DataScope.Own));
        JsonElement request = await OkAsync(await lead.PostAsJsonAsync("/api/v1/workforce/requests", new
        {
            Details = new
            {
                Title = "Backend Engineer",
                DepartmentId = department,
                Positions = 1,
                Skills = new[] { "C#", "SQL" },
                MinExperienceYears = 3m,
                MaxExperienceYears = 8m,
                EmploymentTypeCode = "FULL_TIME",
                WorkModeCode = "HYBRID",
                SalaryMin = 1_000_000m,
                SalaryMax = 1_500_000m,
                Budget = 1_500_000m,
                Priority = "High",
                RequiredBy = Iso(new DateOnly(year, 12, 31)),
                Reason = "Expansion",
                Justification = "New product line",
            },
            Submit = true,
        }, Ct));
        request.GetProperty("number").GetString().ShouldStartWith($"MPR-{year}-");
        request.GetProperty("status").GetString().ShouldBe("Approved");
        request.GetProperty("planFit").GetProperty("within").GetBoolean().ShouldBeTrue();
        request.GetProperty("planFit").GetProperty("remaining").GetInt32().ShouldBe(2);
        Guid requestId = request.GetProperty("id").GetGuid();

        // Approval opens a requisition for recruitment.
        await factory.DeliverEventsAsync();
        JsonElement requisition = (await admin.GetFromJsonAsync<JsonElement[]>($"/api/v1/recruitment/requisitions?departmentId={department}", Ct))!
            .Single(row => row.TryGetProperty("manpowerRequestId", out JsonElement source) && source.GetGuid() == requestId);
        requisition.GetProperty("status").GetString().ShouldBe("Open");
        requisition.GetProperty("hiringManagerEmployeeId").GetGuid().ShouldBe(manager);
        Guid requisitionId = requisition.GetProperty("id").GetGuid();

        // A recruiter adds a candidate, takes them straight to an accepted offer, and hires.
        JsonElement added = await OkAsync(await admin.PostAsJsonAsync("/api/v1/recruitment/candidates", new { Details = Candidate("Meera"), Source = "Direct", RequisitionId = requisitionId }, Ct));
        Guid applicationId = (await admin.GetFromJsonAsync<JsonElement[]>($"/api/v1/recruitment/applications?requisitionId={requisitionId}", Ct))!
            .Single(row => row.GetProperty("candidateId").GetGuid() == added.GetProperty("candidate").GetProperty("id").GetGuid()).GetProperty("id").GetGuid();
        Guid offerId = await AcceptedOfferAsync(admin, applicationId, Today);
        JsonElement hired = await OkAsync(await admin.PostAsJsonAsync($"/api/v1/recruitment/offers/{offerId}/hire", new { }, Ct));
        hired.GetProperty("requisitionFilled").GetBoolean().ShouldBeTrue();

        // Filling the requisition fulfils the manpower request.
        await factory.DeliverEventsAsync();
        (await lead.GetFromJsonAsync<JsonElement>($"/api/v1/workforce/requests/{requestId}", Ct)).GetProperty("status").GetString().ShouldBe("Fulfilled");

        JsonElement dashboard = await admin.GetFromJsonAsync<JsonElement>("/api/v1/workforce/dashboard", Ct);
        dashboard.GetProperty("departments").EnumerateArray().ShouldContain(row => row.GetProperty("departmentId").GetGuid() == department);
    }

    [Fact]
    public async Task A_request_beyond_the_plan_is_flagged_and_only_its_requester_or_scope_sees_it()
    {
        using HttpClient admin = await factory.CreateAdminClientAsync();
        Guid department = await CoreHrApi.DepartmentAsync(admin);
        Guid requester = await CoreHrApi.HireAsync(admin, department);
        Guid stranger = await CoreHrApi.HireAsync(admin, await CoreHrApi.DepartmentAsync(admin));

        using HttpClient lead = await factory.CreateScopedUserClientAsync(Email("lead2"), requester, (Permissions.Workforce.RequestManage, DataScope.Own));
        JsonElement draft = await OkAsync(await lead.PostAsJsonAsync("/api/v1/workforce/requests", new
        {
            Details = new { Title = "Analyst", DepartmentId = department, Positions = 4, EmploymentTypeCode = "FULL_TIME", WorkModeCode = "OFFICE", Priority = "Low", Reason = "NewRole" },
            Submit = false,
        }, Ct));
        draft.GetProperty("status").GetString().ShouldBe("Draft");
        draft.GetProperty("canEdit").GetBoolean().ShouldBeTrue();
        Guid id = draft.GetProperty("id").GetGuid();

        using HttpClient other = await factory.CreateScopedUserClientAsync(Email("other"), stranger, (Permissions.Workforce.RequestView, DataScope.Own), (Permissions.Workforce.RequestManage, DataScope.Own));
        (await other.GetAsync($"/api/v1/workforce/requests/{id}", Ct)).StatusCode.ShouldBe(HttpStatusCode.NotFound);
        (await other.GetFromJsonAsync<JsonElement[]>("/api/v1/workforce/requests", Ct))!.ShouldNotContain(row => row.GetProperty("id").GetGuid() == id);
        (await admin.GetFromJsonAsync<JsonElement[]>("/api/v1/workforce/requests", Ct))!.ShouldContain(row => row.GetProperty("id").GetGuid() == id);

        (await OkAsync(await lead.PostAsync($"/api/v1/workforce/requests/{id}/cancel", null, Ct))).GetProperty("status").GetString().ShouldBe("Cancelled");
    }

    [Fact]
    public async Task An_administrator_with_no_employee_record_can_raise_a_request_but_a_scoped_user_without_one_cannot()
    {
        using HttpClient admin = await factory.CreateAdminClientAsync();
        Guid department = await CoreHrApi.DepartmentAsync(admin);
        object body = new
        {
            Details = new { Title = "Platform engineer", DepartmentId = department, Positions = 1, EmploymentTypeCode = "FULL_TIME", WorkModeCode = "HYBRID", Priority = "High", Reason = "NewRole" },
            Submit = false,
        };

        using HttpClient tenantAdmin = await factory.CreateScopedUserClientAsync(
            Email("noemp-admin"), null, (Permissions.Workforce.RequestView, DataScope.Tenant), (Permissions.Workforce.RequestManage, DataScope.Tenant));
        JsonElement raised = await OkAsync(await tenantAdmin.PostAsJsonAsync("/api/v1/workforce/requests", body, Ct));
        Guid id = raised.GetProperty("id").GetGuid();
        raised.TryGetProperty("requesterEmployeeId", out _).ShouldBeFalse();
        raised.GetProperty("requesterName").GetString().ShouldBe("Tenant Admin");
        raised.GetProperty("canEdit").GetBoolean().ShouldBeTrue();
        (await tenantAdmin.GetFromJsonAsync<JsonElement[]>("/api/v1/workforce/requests?mine=true", Ct))!.ShouldContain(row => row.GetProperty("id").GetGuid() == id);

        // Someone who sees only their own team's requests does not see one with no requester.
        Guid lead = await CoreHrApi.HireAsync(admin, department);
        using HttpClient teamLead = await factory.CreateScopedUserClientAsync(Email("noemp-lead"), lead, (Permissions.Workforce.RequestView, DataScope.Own), (Permissions.Workforce.RequestManage, DataScope.Own));
        (await teamLead.GetAsync($"/api/v1/workforce/requests/{id}", Ct)).StatusCode.ShouldBe(HttpStatusCode.NotFound);
        (await teamLead.GetFromJsonAsync<JsonElement[]>("/api/v1/workforce/requests", Ct))!.ShouldNotContain(row => row.GetProperty("id").GetGuid() == id);

        // Without an employee record, managing only one's own requests is not enough to raise one.
        using HttpClient ownOnly = await factory.CreateScopedUserClientAsync(Email("noemp-own"), null, (Permissions.Workforce.RequestManage, DataScope.Own));
        HttpResponseMessage refused = await ownOnly.PostAsJsonAsync("/api/v1/workforce/requests", body, Ct);
        refused.StatusCode.ShouldBe(HttpStatusCode.UnprocessableContent);
        (await refused.Content.ReadAsStringAsync(Ct)).ShouldContain("WORKFORCE_NO_EMPLOYEE");

        JsonElement submitted = await OkAsync(await tenantAdmin.PostAsync($"/api/v1/workforce/requests/{id}/submit", null, Ct));
        submitted.GetProperty("status").GetString().ShouldNotBe("Draft");
    }

    [Fact]
    public async Task The_pipeline_runs_from_referral_and_interviews_to_a_hire_with_onboarding_and_a_referral_bonus()
    {
        using HttpClient admin = await factory.CreateAdminClientAsync();
        Guid department = await CoreHrApi.DepartmentAsync(admin);
        Guid manager = await CoreHrApi.HireAsync(admin, department);
        Guid referrer = await CoreHrApi.HireAsync(admin, department);
        Guid panelist = await CoreHrApi.HireAsync(admin, department);
        await OkAsync(await admin.PutAsJsonAsync("/api/v1/recruitment/settings", new
        {
            ReferralBonus = 20000m,
            ReferralBonusAfterMonths = 0,
            OfferValidDays = 7,
            Currency = "INR",
            ScorecardCriteria = new[] { "Technical skills", "Communication" },
        }, Ct));

        JsonElement requisition = await OkAsync(await admin.PostAsJsonAsync("/api/v1/recruitment/requisitions", Requisition(department, openings: 1, hiringManager: manager), Ct));
        Guid requisitionId = requisition.GetProperty("id").GetGuid();
        requisition.GetProperty("number").GetString().ShouldStartWith($"REQ-{Today.Year}-");

        // Posted on the internal job board, where an employee refers a friend.
        JsonElement posting = await OkAsync(await admin.PostAsJsonAsync("/api/v1/recruitment/postings", new { RequisitionId = requisitionId, Title = "Backend Engineer", Description = "Join the platform team.", Internal = true, External = true }, Ct));
        await OkAsync(await admin.PostAsync($"/api/v1/recruitment/postings/{posting.GetProperty("id").GetGuid()}/publish", null, Ct));
        using HttpClient employee = await factory.CreateScopedUserClientAsync(Email("referrer"), referrer, (Permissions.Self.ReferralCreate, DataScope.Own));
        (await employee.GetFromJsonAsync<JsonElement[]>("/api/v1/me/jobs", Ct))!.ShouldContain(job => job.GetProperty("requisitionId").GetGuid() == requisitionId);
        string friendEmail = Email("friend");
        JsonElement[] referrals = (await OkAsync(await employee.PostAsJsonAsync("/api/v1/me/referrals", new
        {
            Candidate = Candidate("Kiran", friendEmail, "+91 98450 12345", ["C#", "SQL", "Azure"]),
            RequisitionId = requisitionId,
            Note = "Worked with Kiran for three years.",
        }, Ct))).EnumerateArray().ToArray();
        referrals.ShouldHaveSingleItem().GetProperty("status").GetString().ShouldBe("InProcess");
        (await employee.PostAsJsonAsync("/api/v1/me/referrals", new { Candidate = Candidate("Kiran", friendEmail), RequisitionId = requisitionId }, Ct)).StatusCode.ShouldBe(HttpStatusCode.UnprocessableEntity);

        // The same person entered again (by mobile) is found, not duplicated; an agency candidate joins the pipeline too.
        JsonElement agencies = await OkAsync(await admin.PostAsJsonAsync("/api/v1/recruitment/agencies", new { Name = "TalentBridge " + CoreHrApi.Unique("A"), FeePercent = 8.33m }, Ct));
        Guid agency = agencies.EnumerateArray().First(row => row.GetProperty("name").GetString()!.StartsWith("TalentBridge", StringComparison.Ordinal)).GetProperty("id").GetGuid();
        JsonElement again = await OkAsync(await admin.PostAsJsonAsync("/api/v1/recruitment/candidates", new { Details = Candidate("Kiran", Email("kiran-alt"), "919845012345"), Source = "Direct" }, Ct));
        again.GetProperty("candidate").GetProperty("email").GetString().ShouldBe(friendEmail);
        await OkAsync(await admin.PostAsJsonAsync("/api/v1/recruitment/candidates", new { Details = Candidate("Ravi", skills: ["Java"], experience: 1), Source = "Agency", AgencyId = agency, RequisitionId = requisitionId }, Ct));

        JsonElement[] pipeline = (await admin.GetFromJsonAsync<JsonElement[]>($"/api/v1/recruitment/applications?requisitionId={requisitionId}", Ct))!;
        pipeline.Length.ShouldBe(2);
        JsonElement kiran = pipeline.Single(row => row.GetProperty("candidateEmail").GetString() == friendEmail);
        JsonElement ravi = pipeline.Single(row => row.GetProperty("candidateEmail").GetString() != friendEmail);
        kiran.GetProperty("matchScore").GetInt32().ShouldBe(100);
        ravi.GetProperty("matchScore").GetInt32().ShouldBeLessThan(kiran.GetProperty("matchScore").GetInt32());
        Guid applicationId = kiran.GetProperty("id").GetGuid();

        // Screened, then interviewed by a panel member who gives feedback from self-service.
        await OkAsync(await admin.PostAsJsonAsync($"/api/v1/recruitment/applications/{applicationId}/move", new { Stage = "Shortlisted", Note = "Strong profile" }, Ct));
        var slot = new DateTime(2030, 3, 4, 4, 30, 0, DateTimeKind.Utc);
        JsonElement scheduled = await OkAsync(await admin.PostAsJsonAsync($"/api/v1/recruitment/applications/{applicationId}/interviews", new
        {
            Round = "Technical 1",
            ScheduledAt = slot,
            DurationMinutes = 60,
            Mode = "Video",
            Location = "https://meet.example/abc",
            Panel = new[] { panelist },
        }, Ct));
        scheduled.GetProperty("application").GetProperty("stage").GetString().ShouldBe("Interview");
        Guid interviewId = scheduled.GetProperty("interviews")[0].GetProperty("id").GetGuid();

        // Read back from the database it is still the same moment, and says so: a browser reading it as local would move the interview on each reschedule.
        JsonElement stored = await admin.GetFromJsonAsync<JsonElement>($"/api/v1/recruitment/applications/{applicationId}", Ct);
        stored.GetProperty("interviews")[0].GetProperty("scheduledAt").GetString().ShouldBe("2030-03-04T04:30:00Z");

        using HttpClient panel = await factory.CreateScopedUserClientAsync(Email("panel"), panelist, (Permissions.Self.InterviewFeedback, DataScope.Own));
        (await panel.GetFromJsonAsync<JsonElement[]>("/api/v1/me/interviews", Ct))!.ShouldContain(row => row.GetProperty("id").GetGuid() == interviewId);
        JsonElement mine = await panel.GetFromJsonAsync<JsonElement>($"/api/v1/me/interviews/{interviewId}", Ct);
        mine.GetProperty("criteria").GetArrayLength().ShouldBe(2);
        mine.GetProperty("candidate").TryGetProperty("expectedCtc", out _).ShouldBeFalse();
        (await panel.PutAsJsonAsync($"/api/v1/me/interviews/{interviewId}/scorecard", new { Ratings = new Dictionary<string, int> { ["Technical skills"] = 6 }, Recommendation = "Yes" }, Ct))
            .StatusCode.ShouldBe(HttpStatusCode.UnprocessableEntity);
        JsonElement feedback = await OkAsync(await panel.PutAsJsonAsync($"/api/v1/me/interviews/{interviewId}/scorecard", new
        {
            Ratings = new Dictionary<string, int> { ["Technical skills"] = 5, ["Communication"] = 4 },
            Recommendation = "StrongYes",
            Comments = "Excellent system design.",
        }, Ct));
        feedback.GetProperty("myScorecard").GetProperty("overallRating").GetDecimal().ShouldBe(4.5m);
        using HttpClient outsider = await factory.CreateScopedUserClientAsync(Email("outsider"), await CoreHrApi.HireAsync(admin, department), (Permissions.Self.InterviewFeedback, DataScope.Own));
        (await outsider.GetAsync($"/api/v1/me/interviews/{interviewId}", Ct)).StatusCode.ShouldBe(HttpStatusCode.NotFound);
        (await outsider.GetAsync("/api/v1/recruitment/requisitions", Ct)).StatusCode.ShouldBe(HttpStatusCode.Forbidden);

        // Background verification clears, the offer is approved, sent and accepted, and the candidate is hired.
        Guid candidateId = kiran.GetProperty("candidateId").GetGuid();
        JsonElement checks = await OkAsync(await admin.PostAsJsonAsync("/api/v1/recruitment/background-checks", new { CandidateId = candidateId, ApplicationId = applicationId, Vendor = "VerifyCo", Checks = new[] { "Identity", "Employment" } }, Ct));
        Guid checkId = checks.GetProperty("backgroundChecks")[0].GetProperty("id").GetGuid();
        await OkAsync(await admin.PostAsJsonAsync($"/api/v1/recruitment/background-checks/{checkId}/result", new { Status = "Clear" }, Ct));

        Guid offerId = await AcceptedOfferAsync(admin, applicationId, Today);
        JsonElement hire = await OkAsync(await admin.PostAsJsonAsync($"/api/v1/recruitment/offers/{offerId}/hire", new { }, Ct));
        Guid newEmployee = hire.GetProperty("employeeId").GetGuid();
        hire.GetProperty("requisitionFilled").GetBoolean().ShouldBeTrue();
        (await admin.PostAsJsonAsync($"/api/v1/recruitment/offers/{offerId}/hire", new { }, Ct)).StatusCode.ShouldBe(HttpStatusCode.UnprocessableEntity);

        // The hire: an employee with the offered CTC, the other applicant closed, the requisition filled.
        JsonElement person = await admin.GetFromJsonAsync<JsonElement>($"/api/v1/employees/{newEmployee}", Ct);
        person.ToString().ShouldContain(department.ToString());
        person.ToString().ShouldContain("Backend Engineer");
        JsonElement salary = await admin.GetFromJsonAsync<JsonElement>($"/api/v1/payroll/employees/{newEmployee}/salary", Ct);
        salary.ToString().ShouldContain("1450000");
        JsonElement[] after = (await admin.GetFromJsonAsync<JsonElement[]>($"/api/v1/recruitment/applications?requisitionId={requisitionId}", Ct))!;
        after.Single(row => row.GetProperty("id").GetGuid() == applicationId).GetProperty("stage").GetString().ShouldBe("Hired");
        after.Single(row => row.GetProperty("id").GetGuid() != applicationId).GetProperty("stage").GetString().ShouldBe("Rejected");
        (await admin.GetFromJsonAsync<JsonElement>($"/api/v1/recruitment/requisitions/{requisitionId}", Ct)).GetProperty("status").GetString().ShouldBe("Filled");

        // Onboarding starts from the hire, with the manager's and the joiner's tasks assigned.
        await factory.DeliverEventsAsync();
        JsonElement onboarding = (await admin.GetFromJsonAsync<JsonElement[]>($"/api/v1/onboarding/cases?open=true&employeeId={newEmployee}", Ct))!.Single();
        onboarding.GetProperty("managerEmployeeId").GetGuid().ShouldBe(manager);
        onboarding.GetProperty("tasks").GetInt32().ShouldBeGreaterThan(10);
        JsonElement view = await admin.GetFromJsonAsync<JsonElement>($"/api/v1/onboarding/cases/{onboarding.GetProperty("id").GetGuid()}", Ct);
        view.GetProperty("tasks").EnumerateArray().ShouldContain(task => task.GetProperty("assigneeRole").GetString() == "Manager" && task.GetProperty("assigneeEmployeeId").GetGuid() == manager);
        view.GetProperty("tasks").EnumerateArray().ShouldContain(task => task.GetProperty("assigneeRole").GetString() == "Employee" && task.GetProperty("assigneeEmployeeId").GetGuid() == newEmployee);

        // The referral turned into a hire; with no waiting period the bonus goes to payroll on the next daily pass.
        JsonElement referral = (await employee.GetFromJsonAsync<JsonElement[]>("/api/v1/me/referrals", Ct))!.Single();
        referral.GetProperty("status").GetString().ShouldBe("Hired");
        referral.GetProperty("bonusAmount").GetDecimal().ShouldBe(20000m);
        int awarded = 0;
        await factory.RunAsWorkerAsync(async services => awarded = await services.GetRequiredService<OfferService>().AwardDueReferralBonusesAsync(Ct));
        awarded.ShouldBeGreaterThanOrEqualTo(1);
        (await employee.GetFromJsonAsync<JsonElement[]>("/api/v1/me/referrals", Ct))!.Single().GetProperty("status").GetString().ShouldBe("BonusAwarded");

        // Analytics count the hire, the accepted offer and the referral source.
        JsonElement analytics = await admin.GetFromJsonAsync<JsonElement>("/api/v1/recruitment/analytics", Ct);
        analytics.GetProperty("hires").GetInt32().ShouldBeGreaterThanOrEqualTo(1);
        analytics.GetProperty("offersAccepted").GetInt32().ShouldBeGreaterThanOrEqualTo(1);
        analytics.GetProperty("sources").EnumerateArray().ShouldContain(row => row.GetProperty("source").GetString() == "Referral" && row.GetProperty("hired").GetInt32() >= 1);
    }

    [Fact]
    public async Task The_panel_hears_when_an_interview_is_scheduled_and_when_it_changes()
    {
        using HttpClient admin = await factory.CreateAdminClientAsync();
        Guid department = await CoreHrApi.DepartmentAsync(admin);
        Guid manager = await CoreHrApi.HireAsync(admin, department);
        Guid panelist = await CoreHrApi.HireAsync(admin, department);
        Guid joiner = await CoreHrApi.HireAsync(admin, department);
        Guid requisitionId = (await OkAsync(await admin.PostAsJsonAsync("/api/v1/recruitment/requisitions", Requisition(department, hiringManager: manager), Ct))).GetProperty("id").GetGuid();
        string candidate = CoreHrApi.Unique("Asha");
        await OkAsync(await admin.PostAsJsonAsync("/api/v1/recruitment/candidates", new { Details = Candidate(candidate), Source = "Direct", RequisitionId = requisitionId }, Ct));
        Guid applicationId = (await admin.GetFromJsonAsync<JsonElement[]>($"/api/v1/recruitment/applications?requisitionId={requisitionId}", Ct))!.ShouldHaveSingleItem().GetProperty("id").GetGuid();
        object Interview(params Guid[] panel) => new
        {
            Round = "Technical 1",
            ScheduledAt = new DateTime(2030, 3, 4, 4, 30, 0, DateTimeKind.Utc),
            DurationMinutes = 60,
            Mode = "Video",
            Location = "https://meet.example/abc",
            Panel = panel,
        };

        JsonElement scheduled = await OkAsync(await admin.PostAsJsonAsync($"/api/v1/recruitment/applications/{applicationId}/interviews", Interview(panelist), Ct));
        Guid interviewId = scheduled.GetProperty("interviews")[0].GetProperty("id").GetGuid();
        using HttpClient first = await PersonAsync(factory, panelist);
        string inbox = (await first.GetFromJsonAsync<JsonElement>("/api/v1/notifications", Ct)).ToString();
        inbox.ShouldContain(candidate);
        inbox.ShouldContain($"/me/interviews/{interviewId}");

        await OkAsync(await admin.PutAsJsonAsync($"/api/v1/recruitment/interviews/{interviewId}", Interview(panelist, joiner), Ct));
        using HttpClient second = await PersonAsync(factory, joiner);
        (await second.GetFromJsonAsync<JsonElement>("/api/v1/notifications", Ct)).ToString().ShouldContain(candidate);
    }

    [Fact]
    public async Task An_offer_cannot_skip_its_steps_and_a_declined_offer_closes_the_application()
    {
        using HttpClient admin = await factory.CreateAdminClientAsync();
        Guid department = await CoreHrApi.DepartmentAsync(admin);
        JsonElement requisition = await OkAsync(await admin.PostAsJsonAsync("/api/v1/recruitment/requisitions", Requisition(department, openings: 2), Ct));
        Guid requisitionId = requisition.GetProperty("id").GetGuid();
        JsonElement added = await OkAsync(await admin.PostAsJsonAsync("/api/v1/recruitment/candidates", new { Details = Candidate("Neha"), Source = "JobBoard", RequisitionId = requisitionId }, Ct));
        Guid applicationId = added.GetProperty("applications")[0].GetProperty("id").GetGuid();

        (await admin.PostAsJsonAsync($"/api/v1/recruitment/applications/{applicationId}/move", new { Stage = "Offer" }, Ct)).StatusCode.ShouldBe(HttpStatusCode.UnprocessableEntity);
        JsonElement draft = await OkAsync(await admin.PostAsJsonAsync("/api/v1/recruitment/offers", new
        {
            ApplicationId = applicationId,
            Terms = new { AnnualCtc = 1_700_000m, Currency = "", JoiningDate = Iso(Today.AddDays(30)), Designation = "Senior Engineer" },
            Submit = false,
        }, Ct));
        draft.GetProperty("withinBudget").GetBoolean().ShouldBeFalse();
        draft.GetProperty("currency").GetString().ShouldBe("INR");
        Guid offerId = draft.GetProperty("id").GetGuid();
        (await admin.PostAsync($"/api/v1/recruitment/offers/{offerId}/send", null, Ct)).StatusCode.ShouldBe(HttpStatusCode.UnprocessableEntity);
        (await admin.PostAsJsonAsync("/api/v1/recruitment/offers", new { ApplicationId = applicationId, Terms = new { AnnualCtc = 1m, Currency = "INR", JoiningDate = Iso(Today.AddDays(30)), Designation = "X" }, Submit = false }, Ct))
            .StatusCode.ShouldBe(HttpStatusCode.UnprocessableEntity);

        await OkAsync(await admin.PostAsync($"/api/v1/recruitment/offers/{offerId}/submit", null, Ct));
        await OkAsync(await admin.PostAsync($"/api/v1/recruitment/offers/{offerId}/send", null, Ct));
        (await admin.PostAsJsonAsync($"/api/v1/recruitment/offers/{offerId}/hire", new { }, Ct)).StatusCode.ShouldBe(HttpStatusCode.UnprocessableEntity);
        JsonElement declined = await OkAsync(await admin.PostAsJsonAsync($"/api/v1/recruitment/offers/{offerId}/respond", new { Accepted = false, Reason = "Matched by current employer", ReasonCode = "CounterOffer" }, Ct));
        declined.GetProperty("status").GetString().ShouldBe("Declined");

        JsonElement application = await admin.GetFromJsonAsync<JsonElement>($"/api/v1/recruitment/applications/{applicationId}", Ct);
        JsonElement closed = application.GetProperty("application");
        closed.GetProperty("stage").GetString().ShouldBe("Withdrawn");
        closed.GetProperty("dropKind").GetString().ShouldBe("OfferDeclined");
        closed.GetProperty("dropReason").GetString().ShouldBe("CounterOffer");
        closed.GetProperty("leftAt").GetString().ShouldBe("Offer");
        application.GetProperty("history").GetArrayLength().ShouldBeGreaterThanOrEqualTo(3);

        // Reopening an offer decline puts it back at interview: that offer is over.
        JsonElement reopened = await OkAsync(await admin.PostAsJsonAsync($"/api/v1/recruitment/applications/{applicationId}/reopen", new { Note = (string?)null }, Ct));
        reopened.GetProperty("application").GetProperty("stage").GetString().ShouldBe("Interview");

        JsonElement analytics = await admin.GetFromJsonAsync<JsonElement>("/api/v1/recruitment/analytics", Ct);
        analytics.GetProperty("offersDeclined").GetInt32().ShouldBeGreaterThanOrEqualTo(1);
    }

    [Fact]
    public async Task Many_candidates_move_or_drop_at_once_and_a_dropped_one_shows_how_far_it_got_and_can_be_reopened()
    {
        using HttpClient admin = await factory.CreateAdminClientAsync();
        Guid department = await CoreHrApi.DepartmentAsync(admin);
        Guid requisitionId = (await OkAsync(await admin.PostAsJsonAsync("/api/v1/recruitment/requisitions", Requisition(department, openings: 2), Ct))).GetProperty("id").GetGuid();
        var ids = new List<Guid>();
        foreach (string name in new[] { "Arun", "Bela", "Chirag" })
        {
            JsonElement added = await OkAsync(await admin.PostAsJsonAsync("/api/v1/recruitment/candidates", new { Details = Candidate(name), Source = "JobBoard", RequisitionId = requisitionId }, Ct));
            ids.Add(added.GetProperty("applications")[0].GetProperty("id").GetGuid());
        }

        // Offer can't be reached in bulk; screening can, and an unknown id is reported, not fatal.
        (await admin.PostAsJsonAsync("/api/v1/recruitment/applications/bulk/move", new { Ids = ids, Stage = "Offer" }, Ct)).StatusCode.ShouldBe(HttpStatusCode.UnprocessableEntity);
        JsonElement moved = await OkAsync(await admin.PostAsJsonAsync("/api/v1/recruitment/applications/bulk/move", new { Ids = ids.Append(Guid.NewGuid()), Stage = "Screening" }, Ct));
        moved.GetProperty("done").GetInt32().ShouldBe(3);
        moved.GetProperty("failed").GetArrayLength().ShouldBe(1);

        // Rejecting needs a reason; with one, two go and the stage they left at is kept.
        (await admin.PostAsJsonAsync("/api/v1/recruitment/applications/bulk/drop", new { Ids = ids.Take(2), Kind = "RejectedByUs" }, Ct)).StatusCode.ShouldBe(HttpStatusCode.UnprocessableEntity);
        JsonElement dropped = await OkAsync(await admin.PostAsJsonAsync("/api/v1/recruitment/applications/bulk/drop", new { Ids = ids.Take(2), Kind = "RejectedByUs", ReasonCode = "NoticePeriod" }, Ct));
        dropped.GetProperty("done").GetInt32().ShouldBe(2);

        // The third candidate stops answering: a no-show.
        await OkAsync(await admin.PostAsJsonAsync($"/api/v1/recruitment/applications/{ids[2]}/withdraw", new { Reason = "Three calls, no answer", ReasonCode = "NotReachable", Kind = "NoShow" }, Ct));

        JsonElement[] rows = [.. (await admin.GetFromJsonAsync<JsonElement>($"/api/v1/recruitment/applications?requisitionId={requisitionId}", Ct)).EnumerateArray()];
        JsonElement first = rows.Single(row => row.GetProperty("id").GetGuid() == ids[0]);
        first.GetProperty("stage").GetString().ShouldBe("Rejected");
        first.GetProperty("dropKind").GetString().ShouldBe("RejectedByUs");
        first.GetProperty("dropReason").GetString().ShouldBe("NoticePeriod");
        first.GetProperty("leftAt").GetString().ShouldBe("Screening");
        first.GetProperty("rejectionReason").GetString().ShouldBe("Notice period");
        JsonElement third = rows.Single(row => row.GetProperty("id").GetGuid() == ids[2]);
        third.GetProperty("stage").GetString().ShouldBe("Withdrawn");
        third.GetProperty("dropKind").GetString().ShouldBe("NoShow");

        // A second drop of a dropped one fails per row; reopen brings it back to screening.
        JsonElement again = await OkAsync(await admin.PostAsJsonAsync("/api/v1/recruitment/applications/bulk/drop", new { Ids = ids.Take(1), Kind = "BackedOut" }, Ct));
        again.GetProperty("done").GetInt32().ShouldBe(0);
        again.GetProperty("failed")[0].GetProperty("message").GetString()!.ShouldContain("rejected");
        JsonElement reopened = await OkAsync(await admin.PostAsJsonAsync($"/api/v1/recruitment/applications/{ids[0]}/reopen", new { Note = "Notice period can be bought out" }, Ct));
        reopened.GetProperty("application").GetProperty("stage").GetString().ShouldBe("Screening");
        (!reopened.GetProperty("application").TryGetProperty("dropKind", out JsonElement kind) || kind.ValueKind == JsonValueKind.Null).ShouldBeTrue();
        (await admin.PostAsJsonAsync($"/api/v1/recruitment/applications/{ids[0]}/reopen", new { Note = (string?)null }, Ct)).StatusCode.ShouldBe(HttpStatusCode.UnprocessableEntity);
    }

    [Fact]
    public async Task Onboarding_assigns_owners_completes_when_required_tasks_are_done_and_reminds_overdue_owners()
    {
        using HttpClient admin = await factory.CreateAdminClientAsync();
        Guid department = await CoreHrApi.DepartmentAsync(admin);
        Guid manager = await CoreHrApi.HireAsync(admin, department);
        Guid itOwner = await CoreHrApi.HireAsync(admin, department);
        await factory.DeliverEventsAsync();
        await OkAsync(await admin.PutAsJsonAsync("/api/v1/onboarding/owners", new { HrOwnerEmployeeId = manager, ItOwnerEmployeeId = itOwner, AdminOwnerEmployeeId = itOwner }, Ct));

        // A department-specific checklist beats the default for that department.
        JsonElement[] templates = (await OkAsync(await admin.PostAsJsonAsync("/api/v1/onboarding/templates", new
        {
            Details = new
            {
                Name = "Engineering " + CoreHrApi.Unique("T"),
                DepartmentId = department,
                IsDefault = false,
                Tasks = new object[]
                {
                    new { Title = "Laptop", Category = "Laptop", Assignee = "It", DueOffsetDays = -1 },
                    new { Title = "Sign policies", Category = "Documents", Assignee = "Employee", DueOffsetDays = 0 },
                    new { Title = "Team lunch", Category = "ManagerIntroduction", Assignee = "Manager", DueOffsetDays = 2, Required = false },
                },
            },
        }, Ct))).EnumerateArray().ToArray();
        templates.ShouldContain(row => row.GetProperty("isDefault").GetBoolean());

        // A joiner who started in 2024, so everything is already overdue.
        Guid joiner = await CoreHrApi.HireAsync(admin, department, manager);
        await factory.DeliverEventsAsync();
        JsonElement summary = (await admin.GetFromJsonAsync<JsonElement[]>($"/api/v1/onboarding/cases?open=true&employeeId={joiner}", Ct))!.Single();
        summary.GetProperty("templateName").GetString()!.ShouldStartWith("Engineering");
        Guid caseId = summary.GetProperty("id").GetGuid();
        JsonElement view = await admin.GetFromJsonAsync<JsonElement>($"/api/v1/onboarding/cases/{caseId}", Ct);
        JsonElement[] tasks = [.. view.GetProperty("tasks").EnumerateArray()];
        tasks.Length.ShouldBe(3);
        Guid laptop = tasks.Single(task => task.GetProperty("title").GetString() == "Laptop").GetProperty("id").GetGuid();
        Guid policies = tasks.Single(task => task.GetProperty("title").GetString() == "Sign policies").GetProperty("id").GetGuid();
        Guid lunch = tasks.Single(task => task.GetProperty("title").GetString() == "Team lunch").GetProperty("id").GetGuid();
        tasks.Single(task => task.GetProperty("title").GetString() == "Laptop").GetProperty("assigneeEmployeeId").GetGuid().ShouldBe(itOwner);

        int reminded = 0;
        await factory.RunAsWorkerAsync(async services => reminded = await services.GetRequiredService<OnboardingService>().DailyAsync(Ct));
        reminded.ShouldBeGreaterThanOrEqualTo(2);

        // The IT owner sees and closes their task; the joiner signs; a required task cannot be skipped.
        using HttpClient it = await factory.CreateScopedUserClientAsync(Email("it"), itOwner, (Permissions.Self.OnboardingView, DataScope.Own));
        (await it.GetFromJsonAsync<JsonElement[]>("/api/v1/me/onboarding/tasks", Ct))!.ShouldContain(task => task.GetProperty("id").GetGuid() == laptop);
        (await it.PostAsJsonAsync($"/api/v1/onboarding/tasks/{policies}/finish", new { Skipped = false }, Ct)).StatusCode.ShouldBe(HttpStatusCode.NotFound);
        await OkAsync(await it.PostAsJsonAsync($"/api/v1/onboarding/tasks/{laptop}/finish", new { Skipped = false, Notes = "ThinkPad T14 issued" }, Ct));

        using HttpClient self = await factory.CreateScopedUserClientAsync(Email("joiner"), joiner, (Permissions.Self.OnboardingView, DataScope.Own));
        JsonElement my = await self.GetFromJsonAsync<JsonElement>("/api/v1/me/onboarding", Ct);
        my.GetProperty("case").GetProperty("id").GetGuid().ShouldBe(caseId);
        (await self.PostAsJsonAsync($"/api/v1/onboarding/tasks/{policies}/finish", new { Skipped = true }, Ct)).StatusCode.ShouldBe(HttpStatusCode.UnprocessableEntity);
        await OkAsync(await self.PostAsJsonAsync($"/api/v1/onboarding/tasks/{policies}/finish", new { Skipped = false }, Ct));

        // Only the optional task is left, so the case is complete.
        JsonElement done = await admin.GetFromJsonAsync<JsonElement>($"/api/v1/onboarding/cases/{caseId}", Ct);
        done.GetProperty("case").GetProperty("status").GetString().ShouldBe("Completed");
        done.GetProperty("tasks").EnumerateArray().Single(task => task.GetProperty("id").GetGuid() == lunch).GetProperty("status").GetString().ShouldBe("Pending");

        // Reopening a required task reopens the case.
        await OkAsync(await admin.PostAsync($"/api/v1/onboarding/tasks/{laptop}/reopen", null, Ct));
        (await admin.GetFromJsonAsync<JsonElement>($"/api/v1/onboarding/cases/{caseId}", Ct)).GetProperty("case").GetProperty("status").GetString().ShouldBe("InProgress");

        JsonElement dashboard = await admin.GetFromJsonAsync<JsonElement>("/api/v1/onboarding/dashboard", Ct);
        dashboard.GetProperty("open").GetInt32().ShouldBeGreaterThanOrEqualTo(1);
    }

    [Fact]
    public async Task An_offer_letter_goes_to_the_candidate_with_a_private_link_where_they_read_and_accept_it()
    {
        using HttpClient admin = await factory.CreateAdminClientAsync();
        Guid department = await CoreHrApi.DepartmentAsync(admin);
        Guid manager = await CoreHrApi.HireAsync(admin, department);
        Guid requisitionId = (await OkAsync(await admin.PostAsJsonAsync("/api/v1/recruitment/requisitions", Requisition(department, hiringManager: manager), Ct))).GetProperty("id").GetGuid();
        string first = CoreHrApi.Unique("Nisha");
        string firstAddress = Email("nisha-old");
        await OkAsync(await admin.PostAsJsonAsync("/api/v1/recruitment/candidates", new { Details = Candidate(first, firstAddress), Source = "Direct", RequisitionId = requisitionId }, Ct));
        Guid applicationId = (await admin.GetFromJsonAsync<JsonElement[]>($"/api/v1/recruitment/applications?requisitionId={requisitionId}", Ct))!.ShouldHaveSingleItem().GetProperty("id").GetGuid();
        JsonElement drafted = await OkAsync(await admin.PostAsJsonAsync("/api/v1/recruitment/offers", new
        {
            ApplicationId = applicationId,
            Terms = new { AnnualCtc = 1_250_000m, Currency = "INR", JoiningDate = Iso(Today.AddDays(30)), Designation = "Backend Engineer", ExpiresOn = Iso(Today.AddDays(10)) },
            Submit = true,
        }, Ct));
        Guid id = drafted.GetProperty("id").GetGuid();
        string offers = $"/api/v1/recruitment/offers/{id}";

        // No letter yet, so there is nothing to email.
        HttpResponseMessage early = await admin.PostAsJsonAsync($"{offers}/send", new { To = firstAddress }, Ct);
        early.StatusCode.ShouldBe(HttpStatusCode.UnprocessableEntity);
        (await early.Content.ReadAsStringAsync(Ct)).ShouldContain("OFFER_NO_LETTER");

        // Filled in from the Offer letter template...
        (await OkAsync(await admin.PostAsync($"{offers}/letter/generate", null, Ct))).GetProperty("letterSource").GetString().ShouldBe("Generated");
        string page = await admin.GetStringAsync($"{offers}/letter", Ct);
        page.ShouldContain(first);
        page.ShouldContain("Backend Engineer");
        page.ShouldContain("₹12,50,000");

        // ...or replaced by a letter made elsewhere; only PDF or Word.
        using (var wrong = new MultipartFormDataContent { { new ByteArrayContent("MZ"u8.ToArray()), "file", "letter.exe" } })
        {
            (await admin.PostAsync($"{offers}/letter", wrong, Ct)).StatusCode.ShouldBe(HttpStatusCode.UnprocessableEntity);
        }

        using (var pdf = new MultipartFormDataContent { { new ByteArrayContent("%PDF-1.4 signed offer"u8.ToArray()), "file", "Signed offer.pdf" } })
        {
            JsonElement uploaded = await OkAsync(await admin.PostAsync($"{offers}/letter", pdf, Ct));
            uploaded.GetProperty("letterSource").GetString().ShouldBe("Uploaded");
            uploaded.GetProperty("letterFileName").GetString().ShouldBe("Signed offer.pdf");
        }

        (await admin.GetFromJsonAsync<JsonElement>($"{offers}/email-draft", Ct)).GetProperty("to").GetString().ShouldBe(firstAddress);
        string copy = Email("hr-copy");
        JsonElement sent = await OkAsync(await admin.PostAsJsonAsync($"{offers}/send", new { To = firstAddress, Cc = new[] { copy }, Message = "please find your offer attached." }, Ct));
        sent.GetProperty("status").GetString().ShouldBe("Sent");
        sent.GetProperty("sentToEmail").GetString().ShouldBe(firstAddress);
        string oldToken = await LinkTokenAsync(firstAddress);
        (await LinkTokenAsync(copy)).ShouldBe(oldToken);

        // Sending again to a corrected address replaces the link: the first email stops working.
        string address = Email("nisha");
        await OkAsync(await admin.PostAsJsonAsync($"{offers}/send", new { To = address }, Ct));
        string token = await LinkTokenAsync(address);
        token.ShouldNotBe(oldToken);

        using HttpClient candidate = factory.CreateAnonymousClient();
        (await candidate.GetAsync($"/api/v1/public/offers/{oldToken}", Ct)).StatusCode.ShouldBe(HttpStatusCode.NotFound);
        (await candidate.GetAsync($"/api/v1/public/offers/{new string('x', 43)}", Ct)).StatusCode.ShouldBe(HttpStatusCode.NotFound);

        JsonElement view = await candidate.GetFromJsonAsync<JsonElement>($"/api/v1/public/offers/{token}", Ct);
        view.GetProperty("candidateName").GetString()!.ShouldStartWith(first);
        view.GetProperty("designation").GetString().ShouldBe("Backend Engineer");
        view.GetProperty("canRespond").GetBoolean().ShouldBeTrue();
        view.GetProperty("letterIsPage").GetBoolean().ShouldBeFalse();
        view.TryGetProperty("withinBudget", out _).ShouldBeFalse();
        (await candidate.GetByteArrayAsync($"/api/v1/public/offers/{token}/letter", Ct)).Take(4).ShouldBe("%PDF"u8.ToArray());
        (await admin.GetFromJsonAsync<JsonElement>(offers, Ct)).TryGetProperty("viewedDate", out _).ShouldBeTrue();

        // The typed name is the signature: without it there is no answer.
        HttpResponseMessage unsigned = await candidate.PostAsJsonAsync($"/api/v1/public/offers/{token}/respond", new { Accepted = true, FullName = " " }, Ct);
        unsigned.StatusCode.ShouldBe(HttpStatusCode.UnprocessableEntity);
        JsonElement answered = await OkAsync(await candidate.PostAsJsonAsync($"/api/v1/public/offers/{token}/respond", new { Accepted = true, FullName = $"{first} Rao" }, Ct));
        answered.GetProperty("status").GetString().ShouldBe("Accepted");
        answered.GetProperty("canRespond").GetBoolean().ShouldBeFalse();
        (await candidate.PostAsJsonAsync($"/api/v1/public/offers/{token}/respond", new { Accepted = false, FullName = first }, Ct)).StatusCode.ShouldBe(HttpStatusCode.UnprocessableEntity);

        JsonElement accepted = await admin.GetFromJsonAsync<JsonElement>(offers, Ct);
        accepted.GetProperty("status").GetString().ShouldBe("Accepted");
        accepted.GetProperty("responseName").GetString().ShouldBe($"{first} Rao");

        // An answered offer's letter stays as it was.
        (await admin.PostAsync($"{offers}/letter/generate", null, Ct)).StatusCode.ShouldBe(HttpStatusCode.UnprocessableEntity);

        // Accepting online keeps a signed copy: the acceptance with the typed name, naming the letter and its fingerprint.
        accepted.GetProperty("signedCopyFileName").GetString()!.ShouldEndWith(".html");
        string signed = await admin.GetStringAsync($"{offers}/signed-copy", Ct);
        signed.ShouldContain("Acceptance");
        signed.ShouldContain($"{first} Rao");
        signed.ShouldContain("Signed offer.pdf (SHA-256 ");
        answered.GetProperty("hasSignedCopy").GetBoolean().ShouldBeTrue();
        (await candidate.GetStringAsync($"/api/v1/public/offers/{token}/signed-copy", Ct)).ShouldBe(signed);

        // At hire, the letter and the signed copy go into the new employee's documents.
        string number = accepted.GetProperty("number").GetString()!;
        Guid employeeId = (await OkAsync(await admin.PostAsJsonAsync($"{offers}/hire", new { AcknowledgeBgv = true }, Ct))).GetProperty("employeeId").GetGuid();
        JsonElement documents = await admin.GetFromJsonAsync<JsonElement>($"/api/v1/documents?ownerType=Employee&ownerId={employeeId}", Ct);
        List<string> titles = [.. documents.GetProperty("items").EnumerateArray().Select(document => document.GetProperty("title").GetString()!)];
        titles.ShouldContain($"Offer letter {number}");
        titles.ShouldContain($"Signed offer {number}");
    }

    [Fact]
    public async Task An_offer_letter_carries_a_salary_breakup_and_an_unanswered_offer_is_reminded_once_then_expires()
    {
        using HttpClient admin = await factory.CreateAdminClientAsync();
        Guid department = await CoreHrApi.DepartmentAsync(admin);
        Guid requisitionId = (await OkAsync(await admin.PostAsJsonAsync("/api/v1/recruitment/requisitions", Requisition(department), Ct))).GetProperty("id").GetGuid();
        string name = CoreHrApi.Unique("Kabir");
        string address = Email("kabir");
        await OkAsync(await admin.PostAsJsonAsync("/api/v1/recruitment/candidates", new { Details = Candidate(name, address), Source = "Direct", RequisitionId = requisitionId }, Ct));
        Guid applicationId = (await admin.GetFromJsonAsync<JsonElement[]>($"/api/v1/recruitment/applications?requisitionId={requisitionId}", Ct))!.ShouldHaveSingleItem().GetProperty("id").GetGuid();
        Guid id = (await OkAsync(await admin.PostAsJsonAsync("/api/v1/recruitment/offers", new
        {
            ApplicationId = applicationId,
            Terms = new { AnnualCtc = 1_200_000m, Currency = "INR", JoiningDate = Iso(Today.AddDays(30)), Designation = "Data Engineer", ExpiresOn = Iso(Today.AddDays(2)) },
            Submit = true,
        }, Ct))).GetProperty("id").GetGuid();
        string offers = $"/api/v1/recruitment/offers/{id}";

        // The generated letter ends with the CTC laid out on the standard salary structure.
        await OkAsync(await admin.PostAsync($"{offers}/letter/generate", null, Ct));
        string letter = await admin.GetStringAsync($"{offers}/letter", Ct);
        letter.ShouldContain("Annexure A: Salary breakup");
        letter.ShouldContain("Total cost to company");
        letter.ShouldContain("₹12,00,000");

        await OkAsync(await admin.PostAsJsonAsync($"{offers}/send", new { To = address }, Ct));
        string token = (await LinkTokensAsync(address)).ShouldHaveSingleItem();

        using HttpClient candidate = factory.CreateAnonymousClient();
        JsonElement view = await candidate.GetFromJsonAsync<JsonElement>($"/api/v1/public/offers/{token}", Ct);
        JsonElement[] breakup = [.. view.GetProperty("breakup").EnumerateArray()];
        breakup.ShouldContain(line => line.GetProperty("kind").GetString() == "Earning");
        breakup.ShouldNotContain(line => line.GetProperty("kind").GetString() == "Deduction");
        view.GetProperty("monthlyGross").GetDecimal().ShouldBeGreaterThan(0m);
        view.GetProperty("hasSignedCopy").GetBoolean().ShouldBeFalse();

        // Two days out the candidate is reminded once, with the same link.
        (int, int) first = default;
        await factory.RunAsWorkerAsync(async services => first = await services.GetRequiredService<OfferLetterService>().SweepAsync(Ct));
        await factory.RunAsWorkerAsync(async services => await services.GetRequiredService<OfferLetterService>().SweepAsync(Ct));
        first.Item2.ShouldBeGreaterThanOrEqualTo(1);
        (await LinkTokensAsync(address)).ShouldBe([token, token]);
        (await admin.GetFromJsonAsync<JsonElement>(offers, Ct)).TryGetProperty("reminderSentDate", out _).ShouldBeTrue();

        // Unanswered past its date, it expires: the link shows it, and nothing more can be answered.
        await factory.RunAsWorkerAsync(async services =>
            await services.GetRequiredService<AppDbContext>().Database.ExecuteSqlAsync($"UPDATE rec.Offer SET ExpiresOn = {Today.AddDays(-1)} WHERE Id = {id}", Ct));
        (int Expired, int Reminded) swept = default;
        await factory.RunAsWorkerAsync(async services => swept = await services.GetRequiredService<OfferLetterService>().SweepAsync(Ct));
        swept.Expired.ShouldBeGreaterThanOrEqualTo(1);
        (await admin.GetFromJsonAsync<JsonElement>(offers, Ct)).GetProperty("status").GetString().ShouldBe("Expired");
        JsonElement expired = await candidate.GetFromJsonAsync<JsonElement>($"/api/v1/public/offers/{token}", Ct);
        expired.GetProperty("status").GetString().ShouldBe("Expired");
        expired.GetProperty("canRespond").GetBoolean().ShouldBeFalse();
        (await candidate.PostAsJsonAsync($"/api/v1/public/offers/{token}/respond", new { Accepted = true, FullName = name }, Ct)).StatusCode.ShouldBe(HttpStatusCode.UnprocessableEntity);
        (await admin.PostAsync($"{offers}/withdraw", null, Ct)).StatusCode.ShouldBe(HttpStatusCode.UnprocessableEntity);

        // An expired offer is not live, so the application can have a new one.
        (await admin.PostAsJsonAsync("/api/v1/recruitment/offers", new
        {
            ApplicationId = applicationId,
            Terms = new { AnnualCtc = 1_250_000m, Currency = "INR", JoiningDate = Iso(Today.AddDays(40)), Designation = "Data Engineer" },
            Submit = false,
        }, Ct)).StatusCode.ShouldBe(HttpStatusCode.OK);
    }

    /// <summary>The link tokens in every email to this address, oldest first.</summary>
    private async Task<List<string>> LinkTokensAsync(string address)
    {
        List<string> bodies = [];
        await factory.RunAsWorkerAsync(async provider =>
            bodies = await provider.GetRequiredService<AppDbContext>().Set<EmailMessage>().AsNoTracking().Where(row => row.ToAddress == address).OrderBy(row => row.CreatedDate).Select(row => row.Body).ToListAsync(Ct));
        return [.. bodies.Select(body => Regex.Match(body, @"https://localhost/offer/([A-Za-z0-9_-]{43})")).Where(link => link.Success).Select(link => link.Groups[1].Value)];
    }

    /// <summary>The token in the link of the latest offer email to this address.</summary>
    private async Task<string> LinkTokenAsync(string address)
    {
        string body = string.Empty;
        await factory.RunAsWorkerAsync(async provider =>
            body = (await provider.GetRequiredService<AppDbContext>().Set<EmailMessage>().AsNoTracking().Where(row => row.ToAddress == address).ToListAsync(Ct)).ShouldHaveSingleItem().Body);
        Match link = Regex.Match(body, @"https://localhost/offer/([A-Za-z0-9_-]{43})");
        link.Success.ShouldBeTrue(body);
        return link.Groups[1].Value;
    }

    /// <summary>Drafts an offer joining on <paramref name="joining"/>, approves it (no chain configured), sends it and records acceptance.</summary>
    private static async Task<Guid> AcceptedOfferAsync(HttpClient admin, Guid applicationId, DateOnly joining)
    {
        JsonElement offer = await OkAsync(await admin.PostAsJsonAsync("/api/v1/recruitment/offers", new
        {
            ApplicationId = applicationId,
            Terms = new { AnnualCtc = 1_450_000m, Currency = "INR", JoiningDate = Iso(joining), Designation = "Backend Engineer" },
            Submit = true,
        }, Ct));
        offer.GetProperty("status").GetString().ShouldBe("Approved");
        offer.GetProperty("number").GetString().ShouldStartWith($"OFF-{Today.Year}-");
        Guid id = offer.GetProperty("id").GetGuid();
        await OkAsync(await admin.PostAsync($"/api/v1/recruitment/offers/{id}/send", null, Ct));
        (await OkAsync(await admin.PostAsJsonAsync($"/api/v1/recruitment/offers/{id}/respond", new { Accepted = true }, Ct))).GetProperty("status").GetString().ShouldBe("Accepted");
        return id;
    }
}
