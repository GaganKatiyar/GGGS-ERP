using Gggs.BuildingBlocks.Jobs;
using Gggs.BuildingBlocks.Messaging;
using Gggs.BuildingBlocks.Security;
using Gggs.BuildingBlocks.Web;
using Gggs.BuildingBlocks.Web.Modules;
using Gggs.Modules.Ai.Contracts;
using Gggs.Modules.Helpdesk.Application;
using Gggs.Modules.Insight.Contracts;
using Gggs.Modules.Platform.Contracts;
using Hangfire;

namespace Gggs.Modules.Helpdesk;

/// <summary>The employee helpdesk and knowledge base (spec: helpdesk).</summary>
public sealed class HelpdeskModule : IModule
{
    public string Name => "helpdesk";

    public void AddServices(IServiceCollection services, ModuleContext context)
    {
        services.AddScoped<IAiTool, SearchHelpArticlesTool>();
        services.AddScoped<IAiTool, RaiseTicketTool>();
        services.AddScoped<IMetricSource, HelpdeskMetrics>();
        services.AddScoped<ISearchSource, KnowledgeSearch>();
        services.AddScoped<HelpdeskService>();
        services.AddScoped<HelpdeskSetupService>();
        services.AddScoped<HelpdeskSeeder>();
    }

    public void AddBackgroundServices(IServiceCollection services, ModuleContext context)
    {
        services.AddGggsEventConsumer<TenantProvisionedIntegrationEvent, SeedHelpdeskOnTenantProvisioned>();
        services.AddScoped<HelpdeskSweep>();
        services.AddScoped<HelpdeskSweepJob>();
        services.AddHostedService<HelpdeskJobRegistration>();
    }

