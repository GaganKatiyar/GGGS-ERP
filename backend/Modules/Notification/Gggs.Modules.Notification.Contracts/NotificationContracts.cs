namespace Gggs.Modules.Notification.Contracts;

/// <summary>
/// Someone to notify. An employee is reached in-app and at their official email; a user without an
/// employee record in-app only; a bare address (an invitee) by email only.
/// </summary>
public sealed record NotificationRecipient(Guid? EmployeeId = null, Guid? UserId = null, string? Email = null);

/// <summary>
/// A notification to send: which template, to whom, and the values its placeholders take.
/// <c>{{recipientName}}</c> is filled in per recipient.
/// </summary>
public sealed record NotificationRequest(
    string TemplateCode,
    IReadOnlyList<NotificationRecipient> Recipients,
    IReadOnlyDictionary<string, string> Values,
    string? Link = null);

/// <summary>
/// Sends notifications through the organisation's templates (spec §108). Writes into the caller's unit of
/// work: the in-app rows and queued emails commit with whatever the caller saves next, so a
/// notification never goes out for a change that was rolled back.
/// </summary>
public interface INotifier
{
    Task NotifyAsync(NotificationRequest request, CancellationToken cancellationToken = default);
}

/// <summary>What happened when a message went out through the organisation's own connection.</summary>
public sealed record ChannelSendResult(bool Succeeded, string Message);

/// <summary>
/// An email on its way out through one of the organisation's connections. The sender fields come
/// from the module's sender on the Email senders page; a null one leaves the connection's own.
/// </summary>
public sealed record OutgoingEmail(
    string To,
    string Subject,
    string Body,
    string? HtmlBody = null,
    string? FromName = null,
    string? FromAddress = null,
    string? ReplyTo = null,
    string? Bcc = null);

/// <summary>A connection that can send email, as the Email senders page offers it.</summary>
public sealed record EmailConnectionOption(Guid Id, string Name, string AdapterName, bool IsActive);

/// <summary>The organisation's email connections, and the one Studio's channel route points at, if any.</summary>
public sealed record EmailConnections(Guid? RouteConnectionId, IReadOnlyList<EmailConnectionOption> Options);

/// <summary>What happened to an email sent through a connection, and which connection carried it.</summary>
public sealed record EmailSendResult(bool Succeeded, string Message, string ConnectionName);

/// <summary>
/// The organisation's own way of sending, if it has set one up in Studio. A null result means none
/// is set: email then goes through the system's sender, and text messages do not go at all.
/// </summary>
public interface IOrganisationMessageSender
{
    Task<bool> SendsSmsAsync(CancellationToken cancellationToken = default);

    Task<ChannelSendResult?> SendEmailAsync(string recipient, string subject, string body, CancellationToken cancellationToken = default);

    /// <summary>
    /// Sends through <paramref name="connectionId"/> when it is a switched-on email connection, else through
    /// the channel route's; null when neither is usable.
    /// </summary>
    Task<EmailSendResult?> SendEmailAsync(OutgoingEmail email, Guid? connectionId, CancellationToken cancellationToken = default);

    Task<EmailConnections> EmailConnectionsAsync(CancellationToken cancellationToken = default);

    Task<ChannelSendResult?> SendSmsAsync(string recipient, string text, CancellationToken cancellationToken = default);
}

/// <summary>One marketing email, already personalised: the HTML carries its own footer and links.</summary>
public sealed record MarketingEmail(string To, string Subject, string TextBody, string HtmlBody);

public enum MarketingSendOutcome
{
    /// <summary>Handed to a real mail connection or server.</summary>
    Sent = 1,

    /// <summary>No working mail connection: written to the server log, nothing left the building.</summary>
    NotSent = 2,

    /// <summary>A failure worth trying again (the server was down, a timeout).</summary>
    Failed = 3,

    /// <summary>The address was refused for good (no such mailbox): never try it again.</summary>
    Rejected = 4,
}

public sealed record MarketingSendResult(MarketingSendOutcome Outcome, string Message);

/// <summary>Who marketing email comes from, as the Marketing sender on the Email senders page says.</summary>
public sealed record MarketingSender(string? FromName, string? FromAddress, string? ReplyTo, bool Delivers, bool IsPaused);

/// <summary>
/// Sends marketing email one message at a time, straight away, through the Marketing sender. Not the
/// notification queue: a campaign keeps its own list of recipients and what happened to each.
/// </summary>
public interface IMarketingEmailSender
{
    Task<MarketingSender> SenderAsync(CancellationToken cancellationToken = default);

    Task<MarketingSendResult> SendAsync(MarketingEmail email, CancellationToken cancellationToken = default);
}

/// <summary>
/// An email sent once and straight away, for what must not wait in a queue or stay in a record: the
/// stored copy has the secret values masked, and nothing logs them. Worker host only.
/// </summary>
public interface IOneTimeNotices
{
    Task<ChannelSendResult> SendAsync(string templateCode, string address, IReadOnlyDictionary<string, string> values, IReadOnlySet<string> secrets, CancellationToken cancellationToken = default);
}

