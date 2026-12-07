using Gggs.BuildingBlocks.Domain.Abstractions;
using Gggs.BuildingBlocks.Jobs;
using Gggs.Data;
using Gggs.Modules.Identity.Domain.Users;
using Gggs.Modules.Platform.Application.Usage;
using Gggs.Modules.Platform.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Shouldly;

namespace Gggs.Api.IntegrationTests;

/// <summary>
/// The installation's side of the handshake with the platform console: requests the console makes
/// for this customer are carried out here by the worker's platform-sync job, and the results reported
/// back under the customer's id - without the console ever touching this database. Requests for any
/// other customer belong to that customer's installation and are left alone.
/// </summary>
[Collection(nameof(ApiCollection))]
public sealed class PlatformSyncTests(PeopleOsApiFactory factory)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task AnAdministratorRequest_IsCarriedOutOnce_AndReportedToTheConsole()
    {
        string email = $"deputy-{Guid.NewGuid():N}@testco.example";
        Guid addRequest = Guid.CreateVersion7();
        await using (PlatformCatalogDbContext catalog = Catalog())
        {
            catalog.ProvisioningRequests.Add(Request(addRequest, PeopleOsApiFactory.CustomerId, ProvisioningRequestKind.AddAdministrator, email));
            await catalog.SaveChangesAsync(Ct);
        }

        await RunSyncAsync();

        await using (PlatformCatalogDbContext catalog = Catalog())
        {
            ProvisioningRequestRow done = await catalog.ProvisioningRequests.SingleAsync(row => row.Id == addRequest, Ct);
            done.Status.ShouldBe(ProvisioningRequestStatus.Done, done.Result);
            (await catalog.Administrators.Where(row => row.CustomerId == PeopleOsApiFactory.CustomerId).Select(row => row.Email).ToListAsync(Ct))
                .ShouldContain(email);
        }

        // Running again changes nothing: a request is carried out once.
        await RunSyncAsync();
        await using AppDbContext db = factory.CreateContext();
        User deputy = await db.Set<User>().SingleAsync(user => user.Email == email, Ct);
        deputy.Status.ShouldBe(UserStatus.Invited);
    }

    [Fact]
    public async Task ARequestForAnotherCustomer_IsLeftForThatCustomersInstallation()
    {
        Guid request = Guid.CreateVersion7();
        await using (PlatformCatalogDbContext catalog = Catalog())
        {
            catalog.ProvisioningRequests.Add(Request(request, Guid.CreateVersion7(), ProvisioningRequestKind.AddAdministrator, $"elsewhere-{Guid.NewGuid():N}@other.example"));
            await catalog.SaveChangesAsync(Ct);
        }

        await RunSyncAsync();

        await using PlatformCatalogDbContext check = Catalog();
        (await check.ProvisioningRequests.SingleAsync(row => row.Id == request, Ct)).Status.ShouldBe(ProvisioningRequestStatus.Pending);
    }

    [Fact]
    public async Task ASeedingRequest_IsRefused_BecauseInstallationsAreSetUpOnTheServer()
    {
        Guid request = Guid.CreateVersion7();
        await using (PlatformCatalogDbContext catalog = Catalog())
        {
            catalog.ProvisioningRequests.Add(Request(request, PeopleOsApiFactory.CustomerId, ProvisioningRequestKind.SeedOrganisation, "owner@testco.example"));
            await catalog.SaveChangesAsync(Ct);
        }

        await RunSyncAsync();

        await using PlatformCatalogDbContext check = Catalog();
        ProvisioningRequestRow row = await check.ProvisioningRequests.SingleAsync(r => r.Id == request, Ct);
        row.Status.ShouldBe(ProvisioningRequestStatus.Failed);
        row.Result.ShouldNotBeNull().ShouldContain("--init");
    }

    [Fact]
    public async Task AFailedRequest_IsMarkedFailedWithTheReason()
    {
        Guid request = Guid.CreateVersion7();
        await using (PlatformCatalogDbContext catalog = Catalog())
        {
            catalog.ProvisioningRequests.Add(Request(request, PeopleOsApiFactory.CustomerId, ProvisioningRequestKind.ResendAdministratorInvitation, "nobody@testco.example"));
            await catalog.SaveChangesAsync(Ct);
        }

        await RunSyncAsync();

        await using PlatformCatalogDbContext check = Catalog();
        ProvisioningRequestRow row = await check.ProvisioningRequests.SingleAsync(r => r.Id == request, Ct);
        row.Status.ShouldBe(ProvisioningRequestStatus.Failed);
        row.Result.ShouldNotBeNullOrWhiteSpace();
    }

    [Fact]
    public async Task JobHealth_IsReportedUnderTheCustomer()
    {
        await factory.RunAsWorkerAsync(services => ActivatorUtilities.CreateInstance<JobHealthReporter>(services, new NoJobs()).RunAsync());

        await using PlatformCatalogDbContext check = Catalog();
        (await check.JobHealth.AnyAsync(row => row.CustomerId == PeopleOsApiFactory.CustomerId, Ct)).ShouldBeTrue();
    }

    private PlatformCatalogDbContext Catalog() => new(
        new DbContextOptionsBuilder<PlatformCatalogDbContext>().UseSqlServer(factory.PlatformConnectionString).Options);

    private Task RunSyncAsync() => factory.RunAsWorkerAsync(services =>
        ActivatorUtilities.CreateInstance<PlatformSyncJob>(services, new NoJobs()).RunAsync());

    private static ProvisioningRequestRow Request(Guid id, Guid customerId, ProvisioningRequestKind kind, string email) => new()
    {
        Id = id,
        CustomerId = customerId,
        Kind = kind,
        Email = email,
        Status = ProvisioningRequestStatus.Pending,
        RequestedDate = DateTime.UtcNow,
        RequestedBy = "Integration test",
    };

    /// <summary>The tests' worker has no job server; nothing here retries jobs.</summary>
    private sealed class NoJobs : IJobMonitor
    {
        public IReadOnlyList<JobServerInfo> Servers() => [];

        public IReadOnlyList<RecurringJobInfo> RecurringJobs() => [];

        public IReadOnlyList<FailedJobInfo> FailedJobs(int count = 50) => [];

        public JobCounts Counts() => new(0, 0, 0, 0, 0);

        public bool Retry(string jobId) => false;
    }
}
