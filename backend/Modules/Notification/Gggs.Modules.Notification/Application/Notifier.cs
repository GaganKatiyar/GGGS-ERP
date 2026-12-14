using System.Text.RegularExpressions;
using Gggs.BuildingBlocks.Messaging;
using Gggs.Data;
using Gggs.Modules.Employee.Contracts;
using Gggs.Modules.Notification.Contracts;
using Gggs.Modules.Notification.Domain;
using Gggs.Modules.Notification.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace Gggs.Modules.Notification.Application;

/// <summary>A default template: what a new installation starts with.</summary>
internal sealed record TemplateSeed(string Code, string Name, string Subject, string Body, bool SendInApp, bool SendEmail);

/// <summary>The notifications Nuts and Bolts sends, with their default wording.</summary>
internal static class NotificationTemplateCatalog
{
    /// <summary>
    /// Sent whatever someone's preferences say: an account invitation, and notices with legal weight
    /// that the employee must be shown to have received.
    /// </summary>
    public static IReadOnlySet<string> Mandatory { get; } = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        NotificationTemplates.UserInvited,
        NotificationTemplates.ShowCauseIssued,
        NotificationTemplates.AbsenceNotice,
        NotificationTemplates.AccountCreated,
        NotificationTemplates.PasswordResetRequested,
        NotificationTemplates.PasswordResetCompleted,
    };

    public static IReadOnlyList<TemplateSeed> Defaults { get; } =
    [
        new(NotificationTemplates.WorkflowTaskAssigned, "Approval needed",
            "Approval needed: {{title}}",
            "Hi {{recipientName}}, {{title}} is waiting for your approval{{delegatedNote}}.", SendInApp: true, SendEmail: true),
        new(NotificationTemplates.WorkflowTaskEscalated, "Approval escalated to you",
            "Escalated: {{title}}",
            "Hi {{recipientName}}, {{title}} passed its deadline with {{fromName}} and now needs your decision.", SendInApp: true, SendEmail: true),
        new(NotificationTemplates.WorkflowApproved, "Request approved",
            "Approved: {{title}}",
            "Hi {{recipientName}}, {{title}} has been approved.", SendInApp: true, SendEmail: false),
        new(NotificationTemplates.WorkflowRejected, "Request rejected",
            "Rejected: {{title}}",
            "Hi {{recipientName}}, {{title}} was rejected. Comment: {{comment}}", SendInApp: true, SendEmail: true),
        new(NotificationTemplates.WorkflowSentBack, "Request sent back",
            "Changes requested: {{title}}",
            "Hi {{recipientName}}, {{title}} was sent back for changes. Comment: {{comment}}", SendInApp: true, SendEmail: true),
        new(NotificationTemplates.UserInvited, "Invitation to Nuts and Bolts",
            "You're invited to Nuts and Bolts",
            "Hi {{recipientName}}, you have been invited to Nuts and Bolts. Set your password here before {{expires}}: {{invitationLink}}", SendInApp: false, SendEmail: true),
        new(NotificationTemplates.PolicyPublished, "Policy to acknowledge",
            "Please read: {{policyTitle}}",
            "Hi {{recipientName}}, version {{version}} of {{policyTitle}} is now in effect. Please read and acknowledge it.", SendInApp: true, SendEmail: true),
        new(NotificationTemplates.DocumentSignatureRequested, "Signature requested",
            "Please sign: {{documentTitle}}",
            "Hi {{recipientName}}, {{documentTitle}} is waiting for your signature.", SendInApp: true, SendEmail: true),
        new(NotificationTemplates.ContractRenewalDue, "Contract renewal due",
            "Renewal due: {{contractNumber}} with {{clientName}}",
            "Hi {{recipientName}}, contract {{contractNumber}} ({{contractTitle}}) with {{clientName}} is due for renewal on {{dueDate}}.", SendInApp: true, SendEmail: true),
        new(NotificationTemplates.ProjectTeamAdded, "Added to a project",
            "You're on {{projectName}}",
            "Hi {{recipientName}}, you have been added to {{projectName}} as {{roleName}} from {{startDate}}.", SendInApp: true, SendEmail: true),
        new(NotificationTemplates.ProjectTaskAssigned, "Task assigned",
            "{{taskCode}}: {{taskTitle}}",
            "Hi {{recipientName}}, {{taskCode}} {{taskTitle}} in {{projectName}} has been assigned to you.", SendInApp: true, SendEmail: false),
        new(NotificationTemplates.ResourceTransferDecided, "Project transfer",
            "Moving to {{projectName}}",
            "Hi {{recipientName}}, you move to {{projectName}} from {{effectiveDate}}.", SendInApp: true, SendEmail: true),
        new(NotificationTemplates.PayslipPublished, "Payslip published",
            "Your payslip for {{period}} is ready",
            "Hi {{recipientName}}, your payslip for {{period}} has been published. Net pay: {{netPay}}.", SendInApp: true, SendEmail: true),
        new(NotificationTemplates.ComplianceFilingDue, "Statutory filing due",
            "{{filingName}} for {{period}} is due {{dueDate}}",
            "Hi {{recipientName}}, {{filingName}} for {{period}} is {{state}} (due {{dueDate}}).", SendInApp: true, SendEmail: true),
        new(NotificationTemplates.ComplianceRegistrationExpiring, "Registration expiring",
            "{{registrationName}} expires {{expiresOn}}",
            "Hi {{recipientName}}, {{registrationName}} ({{number}}) expires on {{expiresOn}}. Start the renewal.", SendInApp: true, SendEmail: true),
        new(NotificationTemplates.CompensationRevisionDecided, "Salary revision",
            "Your salary revision was {{decision}}",
            "Hi {{recipientName}}, the {{revisionType}} revision effective {{effectiveDate}} was {{decision}}.", SendInApp: true, SendEmail: false),
        new(NotificationTemplates.BenefitEnrollmentDecided, "Benefit enrollment",
            "{{planName}}: enrollment {{decision}}",
            "Hi {{recipientName}}, your enrollment in {{planName}} was {{decision}}.", SendInApp: true, SendEmail: true),
        new(NotificationTemplates.ProjectTaskMentioned, "Mentioned on a project task",
            "{{authorName}} mentioned you on {{taskCode}}",
            "Hi {{recipientName}}, {{authorName}} mentioned you in a comment on {{taskCode}} {{taskTitle}} in {{projectName}}.", SendInApp: true, SendEmail: true),
        new(NotificationTemplates.ProjectTaskCommented, "Comment on a project task",
            "{{authorName}} commented on {{taskCode}}",
            "Hi {{recipientName}}, {{authorName}} commented on {{taskCode}} {{taskTitle}} in {{projectName}}.", SendInApp: true, SendEmail: false),
        new(NotificationTemplates.ProjectSlaBreached, "Project ticket SLA breached",
            "{{taskCode}} missed its {{kind}} target",
            "Hi {{recipientName}}, {{taskCode}} {{taskTitle}} missed its {{kind}} target, due {{dueAt}}. This can cost a service credit.", SendInApp: true, SendEmail: true),
        new(NotificationTemplates.ProjectCapAlert, "Project billing cap alert",
            "{{projectCode}} has reached {{percent}}% of its billing cap",
            "Hi {{recipientName}}, {{projectCode}} {{projectName}} has earned {{percent}}% of its {{cap}} not-to-exceed amount. Work past the cap cannot be billed unless the client raises it.", SendInApp: true, SendEmail: true),
        new(NotificationTemplates.ProjectBudgetAlert, "Project budget alert",
            "{{projectCode}} has used {{percent}}% of its cost budget",
            "Hi {{recipientName}}, {{projectCode}} {{projectName}} has spent {{actualCost}} of a {{costBudget}} cost budget ({{percent}}%).", SendInApp: true, SendEmail: true),
        new(NotificationTemplates.InterviewScheduled, "Interview scheduled",
            "Interview: {{candidateName}} for {{jobTitle}}",
            "Hi {{recipientName}}, you are on the panel for {{candidateName}} ({{jobTitle}}), {{round}}, on {{when}}. Submit your scorecard afterwards.", SendInApp: true, SendEmail: true),
        new(NotificationTemplates.ReferralUpdate, "Referral update",
            "Your referral {{candidateName}}: {{status}}",
            "Hi {{recipientName}}, your referral {{candidateName}} for {{jobTitle}} is now: {{status}}.", SendInApp: true, SendEmail: false),
        new(NotificationTemplates.OfferSent, "Offer sent to a candidate",
            "{{subject}}",
            "Hi {{recipientName}}, {{message}} Read your offer letter, and accept or decline it, here: {{offerLink}} The link works until {{linkExpires}}. {{companyName}}", SendInApp: false, SendEmail: true),
        new(NotificationTemplates.OfferResponded, "Candidate answered an offer",
            "{{candidateName}} {{decision}} offer {{offerNumber}}",
            "Hi {{recipientName}}, {{candidateName}} {{decision}} the offer {{offerNumber}} for {{designation}} online{{reasonNote}}.", SendInApp: true, SendEmail: true),
        new(NotificationTemplates.OfferReminder, "Offer about to expire (to the candidate)",
            "Reminder: your offer from {{companyName}} expires on {{expiresOn}}",
            "Hi {{recipientName}}, your offer for the position of {{designation}} is waiting for your answer. It expires on {{expiresOn}}. Read the letter, and accept or decline it, here: {{offerLink}} {{companyName}}", SendInApp: false, SendEmail: true),
        new(NotificationTemplates.OfferExpired, "Offer expired unanswered",
            "Offer {{offerNumber}} to {{candidateName}} has expired",
            "Hi {{recipientName}}, {{candidateName}} did not answer the offer {{offerNumber}} for {{designation}} by {{expiresOn}}, so it has expired. Make a new offer or close the application.", SendInApp: true, SendEmail: true),
        new(NotificationTemplates.OnboardingTaskAssigned, "Onboarding task",
            "Onboarding {{employeeName}}: {{taskTitle}}",
            "Hi {{recipientName}}, please complete \"{{taskTitle}}\" for {{employeeName}}, who joins on {{joiningDate}}. Due {{dueDate}}.", SendInApp: true, SendEmail: true),
        new(NotificationTemplates.OnboardingTaskOverdue, "Onboarding task overdue",
            "Overdue: {{taskTitle}} for {{employeeName}}",
            "Hi {{recipientName}}, \"{{taskTitle}}\" for {{employeeName}} was due on {{dueDate}}.", SendInApp: true, SendEmail: true),
        new(NotificationTemplates.OnboardingWelcome, "Welcome aboard",
            "Welcome to the team, {{recipientName}}",
            "Hi {{recipientName}}, welcome! You join on {{joiningDate}}. Your onboarding checklist is ready under My onboarding.", SendInApp: true, SendEmail: true),
        new(NotificationTemplates.ReviewCycleLaunched, "Performance review open",
            "{{cycleName}}: your review is open",
            "Hi {{recipientName}}, {{cycleName}} has started. Please complete your self-review by {{dueDate}}.", SendInApp: true, SendEmail: true),
        new(NotificationTemplates.FeedbackRequested, "Feedback requested",
            "{{requesterName}} asked for your feedback",
            "Hi {{recipientName}}, {{requesterName}} would value your feedback on {{employeeName}} for {{cycleName}}. It is under My feedback.", SendInApp: true, SendEmail: true),
        new(NotificationTemplates.ReviewSubmitted, "Self-review submitted",
            "{{employeeName}} submitted their self-review",
            "Hi {{recipientName}}, {{employeeName}} has submitted their self-review for {{cycleName}}. Your manager review is next.", SendInApp: true, SendEmail: false),
        new(NotificationTemplates.ReviewDue, "Review due",
            "Review due {{dueDate}}: {{employeeName}}",
            "Hi {{recipientName}}, the {{cycleName}} review of {{employeeName}} is waiting on you and is due on {{dueDate}}.", SendInApp: true, SendEmail: true),
        new(NotificationTemplates.ReviewReleased, "Review released",
            "Your {{cycleName}} review is ready",
            "Hi {{recipientName}}, your review for {{cycleName}} has been released. Please read it and acknowledge it.", SendInApp: true, SendEmail: true),
        new(NotificationTemplates.PipStarted, "Improvement plan started",
            "A performance improvement plan has started",
            "Hi {{recipientName}}, a performance improvement plan runs from {{startDate}} to {{endDate}}. Your manager will go through it with you.", SendInApp: true, SendEmail: true),
        new(NotificationTemplates.LearningAssigned, "Learning assigned",
            "New learning: {{courseTitle}}",
            "Hi {{recipientName}}, \"{{courseTitle}}\" has been assigned to you{{dueText}}. It is under My learning.", SendInApp: true, SendEmail: true),
        new(NotificationTemplates.LearningOverdue, "Learning overdue",
            "Overdue: {{courseTitle}}",
            "Hi {{recipientName}}, \"{{courseTitle}}\" was due on {{dueDate}}.", SendInApp: true, SendEmail: true),
        new(NotificationTemplates.CertificationExpiring, "Certification expiring",
            "{{courseTitle}} certificate expires {{expiresOn}}",
            "Hi {{recipientName}}, your \"{{courseTitle}}\" certificate expires on {{expiresOn}}. Renew it from My learning.", SendInApp: true, SendEmail: true),
        new(NotificationTemplates.PromotionDecided, "Promotion decision",
            "Promotion {{status}}: {{employeeName}}",
            "Hi {{recipientName}}, the promotion of {{employeeName}} to {{designation}} has been {{status}}.", SendInApp: true, SendEmail: true),
        new(NotificationTemplates.Recognized, "You were recognised",
            "{{giverName}} recognised you: {{typeName}}",
            "Hi {{recipientName}}, {{giverName}} recognised you with {{typeName}} (+{{points}} points): \"{{message}}\"", SendInApp: true, SendEmail: true),
        new(NotificationTemplates.RedemptionUpdate, "Redemption update",
            "Your {{itemName}} redemption is {{status}}",
            "Hi {{recipientName}}, your redemption of {{itemName}} is {{status}}. {{note}}", SendInApp: true, SendEmail: true),
        new(NotificationTemplates.PointsExpiring, "Points expiring",
            "{{points}} points expire on {{expiresOn}}",
            "Hi {{recipientName}}, {{points}} of your reward points expire on {{expiresOn}}. Redeem them under My rewards.", SendInApp: true, SendEmail: false),
        new(NotificationTemplates.SurveyOpened, "Survey open",
            "{{surveyTitle}} - your view counts",
            "Hi {{recipientName}}, please take {{surveyTitle}} by {{closesOn}}. {{anonymity}}", SendInApp: true, SendEmail: true),
        new(NotificationTemplates.BirthdayWish, "Birthday wish",
            "Happy birthday, {{recipientName}}!",
            "Hi {{recipientName}}, wishing you a very happy birthday from all of us at {{companyName}}. Have a wonderful day! {{note}}", SendInApp: true, SendEmail: true),
        new(NotificationTemplates.BirthdayManagerNotice, "Team member's birthday",
            "It's {{employeeName}}'s birthday {{when}}",
            "Hi {{recipientName}}, {{employeeName}} from your team celebrates their birthday {{when}} ({{date}}). A quick word from you would mean a lot.", SendInApp: true, SendEmail: true),
        new(NotificationTemplates.AnniversaryWish, "Work anniversary wish",
            "Happy {{years}}-year work anniversary, {{recipientName}}!",
            "Hi {{recipientName}}, congratulations on completing {{years}} {{yearsWord}} with {{companyName}}. Thank you for everything you bring to the team! {{note}}", SendInApp: true, SendEmail: true),
        new(NotificationTemplates.AnniversaryManagerNotice, "Team member's work anniversary",
            "{{employeeName}} completes {{years}} {{yearsWord}} {{when}}",
            "Hi {{recipientName}}, {{employeeName}} from your team completes {{years}} {{yearsWord}} with {{companyName}} {{when}} ({{date}}). Take a moment to congratulate them.", SendInApp: true, SendEmail: true),
        new(NotificationTemplates.TicketUpdate, "Ticket update",
            "{{number}}: {{status}}",
            "Hi {{recipientName}}, your ticket {{number}} \"{{subject}}\" is {{status}}. {{note}}", SendInApp: true, SendEmail: true),
        new(NotificationTemplates.TicketAssigned, "Ticket assigned",
            "{{number}} assigned to you",
            "Hi {{recipientName}}, ticket {{number}} \"{{subject}}\" ({{priority}}) is assigned to you. Respond by {{dueAt}}.", SendInApp: true, SendEmail: true),
        new(NotificationTemplates.TicketSlaBreached, "SLA breached",
            "{{number}} missed its {{kind}} target",
            "Hi {{recipientName}}, ticket {{number}} \"{{subject}}\" has missed its {{kind}} target of {{dueAt}}.", SendInApp: true, SendEmail: true),
        new(NotificationTemplates.TicketApprovalRequested, "Ticket waiting for your approval",
            "{{number}} needs your approval",
            "Hi {{recipientName}}, {{requesterName}} asked the helpdesk for \"{{subject}}\" ({{requestType}}). Approve or decline it under My tickets; the team starts once you approve.", SendInApp: true, SendEmail: true),
        new(NotificationTemplates.TicketCcUpdate, "Ticket you are copied on",
            "{{number}}: {{status}}",
            "Hi {{recipientName}}, ticket {{number}} \"{{subject}}\" is {{status}}. {{note}}", SendInApp: true, SendEmail: false),
        new(NotificationTemplates.BookingSubmitted, "Booking waiting for approval",
            "{{reference}} needs your approval",
            "Hi {{recipientName}}, {{ownerName}} submitted booking {{reference}} for {{customer}} ({{project}}, {{value}}). Review it under Sales > Approvals; approving creates the customer and project.", SendInApp: true, SendEmail: true),
        new(NotificationTemplates.BookingDecided, "Booking decision",
            "{{reference}} {{decision}}",
            "Hi {{recipientName}}, your booking {{reference}} for {{customer}} was {{decision}} by {{approverName}}. {{comment}}", SendInApp: true, SendEmail: true),
        new(NotificationTemplates.ProjectAssigned, "Project assigned",
            "You are {{role}} on {{project}}",
            "Hi {{recipientName}}, you are the {{role}} on {{project}} ({{code}}) for {{customer}}, created from booking {{reference}}. Its billing milestones are in the project; plan the delivery milestones next.", SendInApp: true, SendEmail: true),
        new(NotificationTemplates.ProjectBillingRaised, "Billing waiting for approval",
            "{{projectCode}}: {{item}} raised for billing",
            "Hi {{recipientName}}, {{raisedBy}} raised {{item}} on {{projectCode}} {{project}} for billing ({{amount}}). Review it under Finance & Accounts > Billing approvals.", SendInApp: true, SendEmail: true),
        new(NotificationTemplates.ProjectBillingDecided, "Billing decision",
            "{{projectCode}}: {{item}} {{decision}}",
            "Hi {{recipientName}}, {{item}} on {{projectCode}} {{project}} ({{amount}}) was {{decision}} by {{approverName}}. {{comment}}", SendInApp: true, SendEmail: true),
        new(NotificationTemplates.ProjectBillingToInvoice, "Ready to invoice",
            "{{projectCode}}: {{item}} is ready to invoice",
            "Hi {{recipientName}}, {{item}} on {{projectCode}} {{project}} ({{amount}}) is approved for billing. Create the invoice under Finance & Accounts > Billing queue.", SendInApp: true, SendEmail: false),
        new(NotificationTemplates.ProjectInvoiceToCustomer, "Invoice to customer",
            "{{subject}}",
            "Dear {{recipientName}},\n\n{{message}}\n\nInvoice: {{invoiceNumber}}\nDate: {{invoiceDate}}\nFor: {{project}} - {{item}}\n\n{{lines}}\n\nTotal due: {{total}}\nDue by: {{dueDate}}\n\nPlease quote {{invoiceNumber}} with your payment.\n\n{{companyName}}", SendInApp: false, SendEmail: true),
        new(NotificationTemplates.ProjectInvoiceSent, "Invoice sent to customer",
            "{{invoiceNumber}} sent to {{customer}}",
            "Hi {{recipientName}}, invoice {{invoiceNumber}} for {{item}} on {{projectCode}} ({{total}}) was sent to {{to}}. It is due by {{dueDate}}.", SendInApp: true, SendEmail: false),
        new(NotificationTemplates.ProjectInvoiceCollection, "Invoice collection",
            "{{invoiceNumber}}: {{event}}",
            "Hi {{recipientName}}, {{event}} on invoice {{invoiceNumber}} for {{customer}} ({{projectCode}}). {{details}}", SendInApp: true, SendEmail: false),
        new(NotificationTemplates.ProjectCheckIn, "Project check-in",
            "{{subject}}",
            "Hi {{recipientName}}, {{message}}", SendInApp: true, SendEmail: true),
        new(NotificationTemplates.AssetAssigned, "Asset assigned",
            "{{assetName}} is assigned to you",
            "Hi {{recipientName}}, {{assetName}} (tag {{tag}}) has been assigned to you. It is listed under My assets.", SendInApp: true, SendEmail: false),
        new(NotificationTemplates.ExpenseDecided, "Expense update",
            "{{number}} {{status}}",
            "Hi {{recipientName}}, your {{kind}} {{number}} ({{amount}}) has been {{status}}.", SendInApp: true, SendEmail: true),
        new(NotificationTemplates.LoanUpdate, "Loan update",
            "Loan {{number}} {{status}}",
            "Hi {{recipientName}}, your loan {{number}} ({{amount}}) has been {{status}}. See My loans for the schedule.", SendInApp: true, SendEmail: true),
        new(NotificationTemplates.ResignationSubmitted, "Resignation",
            "{{employeeName}} has resigned",
            "Hi {{recipientName}}, {{employeeName}} has resigned. Requested last working day: {{lastDay}}.", SendInApp: true, SendEmail: true),
        new(NotificationTemplates.ClearanceAssigned, "Exit clearance",
            "Clearance for {{employeeName}}: {{item}}",
            "Hi {{recipientName}}, please clear \"{{item}}\" for {{employeeName}}, whose last day is {{lastDay}}.", SendInApp: true, SendEmail: true),
        new(NotificationTemplates.OffboardingTaskAssigned, "Offboarding task",
            "Offboarding for {{employeeName}}: {{tasks}}",
            "Hi {{recipientName}}, {{employeeName}} is leaving on {{lastDay}}. Your offboarding tasks: {{tasks}}.", SendInApp: true, SendEmail: true),
        new(NotificationTemplates.OffboardingTaskOverdue, "Offboarding task overdue",
            "Overdue: {{taskTitle}}",
            "Hi {{recipientName}}, \"{{taskTitle}}\" for {{employeeName}} was due on {{dueDate}}.", SendInApp: true, SendEmail: false),
        new(NotificationTemplates.ShowCauseIssued, "Show-cause notice",
            "A show-cause notice needs your reply by {{replyBy}}",
            "Hi {{recipientName}}, you have been issued a show-cause notice. Please read it and reply by {{replyBy}} under My resignation.", SendInApp: true, SendEmail: true),
        new(NotificationTemplates.ShowCauseReplied, "Show-cause reply",
            "{{employeeName}} replied to the show-cause notice",
            "Hi {{recipientName}}, {{employeeName}} has replied to the show-cause notice issued on {{issuedOn}}.", SendInApp: true, SendEmail: false),
        new(NotificationTemplates.AbsenceAlert, "Absence alert",
            "{{employeeName}} absent {{days}} working days",
            "Hi {{recipientName}}, {{employeeName}} has been absent without leave for {{days}} working days since {{absentSince}}. Review it under Separation > Absconding.", SendInApp: true, SendEmail: true),
        new(NotificationTemplates.AbsenceNotice, "Absence notice",
            "{{noticeTitle}}: please report back by {{respondBy}}",
            "Hi {{recipientName}}, you have been absent without leave since {{absentSince}}. Please report to work or explain your absence by {{respondBy}}.", SendInApp: true, SendEmail: true),
        new(NotificationTemplates.SettlementOverdue, "Settlement overdue",
            "Full and final for {{employeeName}} is overdue",
            "Hi {{recipientName}}, the full and final settlement for {{employeeName}} was due by {{dueOn}} (two working days after the last day, Code on Wages s.17(2)) and is not yet paid.", SendInApp: true, SendEmail: true),
        new(NotificationTemplates.ExitProposed, "Exit due",
            "{{employeeName}}: {{kind}} on {{lastDay}}",
            "Hi {{recipientName}}, {{employeeName}} reaches {{kind}} on {{lastDay}}. A separation has been proposed for you to confirm or decline.", SendInApp: true, SendEmail: true),
        new(NotificationTemplates.AccountCreated, "Work account created",
            "Your work account is ready",
            "Hi {{recipientName}}, your work account is ready. Sign in as {{login}} with the temporary password {{temporaryPassword}}. You will be asked to choose your own the first time.", SendInApp: false, SendEmail: true),
        new(NotificationTemplates.PasswordResetRequested, "Password reset link",
            "Choose a new password",
            "Hi {{recipientName}}, we received a request to reset your password. This link lets you choose a new one and works for one hour: {{resetLink}} If you did not ask for this, ignore this email and your password stays the same.", SendInApp: false, SendEmail: true),
        new(NotificationTemplates.PasswordResetCompleted, "Password changed",
            "Your password was changed",
            "Hi {{recipientName}}, your password was just changed and you were signed out everywhere. If this was not you, contact your HR team straight away.", SendInApp: false, SendEmail: true),
        new(NotificationTemplates.ReportDigest, "Report digest",
            "Your {{period}} {{dashboard}} digest",
            "Hi {{recipientName}}, here are this {{period}}'s {{dashboard}} figures: {{summary}}", SendInApp: true, SendEmail: true),
    ];
}

