using System.Net;
using System.Net.Http.Json;
using Gggs.BuildingBlocks.Application;
using Gggs.BuildingBlocks.Security;
using Gggs.Data;
using Gggs.Modules.Platform.Domain.Audit;
using Gggs.Modules.Platform.Endpoints;
using Gggs.Modules.Platform.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using Shouldly;

namespace Gggs.Api.IntegrationTests;

/// <summary>
/// <c>/api/v1/audit/logs</c> over HTTP, with the real query filter and authorization pipeline in
/// place.
/// <para>
/// Rows are written directly, as <c>AuditEntryConsumer</c> writes them, rather than by driving a real
/// change through the outbox: this exercises everything downstream of the consumer, which is also
/// everything an administrator's request touches.
/// </para>
/// </summary>
[Collection(nameof(ApiCollection))]
public sealed class AuditEndpointTests(PeopleOsApiFactory factory)
{
    [Fact]
    public async Task ListingLogs_WithoutCredentials_IsRefused()
    {
        using HttpClient client = factory.CreateAnonymousClient();

        HttpResponseMessage response = await client.GetAsync(
            "/api/v1/audit/logs",
            TestContext.Current.CancellationToken);

        response.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task ListingLogs_WithoutTheAuditPermission_IsRefused()
    {
        using HttpClient client = factory.CreateClientFor(Permissions.Admin.SettingView);

        HttpResponseMessage response = await client.GetAsync(
            "/api/v1/audit/logs",
            TestContext.Current.CancellationToken);

        response.StatusCode.ShouldBe(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task ListingLogs_ReturnsTheRecordedChange()
    {
        string entityId = $"probe-{Guid.CreateVersion7():N}";
        await SeedAsync(entityId, "Created", newValuesJson: "{\"Code\":\"AUD-1\"}");

        using HttpClient client = factory.CreateClientFor(Permissions.Audit.LogView);

        PagedResult<AuditLogItem>? page = await client.GetFromJsonAsync<PagedResult<AuditLogItem>>(
            $"/api/v1/audit/logs?entityId={entityId}",
            TestContext.Current.CancellationToken);

        page.ShouldNotBeNull();
        AuditLogItem item = page.Items.ShouldHaveSingleItem();
        item.EntityId.ShouldBe(entityId);
        item.NewValuesJson.ShouldBe("{\"Code\":\"AUD-1\"}");
    }

    [Fact]
    public async Task ListingLogs_FiltersByEntityTypeAndAction()
    {
        string entityId = $"probe-{Guid.CreateVersion7():N}";
        await SeedAsync(entityId, "Created", entityType: "Company");
        await SeedAsync(entityId, "Modified", entityType: "Company");
        await SeedAsync(entityId, "Created", entityType: "Department");

        using HttpClient client = factory.CreateClientFor(Permissions.Audit.LogView);

        PagedResult<AuditLogItem>? page = await client.GetFromJsonAsync<PagedResult<AuditLogItem>>(
            $"/api/v1/audit/logs?entityId={entityId}&entityType=Company&action=Modified",
            TestContext.Current.CancellationToken);

        page.ShouldNotBeNull();
        AuditLogItem item = page.Items.ShouldHaveSingleItem();
        item.EntityType.ShouldBe("Company");
        item.Action.ShouldBe("Modified");
    }

    private async Task<Guid> SeedAsync(
        string entityId,
        string action,
        string entityType = "Company",
        string? newValuesJson = "{}")
    {
        using IServiceScope scope = factory.Services.CreateScope();
        AppDbContext db = scope.ServiceProvider.GetRequiredService<AppDbContext>();

        AuditLog auditLog = AuditLog.Record(
            Guid.CreateVersion7(),
            DateTime.UtcNow,
            userId: Guid.CreateVersion7(),
            service: "corehr",
            action: action,
            entityType: entityType,
            entityId: entityId,
            oldValuesJson: null,
            newValuesJson: newValuesJson,
            changedFieldsCsv: action == "Modified" ? "Name" : null,
            correlationId: "test-seed");

        db.Set<AuditLog>().Add(auditLog);
        await db.SaveChangesAsync(TestContext.Current.CancellationToken);

        return auditLog.Id;
    }
}
