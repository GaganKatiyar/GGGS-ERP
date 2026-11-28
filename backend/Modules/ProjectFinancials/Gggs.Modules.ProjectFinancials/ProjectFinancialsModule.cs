using Gggs.BuildingBlocks.Messaging;
using Gggs.BuildingBlocks.Security;
using Gggs.BuildingBlocks.Web;
using Gggs.BuildingBlocks.Web.Modules;
using Gggs.Modules.Insight.Contracts;
using Gggs.Modules.ProjectFinancials.Application;
using Gggs.Modules.ProjectFinancials.Domain;
using Gggs.Modules.Workflow.Contracts;

namespace Gggs.Modules.ProjectFinancials;

/// <summary>Project financials (spec §74-77, §125).</summary>
public sealed class ProjectFinancialsModule : IModule
{
    public string Name => "project-financials";

    public void AddServices(IServiceCollection services, ModuleContext context)
    {
        services.AddScoped<FinanceService>();
        services.AddScoped<Gggs.Modules.ProjectFinancials.Contracts.IProjectFinanceSetup, ProjectFinanceSetup>();
        services.AddScoped<BillingService>();
        services.AddScoped<BillingRequestService>();
        services.AddScoped<InvoiceCollectionService>();
        services.AddScoped<BillingFileService>();
        services.AddScoped<DeliveryDashboardService>();
        services.AddWorkflowSubject(FinanceService.InvoiceSubject);
        services.AddScoped<IMetricSource, FinanceMetrics>();
    }

    public void AddBackgroundServices(IServiceCollection services, ModuleContext context)
    {
        services.AddScoped<FinanceSnapshotSweep>();
        services.AddScoped<FinanceSnapshotJob>();
        services.AddHostedService<FinanceJobRegistration>();
        services.AddGggsEventConsumer<WorkflowApprovedIntegrationEvent, SendInvoiceOnApproval>();
        services.AddGggsEventConsumer<WorkflowRejectedIntegrationEvent, ReturnInvoiceOnRejection>();
        services.AddGggsEventConsumer<WorkflowSentBackIntegrationEvent, ReturnInvoiceOnSendBack>();
    }

