using System.Globalization;
using System.Net;
using System.Net.Mail;
using System.Security.Cryptography;
using System.Text;
using Gggs.BuildingBlocks.Domain.Exceptions;
using Gggs.BuildingBlocks.Files;
using Gggs.BuildingBlocks.Installation;
using Gggs.BuildingBlocks.Security;
using Gggs.Data;
using Gggs.Modules.Documents.Contracts;
using Gggs.Modules.Employee.Contracts;
using Gggs.Modules.Notification.Contracts;
using Gggs.Modules.Organization.Contracts;
using Gggs.Modules.Payroll.Contracts;
using Gggs.Modules.Recruitment.Domain;
using Gggs.Modules.Recruitment.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace Gggs.Modules.Recruitment.Application;

/// <summary>
/// Sends an offer to the candidate. <c>MarkOnly</c> records that it went out some other way and emails
/// nothing; otherwise the email goes to <c>To</c> (the candidate's address when empty) and every
/// <c>Cc</c> address, with the standard subject and message where those are left empty.
/// </summary>
public sealed record SendOfferBody(string? To, IReadOnlyList<string>? Cc, string? Subject, string? Message, bool MarkOnly = false);

/// <summary>What the send form starts from: the candidate's address and the standard subject and message.</summary>
public sealed record OfferEmailDraft(string To, string Subject, string Message);

/// <summary>An offer as its candidate sees it through their link - no internal notes, budget or approvals.</summary>
public sealed record PublicOffer(
    string CompanyName,
    string CandidateName,
    string Number,
    string Designation,
    string? Department,
    string? Location,
    DateOnly JoiningDate,
    decimal AnnualCtc,
    string Currency,
    DateOnly? ExpiresOn,
    OfferStatus Status,
    string? LetterFileName,
    bool LetterIsPage,
    bool CanRespond,
    DateTime? RespondedDate,
    string? ResponseName,
    decimal? MonthlyGross,
    IReadOnlyList<SalaryLine>? Breakup,
    bool HasSignedCopy);

/// <summary>The candidate's answer through their link; the typed full name stands as their signature.</summary>
public sealed record PublicResponseBody(bool Accepted, string? FullName, string? Reason);

