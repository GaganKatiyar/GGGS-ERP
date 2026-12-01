using Gggs.BuildingBlocks.Messaging;
using Gggs.BuildingBlocks.Web.Modules;
using Gggs.Modules.Identity.Contracts;
using Gggs.Modules.Notification.Application;
using Gggs.Modules.Notification.Contracts;
using Gggs.Modules.Notification.Endpoints;
using Gggs.Modules.Notification.Infrastructure;
using Gggs.Modules.Platform.Contracts;
using Gggs.Modules.Workflow.Contracts;

namespace Gggs.Modules.Notification;

/// <summary>
/// Notifications (spec §108): templates per tenant, the in-app inbox, and email through a channel
/// port. Other modules call <see cref="INotifier"/>; this module also listens to the events that
/// always notify someone (approvals, invitations).
/// </summary>
public sealed class NotificationModule : IModule
{
    public string Name => "notification";

    public void AddServices(IServiceCollection services, ModuleContext context)
    {
        ArgumentNullException.ThrowIfNull(context);

        services.AddOptions<NotificationOptions>().Bind(context.Configuration.GetSection(NotificationOptions.SectionName));
        services.AddScoped<Gggs.Modules.Platform.Contracts.ITenantUsageProbe, Application.NotificationUsageProbe>();
        services.AddScoped<INotifier, Notifier>();
        services.AddScoped<NotificationPreferences>();
        services.AddScoped<NotificationTemplateSeeder>();
        services.AddScoped<EmailSenderResolver>();
        services.AddScoped<EmailSenderService>();
        services.AddScoped<EmailUpkeep>();

        // In both hosts: the API sends a campaign's test email straight away, the worker everything else.
        bool smtp = string.Equals(
            context.Configuration[$"{NotificationOptions.SectionName}:{nameof(NotificationOptions.EmailProvider)}"],
            "Smtp",
            StringComparison.OrdinalIgnoreCase);

        if (smtp)
        {
            services.AddScoped<INotificationChannel, SmtpEmailChannel>();
        }
        else
        {
            services.AddScoped<INotificationChannel, LoggingEmailChannel>();
        }

        services.AddScoped<IMarketingEmailSender, MarketingEmailSender>();
    }

    public void AddBackgroundServices(IServiceCollection services, ModuleContext context)
    {
        ArgumentNullException.ThrowIfNull(context);

        services.AddScoped<IOneTimeNotices, OneTimeNotices>();
        services.AddScoped<NotificationTemplateSweep>();
        services.AddScoped<NotificationTemplateJob>();
        services.AddHostedService<NotificationTemplateJobRegistration>();
        services.AddScoped<EmailLogCleanupSweep>();
        services.AddScoped<EmailLogCleanupJob>();
        services.AddScoped<EmailRetrySweep>();
        services.AddScoped<EmailRetryJob>();
        services.AddHostedService<EmailUpkeepJobRegistration>();
        services.AddGggsEventConsumer<TenantProvisionedIntegrationEvent, SeedTemplatesOnTenantProvisioned>();
        services.AddGggsEventConsumer<EmailQueuedIntegrationEvent, DeliverQueuedEmail>();
        services.AddGggsEventConsumer<SmsQueuedIntegrationEvent, DeliverQueuedSms>();
        services.AddGggsEventConsumer<WorkflowTaskAssignedIntegrationEvent, NotifyTaskAssigned>();
        services.AddGggsEventConsumer<WorkflowTaskEscalatedIntegrationEvent, NotifyTaskEscalated>();
        services.AddGggsEventConsumer<WorkflowApprovedIntegrationEvent, NotifyRequestApproved>();
        services.AddGggsEventConsumer<WorkflowRejectedIntegrationEvent, NotifyRequestRejected>();
        services.AddGggsEventConsumer<WorkflowSentBackIntegrationEvent, NotifyRequestSentBack>();
        services.AddGggsEventConsumer<UserInvitedIntegrationEvent, SendInvitation>();
        services.AddGggsEventConsumer<PasswordResetRequestedIntegrationEvent, SendPasswordResetLink>();
        services.AddGggsEventConsumer<PasswordResetCompletedIntegrationEvent, SendPasswordChangedNotice>();
    }

    public void MapEndpoints(IEndpointRouteBuilder endpoints) => endpoints.MapNotificationEndpoints();
}