/// <summary>Fills <c>{{placeholders}}</c>. Unknown placeholders render empty rather than leaking braces to a reader.</summary>
internal static partial class TemplateRenderer
{
    public static string Render(string template, IReadOnlyDictionary<string, string> values)
        => Placeholder().Replace(template, match => values.TryGetValue(match.Groups[1].Value, out string? value) ? value : string.Empty);

    [GeneratedRegex(@"\{\{\s*([A-Za-z0-9_.]+)\s*\}\}", RegexOptions.CultureInvariant)]
    private static partial Regex Placeholder();
}

/// <summary>Raised when an email is queued; the worker's consumer delivers it.</summary>
[MessageType("gggs.notification.email-queued")]
public sealed record EmailQueuedIntegrationEvent(Guid EmailMessageId) : IntegrationEvent;

/// <summary>Raised when a text message is queued; the worker's consumer delivers it.</summary>
[MessageType("gggs.notification.sms-queued")]
public sealed record SmsQueuedIntegrationEvent(Guid SmsMessageId) : IntegrationEvent;

/// <summary>
/// Sends straight away rather than queuing, so the secret is never written down: the record kept is
/// the same message with the secret masked. An organisation that predates a template gets the catalog's wording.
/// It goes as its module's sender, but a paused module does not hold it back: these must arrive.
/// </summary>
internal sealed class OneTimeNotices(
    AppDbContext dbContext,
    INotificationChannel channel,
    IOrganisationMessageSender sender,
    EmailSenderResolver senders,
    TimeProvider timeProvider,
    ILogger<OneTimeNotices> logger) : IOneTimeNotices
{
    private const string Mask = "••••••••";

    public async Task<ChannelSendResult> SendAsync(string templateCode, string address, IReadOnlyDictionary<string, string> values, IReadOnlySet<string> secrets, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(values);
        ArgumentNullException.ThrowIfNull(secrets);

        string code = templateCode.Trim().ToLowerInvariant();
        NotificationTemplate? template = await dbContext.NotificationTemplates.AsNoTracking().FirstOrDefaultAsync(row => row.Code == code, cancellationToken);
        TemplateSeed? seed = NotificationTemplateCatalog.Defaults.FirstOrDefault(row => row.Code == code);
        string subjectTemplate = template?.Subject ?? seed?.Subject ?? throw new InvalidOperationException($"There is no {code} template.");
        string bodyTemplate = template?.Body ?? seed!.Body;

        string moduleKey = EmailModules.KeyFor(code);
        Dictionary<string, string> masked = values.ToDictionary(pair => pair.Key, pair => secrets.Contains(pair.Key) ? Mask : pair.Value, StringComparer.Ordinal);
        var record = EmailMessage.Queue(address, TemplateRenderer.Render(subjectTemplate, masked), TemplateRenderer.Render(bodyTemplate, masked), code, moduleKey);
        if (secrets.Count > 0)
        {
            record.MarkMasked();
        }

        dbContext.EmailMessages.Add(record);

        ResolvedSender from = await senders.ResolveAsync(template?.SenderKey ?? moduleKey, cancellationToken);
        OutgoingEmail outgoing = from.Compose(address, TemplateRenderer.Render(subjectTemplate, values), TemplateRenderer.Render(bodyTemplate, values));
        ChannelSendResult result;
        try
        {
            if (await sender.SendEmailAsync(outgoing, from.ConnectionId, cancellationToken) is { } own)
            {
                result = new ChannelSendResult(own.Succeeded, own.Message);
                Record(record, result, from.Describe(own.ConnectionName));
            }
            else
            {
                await channel.SendAsync(OutboundMessage.From(outgoing, sensitive: true), cancellationToken);
                result = new ChannelSendResult(true, "Sent.");
                if (channel.Delivers)
                {
                    record.MarkSent(timeProvider.GetUtcNow().UtcDateTime, from.Describe("the system's sender"));
                }
                else
                {
                    record.MarkLogged("No working mail connection is set for this sender, so the email was not sent.", from.Describe("the server log"));
                }
            }
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            // By type only: an exception's message could quote what it was given.
            logger.LogWarning("A one-time email ({Code}) failed: {Type}", code, exception.GetType().Name);
            result = new ChannelSendResult(false, "The email could not be sent.");
            record.MarkFailed(result.Message);
        }

        await dbContext.SaveChangesAsync(cancellationToken);
        return result;
    }

    private void Record(EmailMessage record, ChannelSendResult result, string sentAs)
    {
        if (result.Succeeded)
        {
            record.MarkSent(timeProvider.GetUtcNow().UtcDateTime, sentAs);
        }
        else
        {
            record.MarkFailed(result.Message, sentAs);
        }
    }
}