/// <summary>Template codes other modules send. Released contract: add freely, never rename.</summary>
public static class NotificationTemplates
{
    public const string WorkflowTaskAssigned = "workflow.task-assigned";
    public const string WorkflowTaskEscalated = "workflow.task-escalated";
    public const string WorkflowApproved = "workflow.approved";
    public const string WorkflowRejected = "workflow.rejected";
    public const string WorkflowSentBack = "workflow.sent-back";
    public const string UserInvited = "identity.user-invited";
    public const string PolicyPublished = "policy.published";
    public const string DocumentSignatureRequested = "document.signature-requested";
    public const string ContractRenewalDue = "contract.renewal-due";
    public const string ProjectTeamAdded = "project.team-added";
    public const string ProjectTaskAssigned = "project.task-assigned";
    public const string ResourceTransferDecided = "resource.transfer-decided";
    public const string PayslipPublished = "payroll.payslip-published";
    public const string ComplianceFilingDue = "compliance.filing-due";
    public const string ComplianceRegistrationExpiring = "compliance.registration-expiring";
    public const string CompensationRevisionDecided = "compensation.revision-decided";
    public const string BenefitEnrollmentDecided = "benefit.enrollment-decided";
    public const string ProjectBudgetAlert = "project.budget-alert";
    public const string ProjectCapAlert = "project.cap-alert";

    public const string ProjectSlaBreached = "project.sla-breached";

    public const string ProjectTaskMentioned = "project.task-mentioned";

    public const string ProjectTaskCommented = "project.task-commented";
    public const string InterviewScheduled = "recruitment.interview-scheduled";
    public const string ReferralUpdate = "recruitment.referral-update";
    public const string OfferSent = "recruitment.offer-sent";
    public const string OfferResponded = "recruitment.offer-responded";
    public const string OfferReminder = "recruitment.offer-reminder";
    public const string OfferExpired = "recruitment.offer-expired";
    public const string OnboardingTaskAssigned = "onboarding.task-assigned";
    public const string OnboardingTaskOverdue = "onboarding.task-overdue";
    public const string OnboardingWelcome = "onboarding.welcome";
    public const string ReviewCycleLaunched = "performance.cycle-launched";
    public const string FeedbackRequested = "performance.feedback-requested";
    public const string ReviewSubmitted = "performance.review-submitted";
    public const string ReviewDue = "performance.review-due";
    public const string ReviewReleased = "performance.review-released";
    public const string PipStarted = "performance.pip-started";
    public const string LearningAssigned = "learning.assigned";
    public const string LearningOverdue = "learning.overdue";
    public const string CertificationExpiring = "learning.certification-expiring";
    public const string PromotionDecided = "career.promotion-decided";
    public const string Recognized = "reward.recognized";
    public const string RedemptionUpdate = "reward.redemption-update";
    public const string PointsExpiring = "reward.points-expiring";
    public const string SurveyOpened = "engagement.survey-opened";
    public const string BirthdayWish = "engagement.birthday-wish";
    public const string BirthdayManagerNotice = "engagement.birthday-manager";
    public const string AnniversaryWish = "engagement.anniversary-wish";
    public const string AnniversaryManagerNotice = "engagement.anniversary-manager";
    public const string TicketUpdate = "helpdesk.ticket-update";
    public const string TicketAssigned = "helpdesk.ticket-assigned";
    public const string TicketSlaBreached = "helpdesk.sla-breached";
    public const string TicketApprovalRequested = "helpdesk.approval-requested";
    public const string TicketCcUpdate = "helpdesk.ticket-cc-update";
    public const string AssetAssigned = "asset.assigned";
    public const string BookingSubmitted = "sales.booking-submitted";
    public const string BookingDecided = "sales.booking-decided";
    public const string ProjectAssigned = "project.assigned";

    /// <summary>A project manager raised a milestone or period for billing: to the billing approvers.</summary>
    public const string ProjectBillingRaised = "project.billing-raised";

    /// <summary>The billing approver approved, returned or rejected it: to the project manager who raised it.</summary>
    public const string ProjectBillingDecided = "project.billing-decided";

    /// <summary>Approved billing waiting for an invoice: to the accounts team.</summary>
    public const string ProjectBillingToInvoice = "project.billing-to-invoice";

    /// <summary>The invoice itself, emailed to the customer's billing contacts.</summary>
    public const string ProjectInvoiceToCustomer = "project.invoice-to-customer";

    /// <summary>An invoice went to the customer: to the project manager and account manager.</summary>
    public const string ProjectInvoiceSent = "project.invoice-sent";

    /// <summary>A payment, write-off or dispute on an invoice: to the project manager, account manager and dispute owner.</summary>
    public const string ProjectInvoiceCollection = "project.invoice-collection";

    /// <summary>Project check-ins: a reminder, a review, missed check-ins or reviews waiting.</summary>
    public const string ProjectCheckIn = "project.check-in";
    public const string ExpenseDecided = "expense.decided";
    public const string LoanUpdate = "loan.update";
    public const string ResignationSubmitted = "separation.resignation-submitted";
    public const string ClearanceAssigned = "separation.clearance-assigned";
    public const string OffboardingTaskAssigned = "separation.offboarding-task-assigned";
    public const string OffboardingTaskOverdue = "separation.offboarding-task-overdue";
    public const string ShowCauseIssued = "separation.show-cause-issued";
    public const string ShowCauseReplied = "separation.show-cause-replied";
    public const string AbsenceAlert = "separation.absence-alert";
    public const string AbsenceNotice = "separation.absence-notice";
    public const string ExitProposed = "separation.exit-proposed";
    public const string SettlementOverdue = "separation.settlement-overdue";
    public const string ReportDigest = "insight.report-digest";
    public const string AccountCreated = "identity.account-created";
    public const string PasswordResetRequested = "identity.password-reset-requested";
    public const string PasswordResetCompleted = "identity.password-reset-completed";
}
