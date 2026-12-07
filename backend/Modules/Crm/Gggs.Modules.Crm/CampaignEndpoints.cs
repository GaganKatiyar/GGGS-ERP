using Gggs.BuildingBlocks.Security;
using Gggs.BuildingBlocks.Web;
using Gggs.BuildingBlocks.Installation;
using Gggs.Modules.Crm.Application;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;

namespace Gggs.Modules.Crm;

/// <summary>Email campaigns under <c>/api/v1/crm</c>, and the public links a mail client follows under <c>/api/v1/m</c>.</summary>
internal static class CampaignEndpoints
{
    public static void Map(RouteGroupBuilder crm, IEndpointRouteBuilder endpoints)
    {
        string view = Permissions.Crm.CampaignView;
        string manage = Permissions.Crm.CampaignManage;

        crm.MapGet("/marketing/summary", async (CampaignSendingService service, CancellationToken ct) => TypedResults.Ok(await service.SummaryAsync(ct))).WithName("CrmMarketingSummary").RequirePermission(view);
        crm.MapGet("/campaigns/{id:guid}/message", async (Guid id, CampaignSendingService service, CancellationToken ct) => TypedResults.Ok(await service.ViewAsync(id, ct))).WithName("GetCrmCampaignMessage").RequirePermission(view);
        crm.MapPut("/campaigns/{id:guid}/message", async (Guid id, MessageBody body, CampaignSendingService service, CancellationToken ct) => TypedResults.Ok(await service.SaveAsync(id, body, ct))).WithName("SaveCrmCampaignMessage").RequirePermission(manage);
        crm.MapPost("/campaigns/{id:guid}/message/test", async (Guid id, TestBody body, CampaignSendingService service, CancellationToken ct) => TypedResults.Ok(await service.TestAsync(id, body, ct))).WithName("TestCrmCampaignMessage").RequirePermission(manage);
        crm.MapPost("/campaigns/{id:guid}/send", async (Guid id, CampaignSendingService service, CancellationToken ct) => TypedResults.Ok(await service.SendAsync(id, ct))).WithName("SendCrmCampaign").RequirePermission(manage);
        crm.MapPost("/campaigns/{id:guid}/pause", async (Guid id, CampaignSendingService service, CancellationToken ct) => TypedResults.Ok(await service.PauseAsync(id, ct))).WithName("PauseCrmCampaign").RequirePermission(manage);
        crm.MapPost("/campaigns/{id:guid}/resume", async (Guid id, CampaignSendingService service, CancellationToken ct) => TypedResults.Ok(await service.ResumeAsync(id, ct))).WithName("ResumeCrmCampaign").RequirePermission(manage);
        crm.MapPost("/campaigns/{id:guid}/stop", async (Guid id, CampaignSendingService service, CancellationToken ct) => TypedResults.Ok(await service.StopAsync(id, ct))).WithName("StopCrmCampaign").RequirePermission(manage);
        crm.MapPost("/campaigns/{id:guid}/unschedule", async (Guid id, CampaignSendingService service, CancellationToken ct) => TypedResults.Ok(await service.CancelScheduleAsync(id, ct))).WithName("UnscheduleCrmCampaign").RequirePermission(manage);
        crm.MapPost("/campaigns/{id:guid}/retry", async (Guid id, CampaignSendingService service, CancellationToken ct) => TypedResults.Ok(await service.RetryFailedAsync(id, ct))).WithName("RetryCrmCampaign").RequirePermission(manage);
        crm.MapPost("/campaigns/{id:guid}/duplicate", async (Guid id, CampaignSendingService service, CancellationToken ct) => TypedResults.Ok(await service.DuplicateAsync(id, ct))).WithName("DuplicateCrmCampaign").RequirePermission(manage);
        crm.MapGet("/campaigns/{id:guid}/recipients", async (Guid id, string? show, string? search, int? page, CampaignSendingService service, CancellationToken ct) => TypedResults.Ok(await service.RecipientsAsync(id, show, search, page ?? 1, ct)))
            .WithName("CrmCampaignRecipients").RequirePermission(view);

        crm.MapGet("/email-templates", async (CampaignSendingService service, CancellationToken ct) => TypedResults.Ok(await service.TemplatesAsync(ct))).WithName("ListCrmEmailTemplates").RequirePermission(view);
        crm.MapPost("/email-templates", async (TemplateBody body, CampaignSendingService service, CancellationToken ct) => TypedResults.Ok(await service.SaveTemplateAsync(null, body, ct))).WithName("CreateCrmEmailTemplate").RequirePermission(manage);
        crm.MapPut("/email-templates/{id:guid}", async (Guid id, TemplateBody body, CampaignSendingService service, CancellationToken ct) => TypedResults.Ok(await service.SaveTemplateAsync(id, body, ct))).WithName("UpdateCrmEmailTemplate").RequirePermission(manage);
        crm.MapDelete("/email-templates/{id:guid}", async (Guid id, CampaignSendingService service, CancellationToken ct) =>
            {
                await service.DeleteTemplateAsync(id, ct);
                return TypedResults.NoContent();
            }).WithName("DeleteCrmEmailTemplate").RequirePermission(manage);

        crm.MapGet("/marketing/audiences", async (CampaignSendingService service, CancellationToken ct) => TypedResults.Ok(await service.AudiencesAsync(ct))).WithName("ListCrmAudienceSummaries").RequirePermission(view);
        crm.MapGet("/audiences/{id:guid}/people", async (Guid id, CampaignSendingService service, CancellationToken ct) => TypedResults.Ok(await service.PeopleAsync(id, ct))).WithName("CrmAudiencePeople").RequirePermission(view);
        crm.MapPost("/audiences/{id:guid}/people", async (Guid id, PersonBody body, CampaignSendingService service, CancellationToken ct) => TypedResults.Ok(await service.AddPersonAsync(id, body, ct))).WithName("AddCrmAudiencePerson").RequirePermission(manage);
        crm.MapDelete("/audiences/{id:guid}/people/{personId:guid}", async (Guid id, Guid personId, CampaignSendingService service, CancellationToken ct) => TypedResults.Ok(await service.RemovePersonAsync(id, personId, ct)))
            .WithName("RemoveCrmAudiencePerson").RequirePermission(manage);
        crm.MapPost("/audiences/people/preview", async (IFormFile file, CancellationToken ct) => TypedResults.Ok(CampaignSendingService.PeoplePreview(await CrmModule.ReadCsvAsync(file, ct))))
            .WithName("PreviewCrmAudiencePeople").RequirePermission(manage).DisableAntiforgery();
        crm.MapPost("/audiences/{id:guid}/people/import", async (Guid id, IFormFile file, [FromForm] string mapping, CampaignSendingService service, CancellationToken ct) =>
                TypedResults.Ok(await service.ImportPeopleAsync(id, await CrmModule.ReadCsvAsync(file, ct), CrmModule.ParseMapping(mapping), ct)))
            .WithName("ImportCrmAudiencePeople").RequirePermission(manage).DisableAntiforgery();

        crm.MapGet("/marketing/settings", async (CampaignSendingService service, CancellationToken ct) => TypedResults.Ok(await service.SettingsAsync(ct))).WithName("GetCrmMarketingSettings").RequirePermission(view);
        crm.MapPut("/marketing/settings", async (MarketingSettingsBody body, CampaignSendingService service, CancellationToken ct) => TypedResults.Ok(await service.SaveSettingsAsync(body, ct))).WithName("SaveCrmMarketingSettings").RequirePermission(manage);

        // Public: followed by a mail client, so the per-email token is the only credential.
        RouteGroupBuilder links = endpoints.MapGroup("/api/v1/m").WithTags("CRM").AllowAnonymous().RequireRateLimiting(RateLimitPolicies.Webhook);
        links.MapGet("/o/{tenant}/{token}", async (string tenant, string token, CampaignTracking tracking, CancellationToken ct) =>
            {
                if (await tracking.EnterAsync(tenant, ct) is not null)
                {
                    await tracking.OpenedAsync(token, ct);
                }

                return Results.File(CampaignTracking.Pixel, "image/gif");
            }).WithName("CrmEmailOpened");
        links.MapGet("/c/{tenant}/{token}/{index:int}", async (string tenant, string token, int index, CampaignTracking tracking, CancellationToken ct) =>
                await tracking.EnterAsync(tenant, ct) is not null && await tracking.ClickedAsync(token, index, ct) is { } url ? Results.Redirect(url) : Results.NotFound())
            .WithName("CrmEmailClicked");
        links.MapGet("/u/{tenant}/{token}", async (string tenant, string token, CampaignTracking tracking, CancellationToken ct) =>
            {
                OrganisationInfo? organisation = await tracking.EnterAsync(tenant, ct);
                string? email = organisation is null ? null : await tracking.EmailOfAsync(token, ct);
                return Results.Content(CampaignTracking.Page(organisation?.Name ?? "This sender", email, done: false, known: email is not null), "text/html");
            }).WithName("CrmUnsubscribePage");
        // The page's button, and the one-click unsubscribe mail clients send (RFC 8058).
        links.MapPost("/u/{tenant}/{token}", async (string tenant, string token, CampaignTracking tracking, CancellationToken ct) =>
            {
                OrganisationInfo? organisation = await tracking.EnterAsync(tenant, ct);
                string? email = organisation is null ? null : await tracking.EmailOfAsync(token, ct);
                bool done = email is not null && await tracking.UnsubscribeAsync(token, ct);
                return Results.Content(CampaignTracking.Page(organisation?.Name ?? "This sender", email, done, known: email is not null), "text/html");
            }).WithName("CrmUnsubscribe").DisableAntiforgery();
    }
}
