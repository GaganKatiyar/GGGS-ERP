using System.Text;
using System.Text.Json;
using Gggs.BuildingBlocks.Domain.Exceptions;
using Gggs.BuildingBlocks.Jobs;
using Gggs.BuildingBlocks.Messaging;
using Gggs.BuildingBlocks.Security;
using Gggs.BuildingBlocks.Web;
using Gggs.BuildingBlocks.Web.Modules;
using Gggs.Modules.Crm.Application;
using Gggs.Modules.Crm.Contracts;
using Gggs.Modules.Crm.Domain;
using Gggs.Modules.Workflow.Contracts;
using Hangfire;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;

namespace Gggs.Modules.Crm;

/// <summary>CRM: prospects to won deals, presales, marketing and customer success; ends in a Sales booking.</summary>
public sealed class CrmModule : IModule
{
    private const long ImportFileLimit = 5 * 1024 * 1024;

    public string Name => "crm";

    public void AddServices(IServiceCollection services, ModuleContext context)
    {
        services.AddScoped<CrmAccess>();
        services.AddScoped<CrmReader>();
        services.AddScoped<SetupService>();
        services.AddScoped<CompanyService>();
        services.AddScoped<DealService>();
        services.AddScoped<LeadService>();
        services.AddScoped<PresalesService>();
        services.AddScoped<MarketingService>();
        services.AddScoped<SuccessService>();
        services.AddScoped<ICrmDealLinks>(provider => provider.GetRequiredService<DealService>());
        services.AddWorkflowSubject(PresalesService.EstimateSubject);
        services.AddWorkflowSubject(PresalesService.ProposalSubject);
    }

    public void AddBackgroundServices(IServiceCollection services, ModuleContext context)
    {
        services.AddGggsEventConsumer<WorkflowApprovedIntegrationEvent, DecideCrmOnApproval>();
        services.AddGggsEventConsumer<WorkflowRejectedIntegrationEvent, DecideCrmOnRejection>();
        services.AddScoped<CrmSequenceSweep>();
        services.AddScoped<CrmSequenceJob>();
        services.AddHostedService<CrmJobRegistration>();
    }