internal sealed class Notifier(
    AppDbContext dbContext,
    IEmployeeDirectory employees,
    IEmployeeSeparations contacts,
    IOrganisationMessageSender sender,
    IIntegrationEventPublisher publisher,
    ILogger<Notifier> logger) : INotifier
{
    public async Task NotifyAsync(NotificationRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        string code = request.TemplateCode.Trim().ToLowerInvariant();
        NotificationTemplate? template = await dbContext.NotificationTemplates
            .AsNoTracking()
            .FirstOrDefaultAsync(candidate => candidate.Code == code, cancellationToken);

        if (template is null || !template.IsActive)
        {
            // A switched-off template is the organisation's choice; a missing one means seeding has not run.
            logger.LogInformation("Notification {Template} not sent: the template is {State}.", code, template is null ? "missing" : "inactive");
            return;
        }

        List<Guid> employeeIds = [.. request.Recipients.Where(recipient => recipient.EmployeeId is not null).Select(recipient => recipient.EmployeeId!.Value).Distinct()];
        Dictionary<Guid, EmployeeSummary> people = (await employees.GetManyAsync(employeeIds, cancellationToken))
            .ToDictionary(person => person.Id);

        // What each recipient chose for this kind of notification; nobody's choice silences a mandatory one.
        List<Guid> userIds = [.. request.Recipients.Where(recipient => recipient.UserId is not null).Select(recipient => recipient.UserId!.Value).Distinct()];
        List<NotificationPreference> preferences = NotificationTemplateCatalog.Mandatory.Contains(code) || (userIds.Count == 0 && employeeIds.Count == 0)
            ? []
            : await dbContext.NotificationPreferences.AsNoTracking()
                .Where(preference => preference.EventCode == code
                    && (userIds.Contains(preference.UserId) || (preference.EmployeeId != null && employeeIds.Contains(preference.EmployeeId.Value))))
                .ToListAsync(cancellationToken);

        // Mobile numbers are looked up only when a text message can actually go.
        IReadOnlyDictionary<Guid, PersonalContact> phones = template.SendSms && employeeIds.Count > 0 && await sender.SendsSmsAsync(cancellationToken)
            ? await contacts.PersonalContactsAsync(employeeIds, cancellationToken)
            : new Dictionary<Guid, PersonalContact>();

        foreach (NotificationRecipient recipient in request.Recipients.Distinct())
        {
            EmployeeSummary? person = recipient.EmployeeId is { } id ? people.GetValueOrDefault(id) : null;
            var values = new Dictionary<string, string>(request.Values, StringComparer.Ordinal)
            {
                ["recipientName"] = person?.DisplayName ?? request.Values.GetValueOrDefault("recipientName") ?? "there",
            };

            string subject = TemplateRenderer.Render(template.Subject, values);
            string body = TemplateRenderer.Render(template.Body, values);
            NotificationPreference? choice =
                preferences.FirstOrDefault(preference => recipient.UserId is not null && preference.UserId == recipient.UserId)
                ?? preferences.FirstOrDefault(preference => recipient.EmployeeId is not null && preference.EmployeeId == recipient.EmployeeId);

            if (template.SendInApp && choice?.InAppEnabled != false && (recipient.EmployeeId is not null || recipient.UserId is not null))
            {
                dbContext.InAppNotifications.Add(InAppNotification.Create(recipient.EmployeeId, recipient.UserId, code, subject, body, request.Link));
            }

            string? address = recipient.Email ?? person?.OfficialEmail;
            if (template.SendEmail && choice?.EmailEnabled != false && !string.IsNullOrWhiteSpace(address))
            {
                var email = EmailMessage.Queue(address, subject, body, code, EmailModules.KeyFor(code));
                dbContext.EmailMessages.Add(email);
                publisher.Publish(new EmailQueuedIntegrationEvent(email.Id));
            }

            string? mobile = recipient.EmployeeId is { } phoneOwner ? phones.GetValueOrDefault(phoneOwner)?.MobilePhone : null;
            if (choice?.SmsEnabled != false && !string.IsNullOrWhiteSpace(mobile))
            {
                var sms = SmsMessage.Queue(mobile, body, code);
                dbContext.SmsMessages.Add(sms);
                publisher.Publish(new SmsQueuedIntegrationEvent(sms.Id));
            }
        }
    }
}