    public void MapEndpoints(IEndpointRouteBuilder endpoints)
    {
        RouteGroupBuilder group = endpoints.MapGroup("/api/v1/project-financials").WithTags("Project financials");

        group.MapGet("/", async (FinanceService finance, CancellationToken ct) => TypedResults.Ok(await finance.PortfolioAsync(ct)))
            .WithName("PortfolioFinancials").RequirePermission(Permissions.Project.FinancialsView);
        group.MapGet("/{projectId:guid}", async (Guid projectId, FinanceService finance, CancellationToken ct) => TypedResults.Ok(await finance.ProjectAsync(projectId, ct)))
            .WithName("ProjectFinancials").RequirePermission(Permissions.Project.FinancialsView);
        group.MapPut("/{projectId:guid}/budget", async (Guid projectId, BudgetBody body, FinanceService finance, CancellationToken ct) => TypedResults.Ok(await finance.SaveBudgetAsync(projectId, body, ct)))
            .WithName("SaveProjectBudget").RequirePermission(Permissions.Project.FinancialsManage);
        group.MapPut("/{projectId:guid}/profile", async (Guid projectId, ProfileBody body, FinanceService finance, CancellationToken ct) => TypedResults.Ok(await finance.SaveProfileAsync(projectId, body, ct)))
            .WithName("SaveProjectFinanceProfile").RequirePermission(Permissions.Project.FinancialsManage);

        group.MapPost("/{projectId:guid}/rates", async (Guid projectId, RateBody body, FinanceService finance, CancellationToken ct) => TypedResults.Ok(await finance.SaveRateAsync(projectId, null, body, ct)))
            .WithName("AddProjectRate").RequirePermission(Permissions.Project.FinancialsManage);
        group.MapPut("/{projectId:guid}/rates/{rateId:guid}", async (Guid projectId, Guid rateId, RateBody body, FinanceService finance, CancellationToken ct) => TypedResults.Ok(await finance.SaveRateAsync(projectId, rateId, body, ct)))
            .WithName("UpdateProjectRate").RequirePermission(Permissions.Project.FinancialsManage);
        group.MapDelete("/{projectId:guid}/rates/{rateId:guid}", async (Guid projectId, Guid rateId, FinanceService finance, CancellationToken ct) =>
            {
                await finance.DeleteRateAsync(projectId, rateId, ct);
                return TypedResults.NoContent();
            })
            .WithName("DeleteProjectRate").RequirePermission(Permissions.Project.FinancialsManage);

        group.MapPost("/{projectId:guid}/costs", async (Guid projectId, CostDetails body, FinanceService finance, CancellationToken ct) => TypedResults.Ok(await finance.SaveCostAsync(projectId, null, body, ct)))
            .WithName("AddProjectCost").RequirePermission(Permissions.Project.FinancialsManage);
        group.MapPut("/{projectId:guid}/costs/{costId:guid}", async (Guid projectId, Guid costId, CostDetails body, FinanceService finance, CancellationToken ct) => TypedResults.Ok(await finance.SaveCostAsync(projectId, costId, body, ct)))
            .WithName("UpdateProjectCost").RequirePermission(Permissions.Project.FinancialsManage);
        group.MapDelete("/{projectId:guid}/costs/{costId:guid}", async (Guid projectId, Guid costId, FinanceService finance, CancellationToken ct) =>
            {
                await finance.DeleteCostAsync(projectId, costId, ct);
                return TypedResults.NoContent();
            })
            .WithName("DeleteProjectCost").RequirePermission(Permissions.Project.FinancialsManage);

        group.MapGet("/portfolio/dashboard", async (FinanceService finance, CancellationToken ct) => TypedResults.Ok(await finance.PortfolioDashboardAsync(ct)))
            .WithName("PortfolioDashboard").RequirePermission(Permissions.Project.FinancialsView);
        group.MapGet("/{projectId:guid}/outcome-units", async (Guid projectId, FinanceService finance, CancellationToken ct) => TypedResults.Ok(await finance.OutcomeUnitsAsync(projectId, ct)))
            .WithName("ProjectOutcomeUnits").RequirePermission(Permissions.Project.FinancialsView);
        group.MapPost("/{projectId:guid}/outcome-units", async (Guid projectId, OutcomeUnitsBody body, FinanceService finance, CancellationToken ct) => TypedResults.Ok(await finance.AcceptOutcomeUnitsAsync(projectId, body, ct)))
            .WithName("AcceptOutcomeUnits").RequirePermission(Permissions.Project.FinancialsManage);
        group.MapDelete("/{projectId:guid}/outcome-units/{unitsId:guid}", async (Guid projectId, Guid unitsId, FinanceService finance, CancellationToken ct) => TypedResults.Ok(await finance.RemoveOutcomeUnitsAsync(projectId, unitsId, ct)))
            .WithName("RemoveOutcomeUnits").RequirePermission(Permissions.Project.FinancialsManage);
        group.MapGet("/billing/run", async (DateOnly month, BillingService billing, CancellationToken ct) => TypedResults.Ok(await billing.RunAsync(month, ct)))
            .WithName("BillingRun").RequirePermission(Permissions.Project.FinancialsView);
        group.MapGet("/billing/export", async ([AsParameters] ExportQuery query, BillingService billing, CancellationToken ct) =>
            {
                ExportFile file = await billing.ExportAsync(query, ct);
                return Results.File(file.Content, file.ContentType, file.FileName);
            })
            .WithName("ExportInvoices").RequirePermission(Permissions.Project.FinancialsView);
        group.MapGet("/{projectId:guid}/billing/preview", async (Guid projectId, DateOnly from, DateOnly to, BillingService billing, CancellationToken ct) =>
                TypedResults.Ok(await billing.PreviewAsync(projectId, from, to, ct)))
            .WithName("PreviewProjectBilling").RequirePermission(Permissions.Project.FinancialsView);
        group.MapPost("/{projectId:guid}/invoices/prepare", async (Guid projectId, PrepareInvoiceBody body, BillingService billing, CancellationToken ct) =>
                TypedResults.Ok(await billing.PrepareAsync(projectId, body, ct)))
            .WithName("PrepareProjectInvoice").RequirePermission(Permissions.Project.FinancialsManage);
        group.MapDelete("/{projectId:guid}/invoices/{invoiceId:guid}/lines/{lineId:guid}", async (Guid projectId, Guid invoiceId, Guid lineId, BillingService billing, CancellationToken ct) =>
                TypedResults.Ok(await billing.RemoveLineAsync(projectId, invoiceId, lineId, ct)))
            .WithName("RemoveProjectInvoiceLine").RequirePermission(Permissions.Project.FinancialsManage);
        group.MapPost("/{projectId:guid}/invoices/{invoiceId:guid}/credit", async (Guid projectId, Guid invoiceId, CreditBody body, BillingService billing, CancellationToken ct) =>
                TypedResults.Ok(await billing.CreditAsync(projectId, invoiceId, body, ct)))
            .WithName("CreditProjectInvoice").RequirePermission(Permissions.Project.FinancialsManage);
        group.MapGet("/{projectId:guid}/credit-notes", async (Guid projectId, BillingService billing, CancellationToken ct) =>
                TypedResults.Ok(await billing.CreditNotesAsync(projectId, ct)))
            .WithName("ProjectCreditNotes").RequirePermission(Permissions.Project.FinancialsView);
        group.MapPost("/{projectId:guid}/invoices", async (Guid projectId, InvoiceBody body, FinanceService finance, CancellationToken ct) => TypedResults.Ok(await finance.SaveInvoiceAsync(projectId, null, body, ct)))
            .WithName("RaiseProjectInvoice").RequirePermission(Permissions.Project.FinancialsManage);
        group.MapPut("/{projectId:guid}/invoices/{invoiceId:guid}", async (Guid projectId, Guid invoiceId, InvoiceBody body, FinanceService finance, CancellationToken ct) =>
                TypedResults.Ok(await finance.SaveInvoiceAsync(projectId, invoiceId, body, ct)))
            .WithName("UpdateProjectInvoice").RequirePermission(Permissions.Project.FinancialsManage);
        group.MapPost("/{projectId:guid}/invoices/{invoiceId:guid}/send", async (Guid projectId, Guid invoiceId, FinanceService finance, CancellationToken ct) =>
                TypedResults.Ok(await finance.SendInvoiceAsync(projectId, invoiceId, ct)))
            .WithName("SendProjectInvoice").RequirePermission(Permissions.Project.FinancialsManage);
        group.MapPost("/{projectId:guid}/invoices/{invoiceId:guid}/paid", async (Guid projectId, Guid invoiceId, PaidOnBody body, FinanceService finance, CancellationToken ct) =>
                TypedResults.Ok(await finance.InvoicePaidAsync(projectId, invoiceId, body.PaidOn, ct)))
            .WithName("ProjectInvoicePaid").RequirePermission(Permissions.Project.FinancialsManage);
        group.MapPost("/{projectId:guid}/invoices/{invoiceId:guid}/cancel", async (Guid projectId, Guid invoiceId, FinanceService finance, CancellationToken ct) =>
                TypedResults.Ok(await finance.CancelInvoiceAsync(projectId, invoiceId, ct)))
            .WithName("CancelProjectInvoice").RequirePermission(Permissions.Project.FinancialsManage);

        MapBillingRequests(endpoints.MapGroup("/api/v1/billing").WithTags("Billing"));
    }