    public void MapEndpoints(IEndpointRouteBuilder endpoints)
    {
        RouteGroupBuilder crm = endpoints.MapGroup("/api/v1/crm").WithTags("CRM");
        string[] anyCrm = [Permissions.Crm.ProspectView, Permissions.Crm.LeadView, Permissions.Crm.DealView, Permissions.Crm.PresalesView, Permissions.Crm.ProposalView, Permissions.Crm.CampaignView, Permissions.Crm.SuccessView, Permissions.Crm.SettingsManage];

        // Home, options, forecast
        crm.MapGet("/options", async (SetupService service, CancellationToken ct) => TypedResults.Ok(await service.OptionsAsync(ct))).WithName("CrmOptions").RequirePermission(anyCrm);
        crm.MapGet("/home", async (DealService service, CancellationToken ct) => TypedResults.Ok(await service.HomeAsync(ct))).WithName("CrmHome").RequirePermission(Permissions.Crm.DealView);
        crm.MapGet("/forecast", async (int? year, int? quarter, DealService service, CancellationToken ct) => TypedResults.Ok(await service.ForecastAsync(year, quarter, ct)))
            .WithName("CrmForecast").RequirePermission(Permissions.Crm.DealView);
        crm.MapGet("/scoreboard", async (DealService service, CancellationToken ct) => TypedResults.Ok(await service.ScoreboardAsync(ct))).WithName("CrmScoreboard").RequirePermission(Permissions.Crm.DealView);
        crm.MapPut("/targets", async (TargetBody body, SetupService service, CancellationToken ct) =>
            {
                await service.SaveTargetAsync(body, ct);
                return TypedResults.NoContent();
            }).WithName("SaveCrmTarget").RequirePermission(Permissions.Crm.SettingsManage);

        // Companies and contacts
        crm.MapGet("/companies", async ([AsParameters] CompanyQuery query, CompanyService service, CancellationToken ct) => TypedResults.Ok(await service.ListAsync(query, ct)))
            .WithName("ListCrmCompanies").RequirePermission(Permissions.Crm.ProspectView);
        crm.MapGet("/companies/duplicates", async (CompanyService service, CancellationToken ct) => TypedResults.Ok(await service.DuplicatesAsync(ct)))
            .WithName("CrmDuplicates").RequirePermission(Permissions.Crm.ProspectManage);
        crm.MapGet("/companies/{id:guid}", async (Guid id, CompanyService service, CancellationToken ct) => TypedResults.Ok(await service.GetAsync(id, ct)))
            .WithName("GetCrmCompany").RequirePermission(Permissions.Crm.ProspectView);
        crm.MapPost("/companies", async (CompanyBody body, CompanyService service, CancellationToken ct) => TypedResults.Ok(await service.SaveAsync(null, body, ct)))
            .WithName("CreateCrmCompany").RequirePermission(Permissions.Crm.ProspectManage);
        crm.MapPut("/companies/{id:guid}", async (Guid id, CompanyBody body, CompanyService service, CancellationToken ct) => TypedResults.Ok(await service.SaveAsync(id, body, ct)))
            .WithName("UpdateCrmCompany").RequirePermission(Permissions.Crm.ProspectManage);
        crm.MapPost("/companies/{keepId:guid}/merge/{otherId:guid}", async (Guid keepId, Guid otherId, CompanyService service, CancellationToken ct) => TypedResults.Ok(await service.MergeAsync(keepId, otherId, ct)))
            .WithName("MergeCrmCompanies").RequirePermission(Permissions.Crm.ProspectManage);
        crm.MapPost("/companies/{id:guid}/contacts", async (Guid id, ContactBody body, CompanyService service, CancellationToken ct) => TypedResults.Ok(await service.SaveContactAsync(id, null, body, ct)))
            .WithName("AddCrmContact").RequirePermission(Permissions.Crm.ProspectManage, Permissions.Crm.DealManage);
        crm.MapPut("/companies/{id:guid}/contacts/{contactId:guid}", async (Guid id, Guid contactId, ContactBody body, CompanyService service, CancellationToken ct) => TypedResults.Ok(await service.SaveContactAsync(id, contactId, body, ct)))
            .WithName("UpdateCrmContact").RequirePermission(Permissions.Crm.ProspectManage, Permissions.Crm.DealManage);
        crm.MapDelete("/companies/{id:guid}/contacts/{contactId:guid}", async (Guid id, Guid contactId, CompanyService service, CancellationToken ct) =>
            {
                await service.DeleteContactAsync(id, contactId, ct);
                return TypedResults.NoContent();
            }).WithName("DeleteCrmContact").RequirePermission(Permissions.Crm.ProspectManage);
        crm.MapPost("/imports/preview", async (IFormFile file, CancellationToken ct) => TypedResults.Ok(CompanyService.Preview(await ReadCsvAsync(file, ct))))
            .WithName("PreviewCrmImport").RequirePermission(Permissions.Crm.ProspectManage)
            .DisableAntiforgery(); // Guarded by the X-CSRF header check (BrowserRequestGuard), as every cookie write is.
        crm.MapPost("/imports", async (IFormFile file, [FromForm] string mapping, [FromForm] bool apply, CompanyService service, CancellationToken ct) =>
                TypedResults.Ok(await service.ImportAsync(await ReadCsvAsync(file, ct), ParseMapping(mapping), apply, ct)))
            .WithName("RunCrmImport").RequirePermission(Permissions.Crm.ProspectManage)
            .DisableAntiforgery();
        crm.MapGet("/health", async (CompanyService service, CancellationToken ct) => TypedResults.Ok(await service.HealthAsync(ct))).WithName("CrmHealth").RequirePermission(Permissions.Crm.SuccessView);

        // Leads
        crm.MapGet("/leads", async ([AsParameters] LeadQuery query, LeadService service, CancellationToken ct) => TypedResults.Ok(await service.ListAsync(query, ct)))
            .WithName("ListCrmLeads").RequirePermission(Permissions.Crm.LeadView);
        crm.MapGet("/leads/{id:guid}", async (Guid id, LeadService service, CancellationToken ct) => TypedResults.Ok(await service.GetAsync(id, ct)))
            .WithName("GetCrmLead").RequirePermission(Permissions.Crm.LeadView);
        crm.MapPost("/leads", async (LeadBody body, LeadService service, CancellationToken ct) => TypedResults.Ok(await service.SaveAsync(null, body, ct)))
            .WithName("CreateCrmLead").RequirePermission(Permissions.Crm.LeadManage);
        crm.MapPut("/leads/{id:guid}", async (Guid id, LeadBody body, LeadService service, CancellationToken ct) => TypedResults.Ok(await service.SaveAsync(id, body, ct)))
            .WithName("UpdateCrmLead").RequirePermission(Permissions.Crm.LeadManage);
        crm.MapPost("/leads/{id:guid}/assign", async (Guid id, AssignBody body, LeadService service, CancellationToken ct) => TypedResults.Ok(await service.AssignAsync(id, body.OwnerEmployeeId, ct)))
            .WithName("AssignCrmLead").RequirePermission(Permissions.Crm.LeadManage, Permissions.Crm.LeadAssign);
        crm.MapPost("/leads/{id:guid}/status", async (Guid id, LeadStatusBody body, LeadService service, CancellationToken ct) => TypedResults.Ok(await service.StatusAsync(id, body.Status, ct)))
            .WithName("SetCrmLeadStatus").RequirePermission(Permissions.Crm.LeadManage);
        crm.MapPost("/leads/{id:guid}/signals", async (Guid id, SignalsBody body, LeadService service, CancellationToken ct) => TypedResults.Ok(await service.SignalsAsync(id, body.Signals, ct)))
            .WithName("SetCrmLeadSignals").RequirePermission(Permissions.Crm.LeadManage);
        crm.MapPost("/leads/{id:guid}/disqualify", async (Guid id, ReasonBody body, LeadService service, CancellationToken ct) => TypedResults.Ok(await service.DisqualifyAsync(id, body.Reason, ct)))
            .WithName("DisqualifyCrmLead").RequirePermission(Permissions.Crm.LeadManage, Permissions.Crm.LeadAssign);
        crm.MapPost("/leads/{id:guid}/qualify", async (Guid id, DealBody body, LeadService service, CancellationToken ct) => TypedResults.Ok(await service.QualifyAsync(id, body, ct)))
            .WithName("QualifyCrmLead").RequirePermission(Permissions.Crm.LeadManage);
        crm.MapPost("/leads/{id:guid}/enroll", async (Guid id, EnrollBody body, LeadService service, CancellationToken ct) => TypedResults.Ok(await service.EnrollAsync(id, body.SequenceId, ct)))
            .WithName("EnrollCrmLead").RequirePermission(Permissions.Crm.LeadManage);
        crm.MapPost("/leads/{id:guid}/replied", async (Guid id, LeadService service, CancellationToken ct) => TypedResults.Ok(await service.EndSequenceAsync(id, replied: true, ct)))
            .WithName("CrmLeadReplied").RequirePermission(Permissions.Crm.LeadManage);
        crm.MapPost("/leads/{id:guid}/stop-sequence", async (Guid id, LeadService service, CancellationToken ct) => TypedResults.Ok(await service.EndSequenceAsync(id, replied: false, ct)))
            .WithName("StopCrmLeadSequence").RequirePermission(Permissions.Crm.LeadManage);

        // Deals and activity
        crm.MapGet("/deals", async ([AsParameters] DealQuery query, DealService service, CancellationToken ct) => TypedResults.Ok(await service.ListAsync(query, ct)))
            .WithName("ListCrmDeals").RequirePermission(Permissions.Crm.DealView);
        crm.MapGet("/deals/feed", async (DealService service, CancellationToken ct) => TypedResults.Ok(await service.FeedAsync(ct))).WithName("CrmDealFeed").RequirePermission(Permissions.Crm.DealView);
        crm.MapGet("/deals/{id:guid}", async (Guid id, DealService service, CancellationToken ct) => TypedResults.Ok(await service.GetAsync(id, ct)))
            .WithName("GetCrmDeal").RequirePermission(Permissions.Crm.DealView);
        crm.MapPost("/deals", async (DealBody body, DealService service, CancellationToken ct) => TypedResults.Ok(await service.SaveAsync(null, body, ct)))
            .WithName("CreateCrmDeal").RequirePermission(Permissions.Crm.DealManage);
        crm.MapPut("/deals/{id:guid}", async (Guid id, DealBody body, DealService service, CancellationToken ct) => TypedResults.Ok(await service.SaveAsync(id, body, ct)))
            .WithName("UpdateCrmDeal").RequirePermission(Permissions.Crm.DealManage);
        crm.MapPost("/deals/{id:guid}/stage", async (Guid id, StageMoveBody body, DealService service, CancellationToken ct) => TypedResults.Ok(await service.MoveAsync(id, body.StageId, ct)))
            .WithName("MoveCrmDeal").RequirePermission(Permissions.Crm.DealManage);
        crm.MapPost("/deals/{id:guid}/win", async (Guid id, DealService service, CancellationToken ct) => TypedResults.Ok(await service.WinAsync(id, ct)))
            .WithName("WinCrmDeal").RequirePermission(Permissions.Crm.DealManage);
        crm.MapPost("/deals/{id:guid}/lose", async (Guid id, LoseBody body, DealService service, CancellationToken ct) => TypedResults.Ok(await service.LoseAsync(id, body, ct)))
            .WithName("LoseCrmDeal").RequirePermission(Permissions.Crm.DealManage);
        crm.MapGet("/deals/{id:guid}/booking-prefill", async (Guid id, DealService service, CancellationToken ct) => TypedResults.Ok(await service.BookingPrefillAsync(id, ct)))
            .WithName("CrmBookingPrefill").RequirePermission(Permissions.Crm.DealView);
        crm.MapPost("/activities", async (ActivityBody body, DealService service, CancellationToken ct) => TypedResults.Ok(await service.LogAsync(body, ct)))
            .WithName("LogCrmActivity").RequirePermission(Permissions.Crm.DealManage, Permissions.Crm.LeadManage, Permissions.Crm.TicketManage);
        crm.MapPost("/activities/{id:guid}/done", async (Guid id, DoneBody body, DealService service, CancellationToken ct) => TypedResults.Ok(await service.CompleteAsync(id, body.Done, ct)))
            .WithName("CompleteCrmTask").RequirePermission(anyCrm);
        crm.MapGet("/tasks", async (DealService service, CancellationToken ct) => TypedResults.Ok(await service.MyTasksAsync(ct))).WithName("MyCrmTasks").RequirePermission(anyCrm);

        // Presales, estimates, proposals, handovers
        crm.MapGet("/presales", async (PresalesService service, CancellationToken ct) => TypedResults.Ok(await service.RequestsAsync(ct))).WithName("ListCrmPresales").RequirePermission(Permissions.Crm.PresalesView);
        crm.MapGet("/presales/{id:guid}", async (Guid id, PresalesService service, CancellationToken ct) => TypedResults.Ok(await service.RequestAsync(id, ct)))
            .WithName("GetCrmPresales").RequirePermission(Permissions.Crm.PresalesView);
        crm.MapPost("/presales", async (PresalesBody body, PresalesService service, CancellationToken ct) => TypedResults.Ok(await service.SaveRequestAsync(null, body, ct)))
            .WithName("CreateCrmPresales").RequirePermission(Permissions.Crm.DealManage, Permissions.Crm.PresalesManage);
        crm.MapPut("/presales/{id:guid}", async (Guid id, PresalesBody body, PresalesService service, CancellationToken ct) => TypedResults.Ok(await service.SaveRequestAsync(id, body, ct)))
            .WithName("UpdateCrmPresales").RequirePermission(Permissions.Crm.PresalesManage);
        crm.MapPost("/presales/{id:guid}/status", async (Guid id, PresalesStatusBody body, PresalesService service, CancellationToken ct) => TypedResults.Ok(await service.RequestStatusAsync(id, body.Status, ct)))
            .WithName("SetCrmPresalesStatus").RequirePermission(Permissions.Crm.PresalesManage);
        crm.MapGet("/estimates", async (PresalesService service, CancellationToken ct) => TypedResults.Ok(await service.EstimatesAsync(ct))).WithName("ListCrmEstimates").RequirePermission(Permissions.Crm.PresalesView);
        crm.MapGet("/estimates/{id:guid}", async (Guid id, PresalesService service, CancellationToken ct) => TypedResults.Ok(await service.EstimateAsync(id, ct)))
            .WithName("GetCrmEstimate").RequirePermission(Permissions.Crm.PresalesView, Permissions.Crm.ProposalView);
        crm.MapPost("/estimates", async (EstimateBody body, PresalesService service, CancellationToken ct) => TypedResults.Ok(await service.SaveEstimateAsync(null, body, ct)))
            .WithName("CreateCrmEstimate").RequirePermission(Permissions.Crm.PresalesManage);
        crm.MapPut("/estimates/{id:guid}", async (Guid id, EstimateBody body, PresalesService service, CancellationToken ct) => TypedResults.Ok(await service.SaveEstimateAsync(id, body, ct)))
            .WithName("UpdateCrmEstimate").RequirePermission(Permissions.Crm.PresalesManage);
        crm.MapPost("/estimates/{id:guid}/submit", async (Guid id, PresalesService service, CancellationToken ct) => TypedResults.Ok(await service.SubmitEstimateAsync(id, ct)))
            .WithName("SubmitCrmEstimate").RequirePermission(Permissions.Crm.PresalesManage);
        crm.MapPost("/estimates/{id:guid}/revise", async (Guid id, PresalesService service, CancellationToken ct) => TypedResults.Ok(await service.ReviseEstimateAsync(id, ct)))
            .WithName("ReviseCrmEstimate").RequirePermission(Permissions.Crm.PresalesManage);
        crm.MapGet("/proposals", async (PresalesService service, CancellationToken ct) => TypedResults.Ok(await service.ProposalsAsync(ct))).WithName("ListCrmProposals").RequirePermission(Permissions.Crm.ProposalView);
        crm.MapGet("/proposals/{id:guid}", async (Guid id, PresalesService service, CancellationToken ct) => TypedResults.Ok(await service.ProposalAsync(id, ct)))
            .WithName("GetCrmProposal").RequirePermission(Permissions.Crm.ProposalView);
        crm.MapPost("/proposals", async (ProposalBody body, PresalesService service, CancellationToken ct) => TypedResults.Ok(await service.SaveProposalAsync(null, body, ct)))
            .WithName("CreateCrmProposal").RequirePermission(Permissions.Crm.ProposalManage);
        crm.MapPut("/proposals/{id:guid}", async (Guid id, ProposalBody body, PresalesService service, CancellationToken ct) => TypedResults.Ok(await service.SaveProposalAsync(id, body, ct)))
            .WithName("UpdateCrmProposal").RequirePermission(Permissions.Crm.ProposalManage);
        crm.MapPost("/proposals/{id:guid}/submit", async (Guid id, PresalesService service, CancellationToken ct) => TypedResults.Ok(await service.SubmitProposalAsync(id, ct)))
            .WithName("SubmitCrmProposal").RequirePermission(Permissions.Crm.ProposalManage);
        crm.MapPost("/proposals/{id:guid}/sent", async (Guid id, PresalesService service, CancellationToken ct) => TypedResults.Ok(await service.SendProposalAsync(id, ct)))
            .WithName("SendCrmProposal").RequirePermission(Permissions.Crm.ProposalManage);
        crm.MapPost("/proposals/{id:guid}/accepted", async (Guid id, PresalesService service, CancellationToken ct) => TypedResults.Ok(await service.AnswerProposalAsync(id, accepted: true, ct)))
            .WithName("AcceptCrmProposal").RequirePermission(Permissions.Crm.ProposalManage);
        crm.MapPost("/proposals/{id:guid}/declined", async (Guid id, PresalesService service, CancellationToken ct) => TypedResults.Ok(await service.AnswerProposalAsync(id, accepted: false, ct)))
            .WithName("DeclineCrmProposal").RequirePermission(Permissions.Crm.ProposalManage);
        crm.MapPost("/proposals/{id:guid}/revise", async (Guid id, PresalesService service, CancellationToken ct) => TypedResults.Ok(await service.ReviseProposalAsync(id, ct)))
            .WithName("ReviseCrmProposal").RequirePermission(Permissions.Crm.ProposalManage);
        crm.MapGet("/handovers", async (PresalesService service, CancellationToken ct) => TypedResults.Ok(await service.HandoversAsync(ct))).WithName("ListCrmHandovers").RequirePermission(Permissions.Crm.ProposalView, Permissions.Crm.DealView);
        crm.MapGet("/handovers/{id:guid}", async (Guid id, PresalesService service, CancellationToken ct) => TypedResults.Ok(await service.HandoverAsync(id, ct)))
            .WithName("GetCrmHandover").RequirePermission(Permissions.Crm.ProposalView, Permissions.Crm.DealView);
        crm.MapPut("/handovers/{id:guid}", async (Guid id, HandoverBody body, PresalesService service, CancellationToken ct) => TypedResults.Ok(await service.SaveHandoverAsync(id, body, ct)))
            .WithName("UpdateCrmHandover").RequirePermission(Permissions.Crm.ProposalManage, Permissions.Crm.DealManage);
        crm.MapPost("/handovers/{id:guid}/accept", async (Guid id, PresalesService service, CancellationToken ct) => TypedResults.Ok(await service.AcceptHandoverAsync(id, ct)))
            .WithName("AcceptCrmHandover").RequirePermission(Permissions.Crm.ProposalManage, Permissions.Crm.DealManage);

        // Marketing
        crm.MapGet("/campaigns", async (MarketingService service, CancellationToken ct) => TypedResults.Ok(await service.CampaignsAsync(ct))).WithName("ListCrmCampaigns").RequirePermission(Permissions.Crm.CampaignView);
        crm.MapGet("/campaigns/{id:guid}", async (Guid id, MarketingService service, CancellationToken ct) => TypedResults.Ok(await service.CampaignAsync(id, ct)))
            .WithName("GetCrmCampaign").RequirePermission(Permissions.Crm.CampaignView);
        crm.MapPost("/campaigns", async (CampaignBody body, MarketingService service, CancellationToken ct) => TypedResults.Ok(await service.SaveCampaignAsync(null, body, ct)))
            .WithName("CreateCrmCampaign").RequirePermission(Permissions.Crm.CampaignManage);
        crm.MapPut("/campaigns/{id:guid}", async (Guid id, CampaignBody body, MarketingService service, CancellationToken ct) => TypedResults.Ok(await service.SaveCampaignAsync(id, body, ct)))
            .WithName("UpdateCrmCampaign").RequirePermission(Permissions.Crm.CampaignManage);
        crm.MapGet("/audiences", async (MarketingService service, CancellationToken ct) => TypedResults.Ok(await service.AudiencesAsync(ct))).WithName("ListCrmAudiences").RequirePermission(Permissions.Crm.CampaignView);
        crm.MapGet("/audiences/{id:guid}/members", async (Guid id, MarketingService service, CancellationToken ct) => TypedResults.Ok(await service.MembersAsync(id, ct)))
            .WithName("CrmAudienceMembers").RequirePermission(Permissions.Crm.CampaignView);
        crm.MapPost("/audiences", async (AudienceBody body, MarketingService service, CancellationToken ct) => TypedResults.Ok(await service.SaveAudienceAsync(null, body, ct)))
            .WithName("CreateCrmAudience").RequirePermission(Permissions.Crm.CampaignManage);
        crm.MapPut("/audiences/{id:guid}", async (Guid id, AudienceBody body, MarketingService service, CancellationToken ct) => TypedResults.Ok(await service.SaveAudienceAsync(id, body, ct)))
            .WithName("UpdateCrmAudience").RequirePermission(Permissions.Crm.CampaignManage);
        crm.MapDelete("/audiences/{id:guid}", async (Guid id, MarketingService service, CancellationToken ct) =>
            {
                await service.DeleteAudienceAsync(id, ct);
                return TypedResults.NoContent();
            }).WithName("DeleteCrmAudience").RequirePermission(Permissions.Crm.CampaignManage);
        crm.MapGet("/sequences", async (MarketingService service, CancellationToken ct) => TypedResults.Ok(await service.SequencesAsync(ct))).WithName("ListCrmSequences").RequirePermission(Permissions.Crm.CampaignView, Permissions.Crm.LeadManage);
        crm.MapPost("/sequences", async (SequenceBody body, MarketingService service, CancellationToken ct) => TypedResults.Ok(await service.SaveSequenceAsync(null, body, ct)))
            .WithName("CreateCrmSequence").RequirePermission(Permissions.Crm.CampaignManage);
        crm.MapPut("/sequences/{id:guid}", async (Guid id, SequenceBody body, MarketingService service, CancellationToken ct) => TypedResults.Ok(await service.SaveSequenceAsync(id, body, ct)))
            .WithName("UpdateCrmSequence").RequirePermission(Permissions.Crm.CampaignManage);
        crm.MapGet("/suppressions", async (MarketingService service, CancellationToken ct) => TypedResults.Ok(await service.SuppressionsAsync(ct))).WithName("ListCrmSuppressions").RequirePermission(Permissions.Crm.CampaignView);
        crm.MapPost("/suppressions", async (SuppressionBody body, MarketingService service, CancellationToken ct) => TypedResults.Ok(await service.SuppressAsync(body, ct)))
            .WithName("AddCrmSuppression").RequirePermission(Permissions.Crm.CampaignManage, Permissions.Crm.LeadManage);
        crm.MapDelete("/suppressions/{id:guid}", async (Guid id, MarketingService service, CancellationToken ct) => TypedResults.Ok(await service.UnsuppressAsync(id, ct)))
            .WithName("RemoveCrmSuppression").RequirePermission(Permissions.Crm.CampaignManage);

        // Customer success
        crm.MapGet("/tickets", async (bool? open, Guid? companyId, SuccessService service, CancellationToken ct) => TypedResults.Ok(await service.TicketsAsync(open == true, companyId, ct)))
            .WithName("ListCrmTickets").RequirePermission(Permissions.Crm.SuccessView);
        crm.MapPost("/tickets", async (TicketBody body, SuccessService service, CancellationToken ct) => TypedResults.Ok(await service.RaiseAsync(body, ct)))
            .WithName("RaiseCrmTicket").RequirePermission(Permissions.Crm.TicketManage);
        crm.MapPut("/tickets/{id:guid}", async (Guid id, TicketBody body, SuccessService service, CancellationToken ct) => TypedResults.Ok(await service.UpdateAsync(id, body, ct)))
            .WithName("UpdateCrmTicket").RequirePermission(Permissions.Crm.TicketManage);
        crm.MapPost("/tickets/{id:guid}/status", async (Guid id, TicketStatusBody body, SuccessService service, CancellationToken ct) => TypedResults.Ok(await service.MoveAsync(id, body.Status, ct)))
            .WithName("MoveCrmTicket").RequirePermission(Permissions.Crm.TicketManage);
        crm.MapGet("/competitors", async (SuccessService service, CancellationToken ct) => TypedResults.Ok(await service.CompetitorsAsync(ct))).WithName("ListCrmCompetitors").RequirePermission(anyCrm);
        crm.MapPost("/competitors", async (CompetitorBody body, SuccessService service, CancellationToken ct) => TypedResults.Ok(await service.SaveCompetitorAsync(null, body, ct)))
            .WithName("CreateCrmCompetitor").RequirePermission(Permissions.Crm.TicketManage, Permissions.Crm.SettingsManage);
        crm.MapPut("/competitors/{id:guid}", async (Guid id, CompetitorBody body, SuccessService service, CancellationToken ct) => TypedResults.Ok(await service.SaveCompetitorAsync(id, body, ct)))
            .WithName("UpdateCrmCompetitor").RequirePermission(Permissions.Crm.TicketManage, Permissions.Crm.SettingsManage);

        // Settings
        crm.MapPut("/settings", async (CrmSettingsView body, SetupService service, CancellationToken ct) => TypedResults.Ok(await service.SaveSettingsAsync(body, ct)))
            .WithName("SaveCrmSettings").RequirePermission(Permissions.Crm.SettingsManage);
        crm.MapGet("/stages", async (SetupService service, CancellationToken ct) => TypedResults.Ok(await service.StagesAsync(ct))).WithName("ListCrmStages").RequirePermission(anyCrm);
        crm.MapPut("/stages", async (IReadOnlyList<StageBody> body, SetupService service, CancellationToken ct) => TypedResults.Ok(await service.SaveStagesAsync(body, ct)))
            .WithName("SaveCrmStages").RequirePermission(Permissions.Crm.SettingsManage);
        crm.MapGet("/scoring", async (SetupService service, CancellationToken ct) => TypedResults.Ok(await service.ScoringAsync(ct))).WithName("GetCrmScoring").RequirePermission(Permissions.Crm.SettingsManage, Permissions.Crm.LeadView);
        crm.MapPut("/scoring", async (ScoringView body, SetupService service, CancellationToken ct) => TypedResults.Ok(await service.SaveScoringAsync(body, ct)))
            .WithName("SaveCrmScoring").RequirePermission(Permissions.Crm.SettingsManage);
        crm.MapGet("/territories", async (SetupService service, CancellationToken ct) => TypedResults.Ok(await service.TerritoriesAsync(ct))).WithName("ListCrmTerritories").RequirePermission(anyCrm);
        crm.MapPost("/territories", async (TerritoryBody body, SetupService service, CancellationToken ct) => TypedResults.Ok(await service.SaveTerritoryAsync(null, body, ct)))
            .WithName("CreateCrmTerritory").RequirePermission(Permissions.Crm.SettingsManage);
        crm.MapPut("/territories/{id:guid}", async (Guid id, TerritoryBody body, SetupService service, CancellationToken ct) => TypedResults.Ok(await service.SaveTerritoryAsync(id, body, ct)))
            .WithName("UpdateCrmTerritory").RequirePermission(Permissions.Crm.SettingsManage);
        crm.MapDelete("/territories/{id:guid}", async (Guid id, SetupService service, CancellationToken ct) => TypedResults.Ok(await service.DeleteTerritoryAsync(id, ct)))
            .WithName("DeleteCrmTerritory").RequirePermission(Permissions.Crm.SettingsManage);
        crm.MapGet("/sla", async (SetupService service, CancellationToken ct) => TypedResults.Ok(await service.SlaAsync(ct))).WithName("GetCrmSla").RequirePermission(Permissions.Crm.SettingsManage, Permissions.Crm.SuccessView);
        crm.MapPut("/sla", async (IReadOnlyList<SlaItem> body, SetupService service, CancellationToken ct) => TypedResults.Ok(await service.SaveSlaAsync(body, ct)))
            .WithName("SaveCrmSla").RequirePermission(Permissions.Crm.SettingsManage);
    }

