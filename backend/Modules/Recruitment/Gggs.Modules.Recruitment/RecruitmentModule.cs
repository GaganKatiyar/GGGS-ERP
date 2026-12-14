using Gggs.BuildingBlocks.Messaging;
using Gggs.BuildingBlocks.Security;
using Gggs.BuildingBlocks.Web;
using Gggs.BuildingBlocks.Web.Modules;
using Gggs.Modules.Documents.Contracts;
using Gggs.Modules.Insight.Contracts;
using Gggs.Modules.Recruitment.Application;
using Gggs.Modules.Recruitment.Domain;
using Gggs.Modules.Workflow.Contracts;
using Gggs.Modules.Workforce.Contracts;

namespace Gggs.Modules.Recruitment;

/// <summary>Recruitment (spec §12): requisition to offer and hire.</summary>
public sealed class RecruitmentModule : IModule
{
    public string Name => "recruitment";

    public void AddServices(IServiceCollection services, ModuleContext context)
    {
        services.AddScoped<IMetricSource, RecruitmentMetrics>();
        services.AddScoped<ISearchSource, CandidateSearch>();
        services.AddScoped<ICalendarSource, InterviewCalendar>();
        services.AddScoped<RecruitmentAccess>();
        services.AddScoped<RecruitmentService>();
        services.AddScoped<PipelineService>();
        services.AddScoped<CvService>();
        services.AddScoped<OfferService>();
        services.AddScoped<OfferLetterService>();
        services.AddScoped<IDocumentOwnerAccess, CandidateDocumentAccess>();
        services.AddWorkflowSubject(OfferService.Subject);
    }

    public void AddBackgroundServices(IServiceCollection services, ModuleContext context)
    {
        services.AddGggsEventConsumer<ManpowerRequestApprovedIntegrationEvent, OpenRequisitionOnRequestApproved>();
        services.AddGggsEventConsumer<WorkflowApprovedIntegrationEvent, ApproveOfferOnApproval>();
        services.AddGggsEventConsumer<WorkflowRejectedIntegrationEvent, RejectOfferOnRejection>();
        services.AddGggsEventConsumer<WorkflowSentBackIntegrationEvent, ReturnOfferOnSendBack>();
        services.AddScoped<ReferralBonusJob>();
        services.AddScoped<OfferSweepJob>();
        services.AddHostedService<RecruitmentJobRegistration>();
    }