/// <summary>
/// An offer's letter and how it reaches the candidate: filled in from the Offer letter template (or
/// uploaded as made elsewhere), emailed with a private link, and read and answered on a public page
/// that needs no account. The link's token is the only credential, so only its hash is kept.
/// </summary>
internal sealed class OfferLetterService(
    AppDbContext dbContext,
    RecruitmentAccess access,
    OfferService offers,
    IFileStorage files,
    ILetterTemplates letters,
    IOrgStructure organization,
    IEmployeeDirectory employees,
    IOrganisation organisation,
    IOptions<InstallationOptions> installation,
    INotifier notifier,
    IOrganisationClock clock,
    IPayrollSalaries salaries,
    ISensitiveDataProtector protector,
    ILogger<OfferLetterService> logger,
    TimeProvider timeProvider)
{
    public const string LetterTemplateCode = "OFFER_LETTER";

    /// <summary>How long an emailed link keeps working.</summary>
    public static readonly TimeSpan LinkLifetime = TimeSpan.FromDays(60);

    /// <summary>How many days before an offer expires its candidate is reminded.</summary>
    public const int ReminderLeadDays = 2;

    private const long MaxLetterBytes = 10 * 1024 * 1024;

    private DateTime Now => timeProvider.GetUtcNow().UtcDateTime;

    // ----- Recruiter side -----------------------------------------------------------------------

    public async Task<OfferItem> GenerateLetterAsync(Guid id, CancellationToken cancellationToken)
    {
        Offer offer = await ManagedAsync(id, cancellationToken);
        Candidate candidate = await dbContext.Candidates.AsNoTracking().FirstAsync(row => row.Id == offer.CandidateId, cancellationToken);
        Requisition requisition = await dbContext.Requisitions.AsNoTracking().FirstAsync(row => row.Id == offer.RequisitionId, cancellationToken);
        RenderedLetter letter = await letters.RenderAsync(LetterTemplateCode, await LetterValuesAsync(offer, candidate, requisition, cancellationToken), cancellationToken)
            ?? throw new DomainRuleException("TEMPLATE_MISSING", "There is no active Offer letter template. Add one under Documents › Letter templates, or upload the letter instead.");

        string html = letter.Html;
        if (await BreakupAsync(offer, cancellationToken) is { } breakup)
        {
            html = BeforeBodyEnd(html, AnnexureHtml(offer, breakup));
        }

        string name = RecruitmentFiles.SafeName($"Offer letter {offer.Number} {candidate.FullName}.html", "offer-letter.html");
        await using var content = new MemoryStream(Encoding.UTF8.GetBytes(html));
        await StoreAsync(offer, content, name, OfferLetterSource.Generated, cancellationToken);
        return await offers.OfferAsync(id, cancellationToken);
    }

    public async Task<OfferItem> UploadLetterAsync(Guid id, Stream content, string fileName, long length, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(content);
        Offer offer = await ManagedAsync(id, cancellationToken);
        string name = RecruitmentFiles.SafeName(fileName, "offer-letter.pdf");
        if (Path.GetExtension(name).ToLowerInvariant() is not (".pdf" or ".docx"))
        {
            throw new DomainRuleException("OFFER_LETTER_TYPE", "Upload the offer letter as a PDF or Word (.docx) file.");
        }

        if (length <= 0 || length > MaxLetterBytes)
        {
            throw new DomainRuleException("OFFER_LETTER_SIZE", "The offer letter must be smaller than 10 MB.");
        }

        await StoreAsync(offer, content, name, OfferLetterSource.Uploaded, cancellationToken);
        return await offers.OfferAsync(id, cancellationToken);
    }

    public async Task<(Stream Content, string FileName, string ContentType)> LetterAsync(Guid id, CancellationToken cancellationToken)
    {
        Offer offer = await dbContext.Offers.AsNoTracking().FirstOrDefaultAsync(row => row.Id == id, cancellationToken) ?? throw new NotFoundException(nameof(Offer), id);
        await access.EnsureRequisitionAsync(offer.RequisitionId, Permissions.Recruitment.OfferView, cancellationToken);
        return await OpenLetterAsync(offer, cancellationToken);
    }

    /// <summary>A signed copy of an accepted offer, for a candidate who accepted on paper or by email.</summary>
    public async Task<OfferItem> UploadSignedCopyAsync(Guid id, Stream content, string fileName, long length, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(content);
        Offer offer = await ManagedAsync(id, cancellationToken);
        string name = RecruitmentFiles.SafeName(fileName, "signed-offer.pdf");
        if (Path.GetExtension(name).ToLowerInvariant() is not (".pdf" or ".docx" or ".jpg" or ".jpeg" or ".png"))
        {
            throw new DomainRuleException("OFFER_LETTER_TYPE", "Upload the signed copy as a PDF, Word (.docx) or image (JPG, PNG) file.");
        }

        if (length <= 0 || length > MaxLetterBytes)
        {
            throw new DomainRuleException("OFFER_LETTER_SIZE", "The signed copy must be smaller than 10 MB.");
        }

        StoredFile stored = await SaveFileAsync(offer, content, name, cancellationToken);
        offer.AttachSignedCopy(stored.StorageKey, name, Now);
        await dbContext.SaveChangesAsync(cancellationToken);
        return await offers.OfferAsync(id, cancellationToken);
    }

    public async Task<(Stream Content, string FileName, string ContentType)> SignedCopyAsync(Guid id, CancellationToken cancellationToken)
    {
        Offer offer = await dbContext.Offers.AsNoTracking().FirstOrDefaultAsync(row => row.Id == id, cancellationToken) ?? throw new NotFoundException(nameof(Offer), id);
        await access.EnsureRequisitionAsync(offer.RequisitionId, Permissions.Recruitment.OfferView, cancellationToken);
        return await OpenSignedCopyAsync(offer, cancellationToken);
    }

    public async Task<OfferEmailDraft> EmailDraftAsync(Guid id, CancellationToken cancellationToken)
    {
        Offer offer = await ManagedAsync(id, cancellationToken);
        Candidate candidate = await dbContext.Candidates.AsNoTracking().FirstAsync(row => row.Id == offer.CandidateId, cancellationToken);
        string company = (await organisation.GetAsync(cancellationToken)).Name;
        return new OfferEmailDraft(candidate.Email, DefaultSubject(offer, company), DefaultMessage(offer, company));
    }

    public async Task<OfferItem> SendAsync(Guid id, SendOfferBody? body, CancellationToken cancellationToken)
    {
        Offer offer = await ManagedAsync(id, cancellationToken);
        if (body is null || body.MarkOnly)
        {
            offer.Send(Now);
            await dbContext.SaveChangesAsync(cancellationToken);
            return await offers.OfferAsync(id, cancellationToken);
        }

        Candidate candidate = await dbContext.Candidates.AsNoTracking().FirstAsync(row => row.Id == offer.CandidateId, cancellationToken);
        string to = Address(string.IsNullOrWhiteSpace(body.To) ? candidate.Email : body.To);
        List<string> cc = [.. (body.Cc ?? []).Where(address => !string.IsNullOrWhiteSpace(address)).Select(Address)
            .Where(address => !string.Equals(address, to, StringComparison.OrdinalIgnoreCase)).Distinct(StringComparer.OrdinalIgnoreCase)];
        if (cc.Count > 10)
        {
            throw new DomainRuleException("OFFER_EMAIL_CC", "Copy the email to at most ten people.");
        }

        string baseUrl = installation.Value.PublicUrl.TrimEnd('/');
        if (baseUrl.Length == 0)
        {
            throw new DomainRuleException("PUBLIC_URL_MISSING", "This installation has no public address (Gggs:Installation:PublicUrl), so the email could not link to the offer.");
        }

        string token = Base64Url(RandomNumberGenerator.GetBytes(32));
        DateTime linkExpires = Now.Add(LinkLifetime);
        offer.SendTo(to, Hash(token), protector.ProtectText(SensitiveDataPurposes.OfferLink, token), linkExpires, Now);

        string company = (await organisation.GetAsync(cancellationToken)).Name;
        string subject = string.IsNullOrWhiteSpace(body.Subject) ? DefaultSubject(offer, company) : body.Subject.Trim();
        string message = string.IsNullOrWhiteSpace(body.Message) ? DefaultMessage(offer, company) : body.Message.Trim();
        await notifier.NotifyAsync(
            new NotificationRequest(
                NotificationTemplates.OfferSent,
                [.. new[] { to }.Concat(cc).Select(address => new NotificationRecipient(Email: address))],
                new Dictionary<string, string>
                {
                    ["recipientName"] = candidate.FirstName,
                    ["candidateName"] = candidate.FullName,
                    ["subject"] = subject.Length > 200 ? subject[..200] : subject,
                    ["message"] = message.Length > 4000 ? message[..4000] : message,
                    ["offerLink"] = $"{baseUrl}/offer/{token}",
                    ["linkExpires"] = LongDate(DateOnly.FromDateTime(linkExpires)),
                    ["companyName"] = company,
                    ["designation"] = offer.Designation,
                    ["offerNumber"] = offer.Number,
                }),
            cancellationToken);
        await dbContext.SaveChangesAsync(cancellationToken);
        return await offers.OfferAsync(id, cancellationToken);
    }

    // ----- Candidate side (anonymous: the token is the credential) ------------------------------

    public async Task<PublicOffer> PublicOfferAsync(string token, CancellationToken cancellationToken)
    {
        Offer offer = await ByTokenAsync(token, cancellationToken);
        if (offer.ViewedDate is null)
        {
            offer.Viewed(Now);
            await dbContext.SaveChangesAsync(cancellationToken);
        }

        return await PublicViewAsync(offer, cancellationToken);
    }

    public async Task<(Stream Content, string FileName, string ContentType)> PublicLetterAsync(string token, CancellationToken cancellationToken)
    {
        Offer offer = await ByTokenAsync(token, cancellationToken);
        if (offer.Status == OfferStatus.Withdrawn)
        {
            throw new NotFoundException("Offer letter", offer.Id);
        }

        return await OpenLetterAsync(offer, cancellationToken);
    }

    public async Task<(Stream Content, string FileName, string ContentType)> PublicSignedCopyAsync(string token, CancellationToken cancellationToken)
        => await OpenSignedCopyAsync(await ByTokenAsync(token, cancellationToken), cancellationToken);

    public async Task<PublicOffer> PublicRespondAsync(string token, PublicResponseBody body, string? ipAddress, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(body);
        Offer offer = await ByTokenAsync(token, cancellationToken);
        if (string.IsNullOrWhiteSpace(body.FullName))
        {
            throw new DomainRuleException("OFFER_RESPONSE_NAME", "Type your full name to confirm your answer.");
        }

        if (offer.Status != OfferStatus.Sent)
        {
            throw new DomainRuleException("OFFER_STATE", offer.Status switch
            {
                OfferStatus.Accepted => "You have already accepted this offer.",
                OfferStatus.Declined => "You have already declined this offer.",
                OfferStatus.Withdrawn => "This offer has been withdrawn.",
                OfferStatus.Expired => "This offer has expired.",
                _ => "This offer cannot be answered just now.",
            });
        }

        string? reason = string.IsNullOrWhiteSpace(body.Reason) ? null : body.Reason.Trim();
        await offers.RespondAsync(offer, new RespondBody(body.Accepted, reason), null, cancellationToken);
        offer.NoteResponder(body.FullName, ipAddress);

        Candidate candidate = await dbContext.Candidates.AsNoTracking().FirstAsync(row => row.Id == offer.CandidateId, cancellationToken);
        if (body.Accepted)
        {
            await SignAsync(offer, candidate, cancellationToken);
        }

        Requisition requisition = await dbContext.Requisitions.AsNoTracking().FirstAsync(row => row.Id == offer.RequisitionId, cancellationToken);
        await notifier.NotifyAsync(
            new NotificationRequest(
                NotificationTemplates.OfferResponded,
                Recruiters(offer, requisition),
                new Dictionary<string, string>
                {
                    ["candidateName"] = candidate.FullName,
                    ["decision"] = body.Accepted ? "accepted" : "declined",
                    ["offerNumber"] = offer.Number,
                    ["designation"] = offer.Designation,
                    ["reasonNote"] = body.Accepted || reason is null ? string.Empty : $". Reason: {reason}",
                },
                $"/recruitment/applications/{offer.ApplicationId}"),
            cancellationToken);
        await dbContext.SaveChangesAsync(cancellationToken);
        return await PublicViewAsync(offer, cancellationToken);
    }

    // ----- Daily sweep --------------------------------------------------------------------------

    /// <summary>
    /// Expires sent offers left unanswered past their expiry date, telling whoever made them, and reminds
    /// candidates whose emailed offer expires within <see cref="ReminderLeadDays"/> days - once per send.
    /// </summary>
    public async Task<(int Expired, int Reminded)> SweepAsync(CancellationToken cancellationToken)
    {
        DateOnly today = await clock.TodayAsync(cancellationToken);
        DateOnly horizon = today.AddDays(ReminderLeadDays);
        List<Offer> sent = await dbContext.Offers.Where(row => row.Status == OfferStatus.Sent && row.ExpiresOn != null && row.ExpiresOn <= horizon).ToListAsync(cancellationToken);
        if (sent.Count == 0)
        {
            return (0, 0);
        }

        List<Guid> candidateIds = [.. sent.Select(row => row.CandidateId).Distinct()];
        List<Guid> requisitionIds = [.. sent.Select(row => row.RequisitionId).Distinct()];
        Dictionary<Guid, Candidate> candidates = await dbContext.Candidates.AsNoTracking().Where(row => candidateIds.Contains(row.Id)).ToDictionaryAsync(row => row.Id, cancellationToken);
        Dictionary<Guid, Requisition> requisitions = await dbContext.Requisitions.AsNoTracking().Where(row => requisitionIds.Contains(row.Id)).ToDictionaryAsync(row => row.Id, cancellationToken);
        string company = (await organisation.GetAsync(cancellationToken)).Name;
        string baseUrl = installation.Value.PublicUrl.TrimEnd('/');

        int expired = 0;
        int reminded = 0;
        foreach (Offer offer in sent)
        {
            Candidate candidate = candidates[offer.CandidateId];
            if (offer.ExpireIfDue(today))
            {
                expired++;
                await notifier.NotifyAsync(
                    new NotificationRequest(
                        NotificationTemplates.OfferExpired,
                        Recruiters(offer, requisitions[offer.RequisitionId]),
                        new Dictionary<string, string>
                        {
                            ["candidateName"] = candidate.FullName,
                            ["offerNumber"] = offer.Number,
                            ["designation"] = offer.Designation,
                            ["expiresOn"] = LongDate(offer.ExpiresOn!.Value),
                        },
                        $"/recruitment/applications/{offer.ApplicationId}"),
                    cancellationToken);
                continue;
            }

            if (baseUrl.Length == 0 || !offer.NeedsReminder(today, ReminderLeadDays, Now))
            {
                continue;
            }

            string? token = Unseal(offer);
            if (token is null)
            {
                // Sent before links were kept, or by keys since replaced: a fresh link, which retires the old one.
                token = Base64Url(RandomNumberGenerator.GetBytes(32));
                offer.SendTo(offer.SentToEmail!, Hash(token), protector.ProtectText(SensitiveDataPurposes.OfferLink, token), offer.LinkExpiresDate!.Value, offer.SentDate ?? Now);
            }

            await notifier.NotifyAsync(
                new NotificationRequest(
                    NotificationTemplates.OfferReminder,
                    [new NotificationRecipient(Email: offer.SentToEmail)],
                    new Dictionary<string, string>
                    {
                        ["recipientName"] = candidate.FirstName,
                        ["candidateName"] = candidate.FullName,
                        ["designation"] = offer.Designation,
                        ["offerNumber"] = offer.Number,
                        ["expiresOn"] = LongDate(offer.ExpiresOn!.Value),
                        ["offerLink"] = $"{baseUrl}/offer/{token}",
                        ["companyName"] = company,
                    }),
                cancellationToken);
            offer.RecordReminder(Now);
            reminded++;
        }

        await dbContext.SaveChangesAsync(cancellationToken);
        return (expired, reminded);
    }

    // ----- Internals ----------------------------------------------------------------------------

    /// <summary>Whoever made the offer, and the requisition's hiring manager and recruiter.</summary>
    private static List<NotificationRecipient> Recruiters(Offer offer, Requisition requisition)
    {
        List<NotificationRecipient> recipients = [new(UserId: offer.CreatedBy)];
        recipients.AddRange(new[] { requisition.HiringManagerEmployeeId, requisition.RecruiterEmployeeId }.OfType<Guid>().Distinct().Select(employee => new NotificationRecipient(EmployeeId: employee)));
        return recipients;
    }

    private string? Unseal(Offer offer)
    {
        if (offer.LinkTokenSealed is not { } sealedToken)
        {
            return null;
        }

        try
        {
            string token = protector.RevealText(SensitiveDataPurposes.OfferLink, sealedToken);
            return Hash(token) == offer.LinkTokenHash ? token : null;
        }
        catch (CryptographicException exception)
        {
            logger.LogWarning(exception, "The link of offer {OfferNumber} could not be read back; a new one will be sent.", offer.Number);
            return null;
        }
    }

    /// <summary>
    /// Keeps the accepted offer as signed: an HTML letter with the acceptance added at its foot, or, for
    /// an uploaded letter, an acceptance page naming the letter and its fingerprint.
    /// </summary>
    private async Task SignAsync(Offer offer, Candidate candidate, CancellationToken cancellationToken)
    {
        string? letterHtml = null;
        string? fingerprint = null;
        if (offer.LetterStorageKey is { } key)
        {
            await using Stream letter = await files.OpenReadAsync(key, cancellationToken);
            using var buffer = new MemoryStream();
            await letter.CopyToAsync(buffer, cancellationToken);
            fingerprint = Convert.ToHexStringLower(SHA256.HashData(buffer.ToArray()));
            if (IsPage(offer.LetterFileName))
            {
                letterHtml = Encoding.UTF8.GetString(buffer.ToArray());
            }
        }

        string company = (await organisation.GetAsync(cancellationToken)).Name;
        string signedAt = await clock.FormatAsync(offer.RespondedDate ?? Now, cancellationToken: cancellationToken);
        string acceptance = AcceptanceHtml(offer, signedAt, fingerprint);
        string page = letterHtml is not null
            ? BeforeBodyEnd(letterHtml, acceptance)
            : $"<!doctype html><html><head><meta charset=\"utf-8\"><title>{E($"Acceptance of offer {offer.Number}")}</title></head><body>"
                + $"<h1>{E(company)}</h1><h2>Acceptance of offer {E(offer.Number)}</h2>"
                + $"<p>{E(candidate.FullName)} - {E(offer.Designation)}, joining on {E(LongDate(offer.JoiningDate))}, at an annual CTC of {E(Money(offer.AnnualCtc, offer.Currency))}.</p>"
                + acceptance + "</body></html>";

        string name = RecruitmentFiles.SafeName($"Signed offer {offer.Number} {candidate.FullName}.html", "signed-offer.html");
        await using var content = new MemoryStream(Encoding.UTF8.GetBytes(page));
        StoredFile stored = await SaveFileAsync(offer, content, name, cancellationToken);
        offer.AttachSignedCopy(stored.StorageKey, name, Now);
    }

    private static string AcceptanceHtml(Offer offer, string signedAt, string? fingerprint)
        => "<section style=\"margin-top:2rem;padding:1rem 1.25rem;border:2px solid #1a7f37;border-radius:6px;page-break-inside:avoid\">"
            + "<h2 style=\"margin-top:0\">Acceptance</h2>"
            + $"<p>I, <strong>{E(offer.ResponseName ?? string.Empty)}</strong>, accept this offer on the terms set out in it.</p>"
            + "<table style=\"border-collapse:collapse\">"
            + Row("Signed (typed name)", offer.ResponseName ?? string.Empty)
            + Row("Date and time", signedAt)
            + Row("From address", offer.ResponseIp ?? "not known")
            + Row("Offer", offer.Number)
            + (offer.LetterFileName is { } letter ? Row("Letter", fingerprint is null ? letter : $"{letter} (SHA-256 {fingerprint})") : string.Empty)
            + "</table>"
            + $"<p style=\"font-size:.85em;color:#555\">Accepted online through the private offer link emailed to {E(offer.SentToEmail ?? "the candidate")}. The typed name stands as the candidate's signature.</p>"
            + "</section>";

    /// <summary>Annexure A: the CTC laid out on the salary structure the hire will record it on.</summary>
    private static string AnnexureHtml(Offer offer, SalaryBreakup breakup)
    {
        var html = new StringBuilder();
        html.Append("<section style=\"page-break-before:always;margin-top:2rem\">")
            .Append("<h2>Annexure A: Salary breakup</h2>")
            .Append(CultureInfo.InvariantCulture, $"<p>Annual cost to company: <strong>{E(Money(offer.AnnualCtc, offer.Currency))}</strong></p>")
            .Append("<table style=\"border-collapse:collapse;width:100%;max-width:40rem\"><thead><tr>")
            .Append("<th style=\"text-align:left;border-bottom:2px solid #333;padding:.35rem .5rem\">Component</th>")
            .Append("<th style=\"text-align:right;border-bottom:2px solid #333;padding:.35rem .5rem\">Monthly</th>")
            .Append("<th style=\"text-align:right;border-bottom:2px solid #333;padding:.35rem .5rem\">Annual</th></tr></thead><tbody>");
        foreach ((string kind, string heading) in AnnexureGroups)
        {
            List<SalaryLine> lines = [.. breakup.Lines.Where(line => line.Kind == kind && line.Annual != 0)];
            if (lines.Count == 0)
            {
                continue;
            }

            html.Append(CultureInfo.InvariantCulture, $"<tr><td colspan=\"3\" style=\"padding:.6rem .5rem .2rem;font-weight:600\">{E(heading)}</td></tr>");
            foreach (SalaryLine line in lines)
            {
                html.Append(AmountRow(line.Name, line.Monthly, line.Annual, offer.Currency, bold: false));
            }

            if (kind == "Earning")
            {
                html.Append(AmountRow("Gross salary", breakup.MonthlyGross, breakup.MonthlyGross * 12, offer.Currency, bold: true));
            }
        }

        html.Append(AmountRow("Total cost to company", Math.Round(offer.AnnualCtc / 12, 2), offer.AnnualCtc, offer.Currency, bold: true))
            .Append("</tbody></table>")
            .Append("<p style=\"font-size:.85em;color:#555\">Employee provident fund, professional tax and income tax are deducted from the gross salary as applicable. Amounts are rounded and follow the rules in force when they are paid.</p>")
            .Append("</section>");
        return html.ToString();
    }

    private static readonly (string Kind, string Heading)[] AnnexureGroups =
    [
        ("Earning", "Earnings"),
        ("Reimbursement", "Reimbursements"),
        ("Perquisite", "Benefits"),
        ("EmployerContribution", "Employer contributions"),
    ];

    private static string AmountRow(string name, decimal monthly, decimal annual, string currency, bool bold)
    {
        string weight = bold ? "font-weight:600;border-top:1px solid #999;" : string.Empty;
        return $"<tr><td style=\"{weight}padding:.25rem .5rem\">{E(name)}</td>"
            + $"<td style=\"{weight}padding:.25rem .5rem;text-align:right\">{E(Money(Math.Round(monthly, 0), currency))}</td>"
            + $"<td style=\"{weight}padding:.25rem .5rem;text-align:right\">{E(Money(Math.Round(annual, 0), currency))}</td></tr>";
    }

    private static string Row(string label, string value)
        => $"<tr><td style=\"padding:.2rem 1rem .2rem 0;color:#555\">{E(label)}</td><td style=\"padding:.2rem 0\">{E(value)}</td></tr>";

    private static string E(string value) => WebUtility.HtmlEncode(value);

    /// <summary>Puts a block at the end of a page's body, or at the end when it has none.</summary>
    private static string BeforeBodyEnd(string page, string block)
    {
        int end = page.LastIndexOf("</body>", StringComparison.OrdinalIgnoreCase);
        return end < 0 ? page + block : page.Insert(end, block);
    }

    private async Task<SalaryBreakup?> BreakupAsync(Offer offer, CancellationToken cancellationToken)
        => string.Equals(offer.Currency, "INR", StringComparison.OrdinalIgnoreCase)
            ? await salaries.BreakupAsync(offer.AnnualCtc, null, offer.JoiningDate, cancellationToken)
            : null;

    private async Task<Offer> ManagedAsync(Guid id, CancellationToken cancellationToken)
    {
        Offer offer = await dbContext.Offers.FirstOrDefaultAsync(row => row.Id == id, cancellationToken) ?? throw new NotFoundException(nameof(Offer), id);
        await access.EnsureRequisitionAsync(offer.RequisitionId, Permissions.Recruitment.OfferManage, cancellationToken);
        return offer;
    }

    /// <summary>The offer whose current link this is. Unknown, replaced and expired links all look the same: not found.</summary>
    private async Task<Offer> ByTokenAsync(string token, CancellationToken cancellationToken)
    {
        Offer? offer = null;
        if (!string.IsNullOrWhiteSpace(token) && token.Length is > 20 and < 100)
        {
            string hash = Hash(token.Trim());
            offer = await dbContext.Offers.FirstOrDefaultAsync(row => row.LinkTokenHash == hash, cancellationToken);
        }

        return offer is not null && offer.LinkWorks(Now) ? offer : throw new NotFoundException(nameof(Offer), token);
    }

    private async Task StoreAsync(Offer offer, Stream content, string name, OfferLetterSource source, CancellationToken cancellationToken)
    {
        StoredFile stored = await SaveFileAsync(offer, content, name, cancellationToken);
        offer.AttachLetter(stored.StorageKey, name, source, Now);
        await dbContext.SaveChangesAsync(cancellationToken);
    }

    // Storage keys allow no spaces; the readable name is kept on the offer.
    private Task<StoredFile> SaveFileAsync(Offer offer, Stream content, string name, CancellationToken cancellationToken)
        => files.SaveAsync(
            new FileToStore { Content = content, RelativeKey = $"recruitment/offers/{offer.Id:N}/{Guid.NewGuid():N}{Path.GetExtension(name).ToLowerInvariant()}", ContentType = ContentTypeOf(name) },
            cancellationToken);

    private async Task<(Stream Content, string FileName, string ContentType)> OpenSignedCopyAsync(Offer offer, CancellationToken cancellationToken)
        => offer.SignedCopyStorageKey is { } key && offer.SignedCopyFileName is { } name
            ? (await files.OpenReadAsync(key, cancellationToken), name, ContentTypeOf(name))
            : throw new NotFoundException("Signed offer", offer.Id);

    internal static bool IsPage(string? fileName) => fileName is not null && Path.GetExtension(fileName).Equals(".html", StringComparison.OrdinalIgnoreCase);

    private async Task<(Stream Content, string FileName, string ContentType)> OpenLetterAsync(Offer offer, CancellationToken cancellationToken)
        => offer.LetterStorageKey is { } key && offer.LetterFileName is { } name
            ? (await files.OpenReadAsync(key, cancellationToken), name, ContentTypeOf(name))
            : throw new NotFoundException("Offer letter", offer.Id);

    private async Task<PublicOffer> PublicViewAsync(Offer offer, CancellationToken cancellationToken)
    {
        Candidate candidate = await dbContext.Candidates.AsNoTracking().FirstAsync(row => row.Id == offer.CandidateId, cancellationToken);
        Requisition requisition = await dbContext.Requisitions.AsNoTracking().FirstAsync(row => row.Id == offer.RequisitionId, cancellationToken);
        (string? department, string? location) = await PlaceAsync(requisition, cancellationToken);
        DateOnly today = await clock.TodayAsync(cancellationToken);
        bool withdrawn = offer.Status == OfferStatus.Withdrawn;
        SalaryBreakup? breakup = withdrawn ? null : await BreakupAsync(offer, cancellationToken);
        return new PublicOffer(
            (await organisation.GetAsync(cancellationToken)).Name, candidate.FullName, offer.Number, offer.Designation, department, location, offer.JoiningDate,
            offer.AnnualCtc, offer.Currency, offer.ExpiresOn, offer.Status, withdrawn ? null : offer.LetterFileName,
            !withdrawn && IsPage(offer.LetterFileName),
            offer.Status == OfferStatus.Sent && (offer.ExpiresOn is not { } expires || expires >= today),
            offer.RespondedDate, offer.ResponseName,
            breakup?.MonthlyGross, breakup is null ? null : [.. breakup.Lines.Where(line => line.Annual != 0 && line.Kind != "Deduction")],
            offer.SignedCopyStorageKey is not null);
    }

    private async Task<(string? Department, string? Location)> PlaceAsync(Requisition requisition, CancellationToken cancellationToken)
    {
        string? department = (await organization.GetNamesAsync(OrgUnitKind.Department, [requisition.DepartmentId], cancellationToken)).GetValueOrDefault(requisition.DepartmentId);
        string? location = requisition.LocationId is { } locationId
            ? (await organization.GetNamesAsync(OrgUnitKind.Location, [locationId], cancellationToken)).GetValueOrDefault(locationId)
            : null;
        return (department, location);
    }

    private async Task<Dictionary<string, string>> LetterValuesAsync(Offer offer, Candidate candidate, Requisition requisition, CancellationToken cancellationToken)
    {
        (string? department, string? location) = await PlaceAsync(requisition, cancellationToken);
        string? manager = requisition.HiringManagerEmployeeId is { } managerId ? (await employees.GetAsync(managerId, cancellationToken))?.DisplayName : null;
        string company = (await organisation.GetAsync(cancellationToken)).Name;
        DateOnly today = await clock.TodayAsync(cancellationToken);
        return new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["title"] = $"Offer letter - {candidate.FullName}",
            ["today"] = LongDate(today),
            ["candidateName"] = candidate.FullName,
            ["candidateFirstName"] = candidate.FirstName,
            ["candidateEmail"] = candidate.Email,
            ["designation"] = offer.Designation,
            ["department"] = department ?? "the team",
            ["location"] = location ?? "our office",
            ["companyName"] = company,
            ["joiningDate"] = LongDate(offer.JoiningDate),
            ["annualCtc"] = Money(offer.AnnualCtc, offer.Currency),
            ["currency"] = offer.Currency,
            ["expiresOn"] = offer.ExpiresOn is { } expires ? LongDate(expires) : LongDate(offer.JoiningDate),
            ["reportingManager"] = manager ?? "your reporting manager",
            ["offerNumber"] = offer.Number,
            ["jobTitle"] = requisition.Title,
        };
    }

    private static string DefaultSubject(Offer offer, string company) => $"Offer of employment from {company}: {offer.Designation}";

    private static string DefaultMessage(Offer offer, string company)
        => $"we are delighted to offer you the position of {offer.Designation} at {company}, joining on {LongDate(offer.JoiningDate)}."
            + (offer.ExpiresOn is { } expires ? $" Please let us know your decision by {LongDate(expires)}." : string.Empty);

    private static string LongDate(DateOnly day) => day.ToString("d MMMM yyyy", CultureInfo.InvariantCulture);

    /// <summary>Rupees grouped the Indian way (₹2,50,000); any other currency by its code.</summary>
    internal static string Money(decimal amount, string currency)
        => string.Equals(currency, "INR", StringComparison.OrdinalIgnoreCase)
            ? "₹" + amount.ToString("#,0.##", CultureInfo.GetCultureInfo("en-IN"))
            : $"{currency.ToUpperInvariant()} {amount.ToString("#,0.##", CultureInfo.InvariantCulture)}";

    private static string ContentTypeOf(string name)
        => Path.GetExtension(name).Equals(".html", StringComparison.OrdinalIgnoreCase) ? "text/html; charset=utf-8" : RecruitmentFiles.ContentTypeOf(name);

    private static string Address(string? value)
    {
        string address = (value ?? string.Empty).Trim();
        if (address.Length > 256 || !MailAddress.TryCreate(address, out MailAddress? parsed) || !string.Equals(parsed.Address, address, StringComparison.OrdinalIgnoreCase))
        {
            throw new DomainRuleException("OFFER_EMAIL_ADDRESS", $"'{address}' is not an email address.");
        }

        return address;
    }

    internal static string Hash(string token) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(token)));

    private static string Base64Url(byte[] bytes) => Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');
}