    private static async Task<string> ReadCsvAsync(IFormFile file, CancellationToken cancellationToken)
    {
        if (file is null || file.Length == 0)
        {
            throw new DomainRuleException("CRM_IMPORT_EMPTY", "Choose a CSV file.");
        }

        if (file.Length > ImportFileLimit)
        {
            throw new DomainRuleException("CRM_IMPORT_SIZE", "The file is larger than 5 MB; split it.");
        }

        if (!file.FileName.EndsWith(".csv", StringComparison.OrdinalIgnoreCase) && !file.FileName.EndsWith(".txt", StringComparison.OrdinalIgnoreCase))
        {
            throw new DomainRuleException("CRM_IMPORT_TYPE", "Save the sheet as CSV (File › Save as › CSV UTF-8) and import that.");
        }

        using var reader = new StreamReader(file.OpenReadStream(), Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
        return await reader.ReadToEndAsync(cancellationToken);
    }

    private static Dictionary<string, string?> ParseMapping(string? mapping)
    {
        if (string.IsNullOrWhiteSpace(mapping))
        {
            return [];
        }

        try
        {
            return JsonSerializer.Deserialize<Dictionary<string, string?>>(mapping) ?? [];
        }
        catch (JsonException)
        {
            throw new DomainRuleException("CRM_IMPORT_MAPPING", "The column matching could not be read.");
        }
    }
}

internal sealed class DecideCrmOnApproval(PresalesService presales) : IIntegrationEventConsumer<WorkflowApprovedIntegrationEvent>
{
    public Task HandleAsync(WorkflowApprovedIntegrationEvent integrationEvent, CancellationToken cancellationToken = default)
        => integrationEvent?.SubjectType is PresalesService.EstimateSubjectType or PresalesService.ProposalSubjectType
            ? presales.DecideAsync(integrationEvent.SubjectType, integrationEvent.SubjectId, approved: true, cancellationToken)
            : Task.CompletedTask;
}

internal sealed class DecideCrmOnRejection(PresalesService presales) : IIntegrationEventConsumer<WorkflowRejectedIntegrationEvent>
{
    public Task HandleAsync(WorkflowRejectedIntegrationEvent integrationEvent, CancellationToken cancellationToken = default)
        => integrationEvent?.SubjectType is PresalesService.EstimateSubjectType or PresalesService.ProposalSubjectType
            ? presales.DecideAsync(integrationEvent.SubjectType, integrationEvent.SubjectId, approved: false, cancellationToken)
            : Task.CompletedTask;
}

/// <summary>Fans the daily sequence pass out to every tenant.</summary>
[PlatformJob("CRM sequences: fans out one pass per active tenant, turning due sequence steps into tasks.")]
internal sealed class CrmSequenceSweep(ITenantFanOutScheduler fanOut)
{
    public const string RecurringJobName = "crm-sequences";

    public Task RunAsync() => fanOut.FanOutAsync<CrmSequenceJob>((job, tenantId) => job.RunAsync(tenantId));
}

internal sealed class CrmSequenceJob(MarketingService marketing, ILogger<CrmSequenceJob> logger)
{
    public async Task RunAsync(Guid tenantId)
    {
        int created = await marketing.RunSequencesAsync(CancellationToken.None);
        if (created > 0)
        {
            logger.LogInformation("CRM sequences for tenant {TenantId}: {Created} task(s) created.", tenantId, created);
        }
    }
}

internal sealed class CrmJobRegistration(IRecurringJobManager recurringJobs) : IHostedService
{
    public Task StartAsync(CancellationToken cancellationToken)
    {
        recurringJobs.AddOrUpdate<CrmSequenceSweep>(CrmSequenceSweep.RecurringJobName, sweep => sweep.RunAsync(), "15 1 * * *");
        return Task.CompletedTask;
    }

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}
