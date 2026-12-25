using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Gggs.BuildingBlocks.Security;
using Gggs.Data;
using Gggs.Modules.Workflow.Domain;
using Shouldly;
using static Gggs.Api.IntegrationTests.DeliveryApi;

namespace Gggs.Api.IntegrationTests;

/// <summary>
/// Every role may act on approvals. That opens the records a person was asked to approve, and no others:
/// runs, offers, promotions and plans all carry pay.
/// </summary>
[Collection(nameof(ApiCollection))]
public sealed class ApproverAccessTests(PeopleOsApiFactory factory)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Only_the_person_asked_to_approve_a_record_can_open_it_without_its_own_permission()
    {
        using HttpClient admin = await factory.CreateAdminClientAsync();
        Guid department = await CoreHrApi.DepartmentAsync(admin);
        Guid manager = await CoreHrApi.HireAsync(admin, department);
        Guid employee = await CoreHrApi.HireAsync(admin, department);

        Guid run = Id(await OkAsync(await admin.PostAsJsonAsync("/api/v1/payroll/runs", new { Period = "2022-05-01" }, Ct)));
        Guid plan = Id((await OkAsync(await admin.PostAsJsonAsync("/api/v1/workforce/plans", new { Name = "Plan " + CoreHrApi.Unique("P"), Year = 2027, EffectiveDate = "2027-01-01" }, Ct))).GetProperty("plan"));
        Guid promotion = Id(await OkAsync(await admin.PostAsJsonAsync("/api/v1/career/promotions", new
        {
            EmployeeId = employee,
            Details = new { ProposedDesignation = "Senior Engineer", ProposedAnnualCtc = 2_000_000m, EffectiveDate = "2027-01-01", Justification = "Leads the billing platform." },
            Submit = false,
        }, Ct)));
        Guid offer = await OfferAsync(admin, department, manager);
        (string Subject, Guid Id, string Path)[] records =
        [
            ("payroll.run", run, $"/api/v1/payroll/runs/{run}"),
            ("workforce.plan", plan, $"/api/v1/workforce/plans/{plan}"),
            ("career.promotion", promotion, $"/api/v1/career/promotions/{promotion}"),
            ("recruitment.offer", offer, $"/api/v1/recruitment/offers/{offer}"),
        ];

        Guid approver = await CoreHrApi.HireAsync(admin, department);
        using HttpClient client = await factory.CreateScopedUserClientAsync($"{CoreHrApi.Unique("approver")}@example.com".ToLowerInvariant(), approver, (Permissions.Workflow.TaskAct, DataScope.Own));
        foreach ((string subject, _, string path) in records)
        {
            (await client.GetAsync(path, Ct)).StatusCode.ShouldBe(HttpStatusCode.NotFound, subject);
        }

        await using (AppDbContext context = factory.CreateContext())
        {
            foreach ((string subject, Guid id, _) in records)
            {
                var instance = WorkflowInstance.Start(null, subject, id, "Approve", null, null, Guid.NewGuid(), new Dictionary<string, string>(), DateTime.UtcNow);
                context.Set<WorkflowInstance>().Add(instance);
                context.Set<WorkflowTask>().Add(WorkflowTask.Assign(instance, 0, "Approval", approver, null, null));
            }

            await context.SaveChangesAsync(Ct);
        }

        foreach ((string subject, _, string path) in records)
        {
            (await client.GetAsync(path, Ct)).StatusCode.ShouldBe(HttpStatusCode.OK, subject);
        }
    }

    private static async Task<Guid> OfferAsync(HttpClient admin, Guid department, Guid manager)
    {
        Guid requisition = Id(await OkAsync(await admin.PostAsJsonAsync("/api/v1/recruitment/requisitions", HiringTests.Requisition(department, hiringManager: manager), Ct)));
        string name = CoreHrApi.Unique("Asha");
        await OkAsync(await admin.PostAsJsonAsync("/api/v1/recruitment/candidates", new { Details = HiringTests.Candidate(name, $"{name}@example.com".ToLowerInvariant()), Source = "Direct", RequisitionId = requisition }, Ct));
        Guid application = Id((await admin.GetFromJsonAsync<JsonElement[]>($"/api/v1/recruitment/applications?requisitionId={requisition}", Ct))!.ShouldHaveSingleItem());
        return Id(await OkAsync(await admin.PostAsJsonAsync("/api/v1/recruitment/offers", new
        {
            ApplicationId = application,
            Terms = new { AnnualCtc = 1_250_000m, Currency = "INR", JoiningDate = "2027-02-01", Designation = "Backend Engineer", ExpiresOn = "2027-01-20" },
            Submit = false,
        }, Ct)));
    }

    private static Guid Id(JsonElement row) => row.GetProperty("id").GetGuid();
}