    /// <summary>Billing from the plan: raise (project manager), approve (billing approver), invoice and send (accounts).</summary>
    private static void MapBillingRequests(RouteGroupBuilder group)
    {
        group.MapGet("/triggers", async (Guid? projectId, BillingRequestService billing, CancellationToken ct) => TypedResults.Ok(await billing.TriggersAsync(projectId, ct)))
            .WithName("BillingTriggers").RequirePermission(Permissions.Project.BillingRaise, Permissions.Project.FinancialsView, Permissions.Project.MilestoneView);
        group.MapGet("/draft", async (Guid projectId, Guid milestoneId, BillingRequestService billing, CancellationToken ct) => TypedResults.Ok(await billing.DraftAsync(projectId, milestoneId, ct)))
            .WithName("BillingDraft").RequirePermission(Permissions.Project.BillingRaise, Permissions.Project.FinancialsView, Permissions.Project.BillingApprove);
        group.MapPost("/requests", async (RaiseBillingBody body, BillingRequestService billing, CancellationToken ct) => TypedResults.Ok(await billing.RaiseAsync(body, ct)))
            .WithName("RaiseBilling").RequirePermission(Permissions.Project.BillingRaise);
        group.MapGet("/requests", async (string? view, BillingRequestService billing, CancellationToken ct) => TypedResults.Ok(await billing.ListAsync(view, ct)))
            .WithName("BillingRequests").RequirePermission(Permissions.Project.BillingApprove, Permissions.Project.FinancialsView);
        group.MapGet("/requests/{id:guid}", async (Guid id, BillingRequestService billing, CancellationToken ct) => TypedResults.Ok(await billing.GetAsync(id, ct)))
            .WithName("BillingRequest").RequirePermission(Permissions.Project.BillingApprove, Permissions.Project.BillingRaise, Permissions.Project.FinancialsView);
        group.MapPost("/requests/{id:guid}/approve", async (Guid id, BillingDecisionBody body, BillingRequestService billing, CancellationToken ct) => TypedResults.Ok(await billing.ApproveAsync(id, body, ct)))
            .WithName("ApproveBilling").RequirePermission(Permissions.Project.BillingApprove);
        group.MapPost("/requests/{id:guid}/return", async (Guid id, BillingDecisionBody body, BillingRequestService billing, CancellationToken ct) => TypedResults.Ok(await billing.ReturnAsync(id, body, ct)))
            .WithName("ReturnBilling").RequirePermission(Permissions.Project.BillingApprove);
        group.MapPost("/requests/{id:guid}/reject", async (Guid id, BillingDecisionBody body, BillingRequestService billing, CancellationToken ct) => TypedResults.Ok(await billing.RejectAsync(id, body, ct)))
            .WithName("RejectBilling").RequirePermission(Permissions.Project.BillingApprove);
        group.MapPost("/requests/{id:guid}/invoice", async (Guid id, CreateInvoiceBody body, BillingRequestService billing, CancellationToken ct) => TypedResults.Ok(await billing.CreateInvoiceAsync(id, body, ct)))
            .WithName("InvoiceBilling").RequirePermission(Permissions.Project.FinancialsManage);
        group.MapGet("/invoices", async (BillingRequestService billing, CancellationToken ct) => TypedResults.Ok(await billing.InvoicesAsync(ct)))
            .WithName("BillingInvoices").RequirePermission(Permissions.Project.FinancialsView);
        group.MapGet("/invoices/{invoiceId:guid}", async (Guid invoiceId, BillingRequestService billing, CancellationToken ct) => TypedResults.Ok(await billing.DocumentAsync(invoiceId, ct)))
            .WithName("BillingInvoiceDocument").RequirePermission(Permissions.Project.FinancialsView);
        group.MapPut("/invoices/{invoiceId:guid}/draft", async (Guid invoiceId, InvoiceDraftBody body, BillingRequestService billing, CancellationToken ct) => TypedResults.Ok(await billing.SaveDraftAsync(invoiceId, body, ct)))
            .WithName("SaveInvoiceDraft").RequirePermission(Permissions.Project.FinancialsManage);
        group.MapPost("/invoices/{invoiceId:guid}/issue", async (Guid invoiceId, BillingRequestService billing, CancellationToken ct) => TypedResults.Ok(await billing.IssueAsync(invoiceId, ct)))
            .WithName("IssueInvoice").RequirePermission(Permissions.Project.FinancialsManage);
        group.MapGet("/invoices/{invoiceId:guid}/collection", async (Guid invoiceId, InvoiceCollectionService collection, CancellationToken ct) => TypedResults.Ok(await collection.CollectionAsync(invoiceId, ct)))
            .WithName("InvoiceCollection").RequirePermission(Permissions.Project.FinancialsView);
        group.MapPost("/invoices/{invoiceId:guid}/payments", async (Guid invoiceId, PaymentBody body, InvoiceCollectionService collection, CancellationToken ct) => TypedResults.Ok(await collection.RecordPaymentAsync(invoiceId, body, ct)))
            .WithName("RecordInvoicePayment").RequirePermission(Permissions.Project.FinancialsManage);
        group.MapPost("/invoices/{invoiceId:guid}/write-off", async (Guid invoiceId, WriteOffBody body, InvoiceCollectionService collection, CancellationToken ct) => TypedResults.Ok(await collection.WriteOffAsync(invoiceId, body, ct)))
            .WithName("WriteOffInvoice").RequirePermission(Permissions.Project.FinancialsManage);
        group.MapPost("/invoices/{invoiceId:guid}/dispute", async (Guid invoiceId, DisputeBody body, InvoiceCollectionService collection, CancellationToken ct) => TypedResults.Ok(await collection.RaiseDisputeAsync(invoiceId, body, ct)))
            .WithName("DisputeInvoice").RequirePermission(Permissions.Project.FinancialsManage);
        group.MapPost("/invoices/{invoiceId:guid}/dispute/resolve", async (Guid invoiceId, ResolveDisputeBody body, InvoiceCollectionService collection, CancellationToken ct) => TypedResults.Ok(await collection.ResolveDisputeAsync(invoiceId, body, ct)))
            .WithName("ResolveInvoiceDispute").RequirePermission(Permissions.Project.FinancialsManage);
        group.MapPost("/invoices/{invoiceId:guid}/send", async (Guid invoiceId, SendInvoiceBody body, BillingRequestService billing, CancellationToken ct) => TypedResults.Ok(await billing.SendAsync(invoiceId, body, ct)))
            .WithName("SendBillingInvoice").RequirePermission(Permissions.Project.FinancialsManage);

        // Support documents for a billing milestone: the customer-approved timesheet.
        group.MapGet("/projects/{projectId:guid}/milestones/{milestoneId:guid}/files", async (Guid projectId, Guid milestoneId, BillingFileService files, CancellationToken ct) =>
                TypedResults.Ok(await files.ListAsync(projectId, milestoneId, ct)))
            .WithName("BillingFiles").RequirePermission(Permissions.Project.BillingRaise, Permissions.Project.FinancialsView, Permissions.Project.BillingApprove);
        group.MapPost("/projects/{projectId:guid}/milestones/{milestoneId:guid}/files", async (Guid projectId, Guid milestoneId, IFormFile file, BillingFileService files, CancellationToken ct) =>
                TypedResults.Ok(await files.AttachAsync(projectId, milestoneId, new IncomingBillingFile(file.FileName, file.Length, file.OpenReadStream), ct)))
            .WithName("AttachBillingFile").RequirePermission(Permissions.Project.BillingRaise, Permissions.Project.FinancialsManage)
            .DisableAntiforgery(); // Guarded by the X-CSRF header check (BrowserRequestGuard), as every cookie write is.
        group.MapDelete("/projects/{projectId:guid}/milestones/{milestoneId:guid}/files/{fileId:guid}", async (Guid projectId, Guid milestoneId, Guid fileId, BillingFileService files, CancellationToken ct) =>
            {
                await files.RemoveAsync(projectId, milestoneId, fileId, ct);
                return TypedResults.NoContent();
            })
            .WithName("RemoveBillingFile").RequirePermission(Permissions.Project.BillingRaise, Permissions.Project.FinancialsManage);
        group.MapGet("/projects/{projectId:guid}/milestones/{milestoneId:guid}/files/{fileId:guid}/content", async (Guid projectId, Guid milestoneId, Guid fileId, BillingFileService files, CancellationToken ct) =>
            {
                BillingFileContent file = await files.OpenAsync(projectId, milestoneId, fileId, ct);
                return TypedResults.File(file.Content, file.ContentType, file.FileName);
            })
            .WithName("OpenBillingFile").RequirePermission(Permissions.Project.BillingRaise, Permissions.Project.FinancialsView, Permissions.Project.BillingApprove);

        group.MapGet("/delivery-dashboard", async (DeliveryDashboardService dashboard, CancellationToken ct) => TypedResults.Ok(await dashboard.GetAsync(ct)))
            .WithName("DeliveryDashboard").RequirePermission(Permissions.Project.FinancialsView);
    }
}