    public void MapEndpoints(IEndpointRouteBuilder endpoints)
    {
        RouteGroupBuilder group = endpoints.MapGroup("/api/v1/recruitment").WithTags("Recruitment");

        // Requisitions and postings.
        group.MapGet("/requisitions", async ([AsParameters] RequisitionQuery query, RecruitmentService recruitment, CancellationToken ct) => TypedResults.Ok(await recruitment.RequisitionsAsync(query, ct)))
            .WithName("ListRequisitions").RequirePermission(Permissions.Recruitment.RequisitionView);
        group.MapGet("/requisitions/{id:guid}", async (Guid id, RecruitmentService recruitment, CancellationToken ct) => TypedResults.Ok(await recruitment.RequisitionAsync(id, ct)))
            .WithName("GetRequisition").RequirePermission(Permissions.Recruitment.RequisitionView);
        group.MapPost("/requisitions", async (RequisitionDetails body, RecruitmentService recruitment, CancellationToken ct) => TypedResults.Ok(await recruitment.CreateRequisitionAsync(body, ct)))
            .WithName("CreateRequisition").RequirePermission(Permissions.Recruitment.RequisitionManage);
        group.MapPut("/requisitions/{id:guid}", async (Guid id, RequisitionDetails body, RecruitmentService recruitment, CancellationToken ct) => TypedResults.Ok(await recruitment.UpdateRequisitionAsync(id, body, ct)))
            .WithName("UpdateRequisition").RequirePermission(Permissions.Recruitment.RequisitionManage);
        group.MapPost("/requisitions/{id:guid}/{action:regex(^(hold|resume|close|cancel)$)}", async (Guid id, string action, RecruitmentService recruitment, CancellationToken ct) => TypedResults.Ok(await recruitment.ChangeRequisitionAsync(id, action, ct)))
            .WithName("ChangeRequisition").RequirePermission(Permissions.Recruitment.RequisitionManage);

        group.MapGet("/postings", async (Guid? requisitionId, RecruitmentService recruitment, CancellationToken ct) => TypedResults.Ok(await recruitment.PostingsAsync(requisitionId, ct)))
            .WithName("ListPostings").RequirePermission(Permissions.Recruitment.PostingView);
        group.MapPost("/postings", async (PostingBody body, RecruitmentService recruitment, CancellationToken ct) => TypedResults.Ok(await recruitment.SavePostingAsync(null, body, ct)))
            .WithName("CreatePosting").RequirePermission(Permissions.Recruitment.PostingManage);
        group.MapPut("/postings/{id:guid}", async (Guid id, PostingBody body, RecruitmentService recruitment, CancellationToken ct) => TypedResults.Ok(await recruitment.SavePostingAsync(id, body, ct)))
            .WithName("UpdatePosting").RequirePermission(Permissions.Recruitment.PostingManage);
        group.MapPost("/postings/{id:guid}/publish", async (Guid id, RecruitmentService recruitment, CancellationToken ct) => TypedResults.Ok(await recruitment.ChangePostingAsync(id, publish: true, ct)))
            .WithName("PublishPosting").RequirePermission(Permissions.Recruitment.PostingManage);
        group.MapPost("/postings/{id:guid}/close", async (Guid id, RecruitmentService recruitment, CancellationToken ct) => TypedResults.Ok(await recruitment.ChangePostingAsync(id, publish: false, ct)))
            .WithName("ClosePosting").RequirePermission(Permissions.Recruitment.PostingManage);

        // Candidates and the pipeline.
        group.MapGet("/candidates", async ([AsParameters] CandidateQuery query, PipelineService pipeline, CancellationToken ct) => TypedResults.Ok(await pipeline.CandidatesAsync(query, ct)))
            .WithName("ListCandidates").RequirePermission(Permissions.Recruitment.ApplicationView);
        group.MapGet("/candidates/{id:guid}", async (Guid id, PipelineService pipeline, CancellationToken ct) => TypedResults.Ok(await pipeline.CandidateAsync(id, ct)))
            .WithName("GetCandidate").RequirePermission(Permissions.Recruitment.ApplicationView);
        group.MapPost("/candidates", async (CandidateBody body, PipelineService pipeline, CancellationToken ct) => TypedResults.Ok(await pipeline.AddCandidateAsync(body, ct)))
            .WithName("AddCandidate").RequirePermission(Permissions.Recruitment.ApplicationManage);
        group.MapPut("/candidates/{id:guid}", async (Guid id, CandidateDetails body, PipelineService pipeline, CancellationToken ct) => TypedResults.Ok(await pipeline.UpdateCandidateAsync(id, body, ct)))
            .WithName("UpdateCandidate").RequirePermission(Permissions.Recruitment.ApplicationManage);
        // A CV read for the Add a candidate form: the fields it gave, and the stored file to attach.
        group.MapPost("/cv/read", async (IFormFile file, CvService cvs, CancellationToken ct) =>
            {
                ArgumentNullException.ThrowIfNull(file);
                await using Stream content = file.OpenReadStream();
                return TypedResults.Ok(await cvs.ReadAsync(content, file.FileName, file.ContentType, file.Length, ct));
            })
            .WithName("ReadCandidateCv").RequirePermission(Permissions.Recruitment.ApplicationManage).DisableAntiforgery();
        group.MapPost("/candidates/{id:guid}/cv", async (Guid id, AttachCvBody body, PipelineService pipeline, CancellationToken ct) => TypedResults.Ok(await pipeline.AttachCvAsync(id, body, ct)))
            .WithName("AttachCandidateCv").RequirePermission(Permissions.Recruitment.ApplicationManage);
        group.MapGet("/candidates/{id:guid}/cv", async (Guid id, PipelineService pipeline, CancellationToken ct) =>
            {
                (Stream content, string fileName, string contentType) = await pipeline.CvAsync(id, ct);
                return TypedResults.File(content, contentType, fileName);
            })
            .WithName("DownloadCandidateCv").RequirePermission(Permissions.Recruitment.ApplicationView);
        group.MapPost("/candidates/{id:guid}/apply/{requisitionId:guid}", async (Guid id, Guid requisitionId, PipelineService pipeline, CancellationToken ct) => TypedResults.Ok(await pipeline.ApplyAsync(id, requisitionId, ct)))
            .WithName("ApplyCandidate").RequirePermission(Permissions.Recruitment.ApplicationManage);

        group.MapGet("/applications", async (Guid? requisitionId, ApplicationStage? stage, PipelineService pipeline, CancellationToken ct) => TypedResults.Ok(await pipeline.ApplicationsAsync(requisitionId, stage, ct)))
            .WithName("ListApplications").RequirePermission(Permissions.Recruitment.ApplicationView);
        group.MapGet("/applications/{id:guid}", async (Guid id, PipelineService pipeline, CancellationToken ct) => TypedResults.Ok(await pipeline.ApplicationAsync(id, ct)))
            .WithName("GetApplication").RequirePermission(Permissions.Recruitment.ApplicationView);
        group.MapPost("/applications/{id:guid}/move", async (Guid id, MoveBody body, PipelineService pipeline, CancellationToken ct) => TypedResults.Ok(await pipeline.MoveAsync(id, body, ct)))
            .WithName("MoveApplication").RequirePermission(Permissions.Recruitment.ApplicationManage);
        group.MapPost("/applications/{id:guid}/reject", async (Guid id, ReasonBody body, PipelineService pipeline, CancellationToken ct) => TypedResults.Ok(await pipeline.RejectAsync(id, body, withdrawn: false, ct)))
            .WithName("RejectApplication").RequirePermission(Permissions.Recruitment.ApplicationManage);
        group.MapPost("/applications/{id:guid}/withdraw", async (Guid id, ReasonBody body, PipelineService pipeline, CancellationToken ct) => TypedResults.Ok(await pipeline.RejectAsync(id, body, withdrawn: true, ct)))
            .WithName("WithdrawApplication").RequirePermission(Permissions.Recruitment.ApplicationManage);
        group.MapPost("/applications/{id:guid}/reopen", async (Guid id, ReopenBody body, PipelineService pipeline, CancellationToken ct) => TypedResults.Ok(await pipeline.ReopenAsync(id, body.Note, ct)))
            .WithName("ReopenApplication").RequirePermission(Permissions.Recruitment.ApplicationManage);
        group.MapPost("/applications/bulk/move", async (BulkMoveBody body, PipelineService pipeline, CancellationToken ct) => TypedResults.Ok(await pipeline.MoveManyAsync(body, ct)))
            .WithName("MoveApplications").RequirePermission(Permissions.Recruitment.ApplicationManage);
        group.MapPost("/applications/bulk/drop", async (BulkDropBody body, PipelineService pipeline, CancellationToken ct) => TypedResults.Ok(await pipeline.DropManyAsync(body, ct)))
            .WithName("DropApplications").RequirePermission(Permissions.Recruitment.ApplicationManage);

        group.MapGet("/interviews", async (DateOnly? from, DateOnly? to, PipelineService pipeline, CancellationToken ct) => TypedResults.Ok(await pipeline.InterviewsAsync(from, to, ct)))
            .WithName("ListInterviews").RequirePermission(Permissions.Recruitment.ApplicationView);
        group.MapPost("/applications/{id:guid}/interviews", async (Guid id, InterviewBody body, PipelineService pipeline, CancellationToken ct) => TypedResults.Ok(await pipeline.ScheduleAsync(id, body, ct)))
            .WithName("ScheduleInterview").RequirePermission(Permissions.Recruitment.ApplicationManage);
        group.MapPut("/interviews/{id:guid}", async (Guid id, InterviewBody body, PipelineService pipeline, CancellationToken ct) => TypedResults.Ok(await pipeline.RescheduleAsync(id, body, ct)))
            .WithName("RescheduleInterview").RequirePermission(Permissions.Recruitment.ApplicationManage);
        group.MapPost("/interviews/{id:guid}/{action:regex(^(complete|cancel|no-show)$)}", async (Guid id, string action, PipelineService pipeline, CancellationToken ct) => TypedResults.Ok(await pipeline.CloseInterviewAsync(id, action, ct)))
            .WithName("CloseInterview").RequirePermission(Permissions.Recruitment.ApplicationManage);

        group.MapPost("/background-checks", async (BackgroundCheckBody body, PipelineService pipeline, CancellationToken ct) => TypedResults.Ok(await pipeline.InitiateCheckAsync(body, ct)))
            .WithName("InitiateBackgroundCheck").RequirePermission(Permissions.Recruitment.ApplicationManage);
        group.MapPost("/background-checks/{id:guid}/result", async (Guid id, BackgroundResultBody body, PipelineService pipeline, CancellationToken ct) => TypedResults.Ok(await pipeline.RecordCheckAsync(id, body, ct)))
            .WithName("RecordBackgroundCheck").RequirePermission(Permissions.Recruitment.ApplicationManage);
        group.MapPost("/background-checks/{id:guid}/reports", async (Guid id, IFormFile file, [Microsoft.AspNetCore.Mvc.FromForm] string? check, PipelineService pipeline, CancellationToken ct) =>
            {
                ArgumentNullException.ThrowIfNull(file);
                await using Stream content = file.OpenReadStream();
                return TypedResults.Ok(await pipeline.AttachCheckReportAsync(id, content, file.FileName, file.Length, check, ct));
            })
            .WithName("AttachBackgroundCheckReport").RequirePermission(Permissions.Recruitment.ApplicationManage).DisableAntiforgery();
        group.MapGet("/background-checks/{id:guid}/reports/{index:int}", async (Guid id, int index, PipelineService pipeline, CancellationToken ct) =>
            {
                (Stream content, string fileName, string contentType) = await pipeline.CheckReportAsync(id, index, ct);
                return TypedResults.File(content, contentType, fileName);
            })
            .WithName("DownloadBackgroundCheckReport").RequirePermission(Permissions.Recruitment.ApplicationView);

        group.MapGet("/referrals", async (PipelineService pipeline, CancellationToken ct) => TypedResults.Ok(await pipeline.ReferralsAsync(ct)))
            .WithName("ListReferrals").RequirePermission(Permissions.Recruitment.ApplicationView);

        // Offers and hiring.
        group.MapGet("/offers", async (OfferStatus? status, OfferService offers, CancellationToken ct) => TypedResults.Ok(await offers.OffersAsync(status, ct)))
            .WithName("ListOffers").RequirePermission(Permissions.Recruitment.OfferView);
        group.MapGet("/offers/hireable", async (OfferService offers, CancellationToken ct) => TypedResults.Ok(await offers.HireableAsync(ct)))
            .WithName("ListHireableOffers").RequirePermission(Permissions.Recruitment.OfferManage);
        group.MapGet("/offers/{id:guid}", async (Guid id, OfferService offers, CancellationToken ct) => TypedResults.Ok(await offers.OfferAsync(id, ct)))
            .WithName("GetOffer").RequirePermission(Permissions.Recruitment.OfferView, Permissions.Workflow.TaskAct);
        group.MapPost("/offers", async (OfferBody body, OfferService offers, CancellationToken ct) => TypedResults.Ok(await offers.DraftAsync(body, ct)))
            .WithName("DraftOffer").RequirePermission(Permissions.Recruitment.OfferManage);
        group.MapPut("/offers/{id:guid}", async (Guid id, OfferTerms body, OfferService offers, CancellationToken ct) => TypedResults.Ok(await offers.UpdateAsync(id, body, ct)))
            .WithName("UpdateOffer").RequirePermission(Permissions.Recruitment.OfferManage);
        group.MapPost("/offers/{id:guid}/submit", async (Guid id, OfferService offers, CancellationToken ct) => TypedResults.Ok(await offers.SubmitAsync(id, ct)))
            .WithName("SubmitOffer").RequirePermission(Permissions.Recruitment.OfferManage);
        // No body marks the offer as sent (it went out some other way); a body emails it with the candidate's link.
        group.MapPost("/offers/{id:guid}/send", async (
                Guid id,
                [Microsoft.AspNetCore.Mvc.FromBody(EmptyBodyBehavior = Microsoft.AspNetCore.Mvc.ModelBinding.EmptyBodyBehavior.Allow)] SendOfferBody? body,
                OfferLetterService letters,
                CancellationToken ct) => TypedResults.Ok(await letters.SendAsync(id, body, ct)))
            .WithName("SendOffer").RequirePermission(Permissions.Recruitment.OfferManage);
        group.MapGet("/offers/{id:guid}/email-draft", async (Guid id, OfferLetterService letters, CancellationToken ct) => TypedResults.Ok(await letters.EmailDraftAsync(id, ct)))
            .WithName("GetOfferEmailDraft").RequirePermission(Permissions.Recruitment.OfferManage);
        group.MapPost("/offers/{id:guid}/letter/generate", async (Guid id, OfferLetterService letters, CancellationToken ct) => TypedResults.Ok(await letters.GenerateLetterAsync(id, ct)))
            .WithName("GenerateOfferLetter").RequirePermission(Permissions.Recruitment.OfferManage);
        group.MapPost("/offers/{id:guid}/letter", async (Guid id, IFormFile file, OfferLetterService letters, CancellationToken ct) =>
            {
                ArgumentNullException.ThrowIfNull(file);
                await using Stream content = file.OpenReadStream();
                return TypedResults.Ok(await letters.UploadLetterAsync(id, content, file.FileName, file.Length, ct));
            })
            .WithName("UploadOfferLetter").RequirePermission(Permissions.Recruitment.OfferManage).DisableAntiforgery();
        group.MapGet("/offers/{id:guid}/letter", async (Guid id, OfferLetterService letters, CancellationToken ct) =>
            {
                (Stream content, string fileName, string contentType) = await letters.LetterAsync(id, ct);
                return TypedResults.File(content, contentType, fileName);
            })
            .WithName("DownloadOfferLetter").RequirePermission(Permissions.Recruitment.OfferView);
        group.MapPost("/offers/{id:guid}/signed-copy", async (Guid id, IFormFile file, OfferLetterService letters, CancellationToken ct) =>
            {
                ArgumentNullException.ThrowIfNull(file);
                await using Stream content = file.OpenReadStream();
                return TypedResults.Ok(await letters.UploadSignedCopyAsync(id, content, file.FileName, file.Length, ct));
            })
            .WithName("UploadSignedOffer").RequirePermission(Permissions.Recruitment.OfferManage).DisableAntiforgery();
        group.MapGet("/offers/{id:guid}/signed-copy", async (Guid id, OfferLetterService letters, CancellationToken ct) =>
            {
                (Stream content, string fileName, string contentType) = await letters.SignedCopyAsync(id, ct);
                return TypedResults.File(content, contentType, fileName);
            })
            .WithName("DownloadSignedOffer").RequirePermission(Permissions.Recruitment.OfferView);
        group.MapPost("/offers/{id:guid}/respond", async (Guid id, RespondBody body, OfferService offers, CancellationToken ct) => TypedResults.Ok(await offers.ActAsync(id, "respond", body, ct)))
            .WithName("RecordOfferResponse").RequirePermission(Permissions.Recruitment.OfferManage);
        group.MapPost("/offers/{id:guid}/withdraw", async (Guid id, OfferService offers, CancellationToken ct) => TypedResults.Ok(await offers.ActAsync(id, "withdraw", null, ct)))
            .WithName("WithdrawOffer").RequirePermission(Permissions.Recruitment.OfferManage);
        group.MapPost("/offers/{id:guid}/hire", async (Guid id, HireBody body, OfferService offers, CancellationToken ct) => TypedResults.Ok(await offers.HireAsync(id, body, ct)))
            .WithName("HireFromOffer").RequirePermission(Permissions.Recruitment.OfferManage);

        // Agencies, rules and analytics.
        group.MapGet("/agencies", async (RecruitmentService recruitment, CancellationToken ct) => TypedResults.Ok(await recruitment.AgenciesAsync(ct)))
            .WithName("ListAgencies").RequirePermission(Permissions.Recruitment.ApplicationView);
        group.MapPost("/agencies", async (AgencyBody body, RecruitmentService recruitment, CancellationToken ct) => TypedResults.Ok(await recruitment.SaveAgencyAsync(null, body, ct)))
            .WithName("CreateAgency").RequirePermission(Permissions.Recruitment.SettingsManage);
        group.MapPut("/agencies/{id:guid}", async (Guid id, AgencyBody body, RecruitmentService recruitment, CancellationToken ct) => TypedResults.Ok(await recruitment.SaveAgencyAsync(id, body, ct)))
            .WithName("UpdateAgency").RequirePermission(Permissions.Recruitment.SettingsManage);
        group.MapGet("/settings", async (RecruitmentService recruitment, CancellationToken ct) => TypedResults.Ok(await recruitment.RulesAsync(ct)))
            .WithName("GetRecruitmentSettings").RequirePermission(Permissions.Recruitment.SettingsManage, Permissions.Recruitment.ApplicationView);
        group.MapPut("/settings", async (RecruitmentRules body, RecruitmentService recruitment, CancellationToken ct) => TypedResults.Ok(await recruitment.SaveRulesAsync(body, ct)))
            .WithName("SaveRecruitmentSettings").RequirePermission(Permissions.Recruitment.SettingsManage);
        group.MapGet("/analytics", async (DateOnly? from, DateOnly? to, RecruitmentService recruitment, CancellationToken ct) => TypedResults.Ok(await recruitment.AnalyticsAsync(from, to, ct)))
            .WithName("RecruitmentAnalytics").RequirePermission(Permissions.Recruitment.AnalyticsView);

        // Self-service: the internal job board, referrals and interview feedback.
        // Public: the candidate has no account, so the emailed token is the only credential.
        RouteGroupBuilder offerLink = endpoints.MapGroup("/api/v1/public/offers").WithTags("Recruitment").AllowAnonymous().RequireRateLimiting(RateLimitPolicies.Webhook);
        offerLink.MapGet("/{token}", async (string token, OfferLetterService letters, CancellationToken ct) => TypedResults.Ok(await letters.PublicOfferAsync(token, ct)))
            .WithName("GetPublicOffer");
        offerLink.MapGet("/{token}/letter", async (string token, bool? download, HttpContext http, OfferLetterService letters, CancellationToken ct) =>
            {
                (Stream content, string fileName, string contentType) = await letters.PublicLetterAsync(token, ct);
                // Shown inside the offer page (our own origin only). A letter page may run no script of its own;
                // a PDF is left to the browser's viewer, which a sandbox would block.
                http.Response.Headers.XFrameOptions = "SAMEORIGIN";
                http.Response.Headers.ContentSecurityPolicy = contentType.StartsWith("text/html", StringComparison.OrdinalIgnoreCase)
                    ? "sandbox; default-src 'none'; style-src 'unsafe-inline'; img-src data:; frame-ancestors 'self'"
                    : "default-src 'self'; object-src 'self'; frame-ancestors 'self'";
                return download == true ? Results.File(content, contentType, fileName) : Results.File(content, contentType);
            })
            .WithName("GetPublicOfferLetter");
        offerLink.MapGet("/{token}/signed-copy", async (string token, HttpContext http, OfferLetterService letters, CancellationToken ct) =>
            {
                (Stream content, string fileName, string contentType) = await letters.PublicSignedCopyAsync(token, ct);
                http.Response.Headers.ContentSecurityPolicy = "sandbox; default-src 'none'; style-src 'unsafe-inline'; img-src data:";
                return Results.File(content, contentType, fileName);
            })
            .WithName("GetPublicSignedOffer");
        offerLink.MapPost("/{token}/respond", async (string token, PublicResponseBody body, HttpContext http, OfferLetterService letters, CancellationToken ct) =>
                TypedResults.Ok(await letters.PublicRespondAsync(token, body, http.Connection.RemoteIpAddress?.ToString(), ct)))
            .WithName("RespondToPublicOffer");

        RouteGroupBuilder me = endpoints.MapGroup("/api/v1/me").WithTags("Recruitment");
        me.MapGet("/jobs", async (RecruitmentService recruitment, CancellationToken ct) => TypedResults.Ok(await recruitment.JobBoardAsync(ct)))
            .WithName("MyJobBoard").RequirePermission(Permissions.Self.ReferralCreate);
        me.MapGet("/referrals", async (PipelineService pipeline, CancellationToken ct) => TypedResults.Ok(await pipeline.MyReferralsAsync(ct)))
            .WithName("MyReferrals").RequirePermission(Permissions.Self.ReferralCreate);
        me.MapPost("/referrals", async (ReferralBody body, PipelineService pipeline, CancellationToken ct) => TypedResults.Ok(await pipeline.ReferAsync(body, ct)))
            .WithName("SubmitReferral").RequirePermission(Permissions.Self.ReferralCreate);
        me.MapGet("/interviews", async (PipelineService pipeline, CancellationToken ct) => TypedResults.Ok(await pipeline.MyInterviewsAsync(ct)))
            .WithName("MyInterviews").RequirePermission(Permissions.Self.InterviewFeedback);
        me.MapGet("/interviews/{id:guid}", async (Guid id, PipelineService pipeline, CancellationToken ct) => TypedResults.Ok(await pipeline.MyInterviewAsync(id, ct)))
            .WithName("MyInterview").RequirePermission(Permissions.Self.InterviewFeedback);
        me.MapPut("/interviews/{id:guid}/scorecard", async (Guid id, ScorecardBody body, PipelineService pipeline, CancellationToken ct) => TypedResults.Ok(await pipeline.SubmitScorecardAsync(id, body, ct)))
            .WithName("SubmitScorecard").RequirePermission(Permissions.Self.InterviewFeedback);
    }
}