    public void MapEndpoints(IEndpointRouteBuilder endpoints)
    {
        RouteGroupBuilder group = endpoints.MapGroup("/api/v1/helpdesk").WithTags("Helpdesk");

        group.MapGet("/dashboard", async (HelpdeskService service, CancellationToken ct) => TypedResults.Ok(await service.DashboardAsync(ct)))
            .WithName("HelpdeskDashboard").RequirePermission(Permissions.Helpdesk.TicketView);
        group.MapGet("/categories", async (HelpdeskSetupService service, CancellationToken ct) => TypedResults.Ok(await service.CategoriesAsync(ct)))
            .WithName("ListHelpdeskCategories").RequirePermission(Permissions.Helpdesk.TicketView, Permissions.Self.TicketCreate, Permissions.Helpdesk.CategoryManage);
        group.MapPost("/categories", async (CategoryBody body, HelpdeskSetupService service, CancellationToken ct) => TypedResults.Ok(await service.SaveCategoryAsync(null, body, ct)))
            .WithName("CreateHelpdeskCategory").RequirePermission(Permissions.Helpdesk.CategoryManage);
        group.MapPut("/categories/{id:guid}", async (Guid id, CategoryBody body, HelpdeskSetupService service, CancellationToken ct) => TypedResults.Ok(await service.SaveCategoryAsync(id, body, ct)))
            .WithName("UpdateHelpdeskCategory").RequirePermission(Permissions.Helpdesk.CategoryManage);
        group.MapPost("/categories/{id:guid}/request-types", async (Guid id, RequestTypeBody body, HelpdeskSetupService service, CancellationToken ct) => TypedResults.Ok(await service.SaveRequestTypeAsync(id, null, body, ct)))
            .WithName("CreateHelpdeskRequestType").RequirePermission(Permissions.Helpdesk.CategoryManage);
        group.MapPut("/categories/{id:guid}/request-types/{typeId:guid}", async (Guid id, Guid typeId, RequestTypeBody body, HelpdeskSetupService service, CancellationToken ct) => TypedResults.Ok(await service.SaveRequestTypeAsync(id, typeId, body, ct)))
            .WithName("UpdateHelpdeskRequestType").RequirePermission(Permissions.Helpdesk.CategoryManage);
        group.MapGet("/teams", async (HelpdeskSetupService service, CancellationToken ct) => TypedResults.Ok(await service.TeamsAsync(ct)))
            .WithName("ListHelpdeskTeams").RequirePermission(Permissions.Helpdesk.TicketView, Permissions.Helpdesk.CategoryManage);
        group.MapPost("/teams", async (TeamBody body, HelpdeskSetupService service, CancellationToken ct) => TypedResults.Ok(await service.SaveTeamAsync(null, body, ct)))
            .WithName("CreateHelpdeskTeam").RequirePermission(Permissions.Helpdesk.CategoryManage);
        group.MapPut("/teams/{id:guid}", async (Guid id, TeamBody body, HelpdeskSetupService service, CancellationToken ct) => TypedResults.Ok(await service.SaveTeamAsync(id, body, ct)))
            .WithName("UpdateHelpdeskTeam").RequirePermission(Permissions.Helpdesk.CategoryManage);

        string[] ticketAccess = [Permissions.Helpdesk.TicketView, Permissions.Self.TicketCreate];
        group.MapGet("/tickets", async ([AsParameters] TicketQuery query, HelpdeskService service, CancellationToken ct) => TypedResults.Ok(await service.TicketsAsync(query, ct)))
            .WithName("ListTickets").RequirePermission(Permissions.Helpdesk.TicketView);
        group.MapGet("/tickets/{id:guid}", async (Guid id, HelpdeskService service, CancellationToken ct) => TypedResults.Ok(await service.TicketAsync(id, ct)))
            .WithName("GetTicket").RequirePermission(ticketAccess);
        group.MapPost("/tickets/{id:guid}/comments", async (Guid id, CommentBody body, HelpdeskService service, CancellationToken ct) => TypedResults.Ok(await service.CommentAsync(id, body, ct)))
            .WithName("CommentOnTicket").RequirePermission(ticketAccess);
        group.MapPost("/tickets/{id:guid}/cc", async (Guid id, CcBody body, HelpdeskService service, CancellationToken ct) => TypedResults.Ok(await service.SetCcAsync(id, body.EmployeeIds ?? [], ct)))
            .WithName("SetTicketCc").RequirePermission(ticketAccess);
        group.MapPost("/tickets/{id:guid}/attachments", async (Guid id, IFormFile file, HelpdeskService service, CancellationToken ct) =>
            {
                ArgumentNullException.ThrowIfNull(file);
                return TypedResults.Ok(await service.AttachAsync(id, new IncomingTicketFile(file.FileName, file.Length, file.OpenReadStream), ct));
            })
            .WithName("AttachToTicket").RequirePermission(ticketAccess)
            .DisableAntiforgery(); // Guarded by the X-CSRF header check (BrowserRequestGuard), as every cookie write is.
        group.MapGet("/tickets/{id:guid}/attachments/{attachmentId:guid}/content", async (Guid id, Guid attachmentId, HelpdeskService service, CancellationToken ct) =>
            {
                AttachmentContent content = await service.OpenAttachmentAsync(id, attachmentId, ct);
                return TypedResults.File(content.Content, content.ContentType, content.FileName);
            })
            .WithName("OpenTicketAttachment").RequirePermission(ticketAccess);
        group.MapPost("/tickets/{id:guid}/assign", async (Guid id, AssignBody body, HelpdeskService service, CancellationToken ct) => TypedResults.Ok(await service.AssignAsync(id, body, ct)))
            .WithName("AssignTicket").RequirePermission(Permissions.Helpdesk.TicketView);
        group.MapPost("/tickets/{id:guid}/status", async (Guid id, StatusBody body, HelpdeskService service, CancellationToken ct) => TypedResults.Ok(await service.ChangeStatusAsync(id, body, ct)))
            .WithName("ChangeTicketStatus").RequirePermission(Permissions.Helpdesk.TicketView);
        group.MapPost("/tickets/{id:guid}/recategorise", async (Guid id, RecategoriseBody body, HelpdeskService service, CancellationToken ct) => TypedResults.Ok(await service.RecategoriseAsync(id, body, ct)))
            .WithName("RecategoriseTicket").RequirePermission(Permissions.Helpdesk.TicketManage);

        string[] knowledgeAccess = [Permissions.Self.TicketCreate, Permissions.Helpdesk.TicketView, Permissions.Helpdesk.KnowledgeManage];
        group.MapGet("/knowledge", async (string? search, Guid? categoryId, HelpdeskService service, CancellationToken ct) => TypedResults.Ok(await service.ArticlesAsync(search, categoryId, ct)))
            .WithName("SearchKnowledge").RequirePermission(knowledgeAccess);
        group.MapGet("/knowledge/{id:guid}", async (Guid id, HelpdeskService service, CancellationToken ct) => TypedResults.Ok(await service.ArticleAsync(id, ct)))
            .WithName("GetKnowledgeArticle").RequirePermission(knowledgeAccess);
        group.MapPost("/knowledge/{id:guid}/vote", async (Guid id, VoteBody body, HelpdeskService service, CancellationToken ct) => TypedResults.Ok(await service.VoteAsync(id, body.Helpful, ct)))
            .WithName("VoteKnowledgeArticle").RequirePermission(knowledgeAccess);
        group.MapPost("/knowledge", async (ArticleBody body, HelpdeskService service, CancellationToken ct) => TypedResults.Ok(await service.SaveArticleAsync(null, body, ct)))
            .WithName("CreateKnowledgeArticle").RequirePermission(Permissions.Helpdesk.KnowledgeManage);
        group.MapPut("/knowledge/{id:guid}", async (Guid id, ArticleBody body, HelpdeskService service, CancellationToken ct) => TypedResults.Ok(await service.SaveArticleAsync(id, body, ct)))
            .WithName("UpdateKnowledgeArticle").RequirePermission(Permissions.Helpdesk.KnowledgeManage);

        RouteGroupBuilder me = endpoints.MapGroup("/api/v1/me/tickets").WithTags("Helpdesk");
        me.MapGet("/", async (HelpdeskService service, CancellationToken ct) => TypedResults.Ok(await service.MyTicketsAsync(ct)))
            .WithName("MyTickets").RequirePermission(Permissions.Self.TicketCreate);
        me.MapPost("/", async (RaiseBody body, HelpdeskService service, CancellationToken ct) => TypedResults.Ok(await service.RaiseAsync(body, ct)))
            .WithName("RaiseTicket").RequirePermission(Permissions.Self.TicketCreate);
        me.MapGet("/people", async (string? search, HelpdeskService service, CancellationToken ct) => TypedResults.Ok(await service.PeopleAsync(search, ct)))
            .WithName("TicketPeopleSearch").RequirePermission(Permissions.Self.TicketCreate, Permissions.Helpdesk.TicketView, Permissions.Helpdesk.CategoryManage);
        me.MapGet("/raise-context", async (Guid? forEmployeeId, HelpdeskService service, CancellationToken ct) => TypedResults.Ok(await service.RaiseContextAsync(forEmployeeId, ct)))
            .WithName("TicketRaiseContext").RequirePermission(Permissions.Self.TicketCreate);
        me.MapGet("/approvals", async (HelpdeskService service, CancellationToken ct) => TypedResults.Ok(await service.ApprovalsAsync(ct)))
            .WithName("TicketsToApprove").RequirePermission(Permissions.Self.TicketCreate);
        me.MapPost("/{id:guid}/approve", async (Guid id, DecisionBody body, HelpdeskService service, CancellationToken ct) => TypedResults.Ok(await service.ApproveAsync(id, body.Note, ct)))
            .WithName("ApproveTicket").RequirePermission(Permissions.Self.TicketCreate);
        me.MapPost("/{id:guid}/reject", async (Guid id, DecisionBody body, HelpdeskService service, CancellationToken ct) => TypedResults.Ok(await service.RejectAsync(id, body.Note, ct)))
            .WithName("RejectTicket").RequirePermission(Permissions.Self.TicketCreate);
        me.MapPost("/{id:guid}/reopen", async (Guid id, ReopenBody body, HelpdeskService service, CancellationToken ct) => TypedResults.Ok(await service.ReopenAsync(id, body.Reason, ct)))
            .WithName("ReopenTicket").RequirePermission(Permissions.Self.TicketCreate);
        me.MapPost("/{id:guid}/close", async (Guid id, HelpdeskService service, CancellationToken ct) => TypedResults.Ok(await service.CloseAsync(id, ct)))
            .WithName("CloseTicket").RequirePermission(Permissions.Self.TicketCreate);
        me.MapPost("/{id:guid}/cancel", async (Guid id, HelpdeskService service, CancellationToken ct) => TypedResults.Ok(await service.CancelAsync(id, ct)))
            .WithName("CancelTicket").RequirePermission(Permissions.Self.TicketCreate);
        me.MapPost("/{id:guid}/rate", async (Guid id, RateBody body, HelpdeskService service, CancellationToken ct) => TypedResults.Ok(await service.RateAsync(id, body, ct)))
            .WithName("RateTicket").RequirePermission(Permissions.Self.TicketCreate);
    }
}

internal sealed class SeedHelpdeskOnTenantProvisioned(HelpdeskSeeder seeder) : IIntegrationEventConsumer<TenantProvisionedIntegrationEvent>
{
    public Task HandleAsync(TenantProvisionedIntegrationEvent integrationEvent, CancellationToken cancellationToken = default)
        => seeder.SeedCurrentTenantAsync(cancellationToken);
}

/// <summary>Fans the half-hourly SLA sweep out to every tenant.</summary>
[PlatformJob("Helpdesk SLA sweep: fans out one SLA check per active tenant.")]
internal sealed class HelpdeskSweep(ITenantFanOutScheduler fanOut)
{
    public const string RecurringJobName = "helpdesk-sla-sweep";

    public Task RunAsync() => fanOut.FanOutAsync<HelpdeskSweepJob>((job, tenantId) => job.RunAsync(tenantId));
}

internal sealed class HelpdeskSweepJob(HelpdeskService helpdesk, ILogger<HelpdeskSweepJob> logger)
{
    public async Task RunAsync(Guid tenantId)
    {
        (int breached, int closed) = await helpdesk.SweepAsync(CancellationToken.None);
        if (breached + closed > 0)
        {
            logger.LogInformation("Helpdesk sweep for tenant {TenantId}: {Breached} SLA breach(es), {Closed} ticket(s) auto-closed.", tenantId, breached, closed);
        }
    }
}

internal sealed class HelpdeskJobRegistration(IRecurringJobManager recurringJobs) : IHostedService
{
    public Task StartAsync(CancellationToken cancellationToken)
    {
        recurringJobs.AddOrUpdate<HelpdeskSweep>(HelpdeskSweep.RecurringJobName, sweep => sweep.RunAsync(), "*/30 * * * *");
        return Task.CompletedTask;
    }

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}
