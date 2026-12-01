using Gggs.BuildingBlocks.Domain.Exceptions;
using Gggs.Data;
using Gggs.Modules.Crm.Domain;
using Gggs.Modules.Crm.Infrastructure;
using Gggs.Modules.Notification.Contracts;
using Microsoft.EntityFrameworkCore;

namespace Gggs.Modules.Crm.Application;

/// <summary>
/// Email campaigns: the draft (who, what, when), a test, the send itself and its results, plus the
/// templates, audience people and settings it uses. The worker does the sending: see <see cref="CampaignRunner"/>.
/// </summary>
internal sealed class CampaignSendingService(
    AppDbContext dbContext,
    CrmAccess access,
    AudienceResolver audiences,
    MarketingContext marketing,
    IMarketingEmailSender sender)
{
    public const int PeopleShown = 2000;
    public const int MostRowsInFile = 20_000;

    // ----- The campaign email -------------------------------------------------------------------

    public async Task<MessageView> ViewAsync(Guid campaignId, CancellationToken cancellationToken)
    {
        CrmCampaign campaign = await CampaignAsync(campaignId, cancellationToken);
        CrmCampaignMessage message = await dbContext.CrmCampaignMessages.AsNoTracking().FirstOrDefaultAsync(row => row.CampaignId == campaignId, cancellationToken)
            ?? CrmCampaignMessage.For(campaignId);
        CrmAudience? audience = message.AudienceId is { } audienceId ? await dbContext.CrmAudiences.AsNoTracking().FirstOrDefaultAsync(row => row.Id == audienceId, cancellationToken) : null;
        RecipientCounts counts = await CountsAsync(campaignId, cancellationToken);

        int willGet;
        int willSkip;
        List<FieldGap> gaps = [];
        if (message.State == SendState.Draft)
        {
            List<AudienceEntry> people = audience is null ? [] : await audiences.PeopleAsync(audience, cancellationToken);
            List<AudienceEntry> mailable = [.. people.Where(person => person.Blocked is null)];
            willGet = mailable.Count;
            willSkip = people.Count - mailable.Count;
            IReadOnlySet<string> used = EmailHtml.FieldsIn($"{message.Subject} {message.PreviewText} {message.BodyHtml}");
            void Gap(string field, Func<AudienceEntry, string?> value)
            {
                int missing = used.Contains(field) ? mailable.Count(person => string.IsNullOrWhiteSpace(value(person))) : 0;
                if (missing > 0)
                {
                    gaps.Add(new FieldGap(field, missing));
                }
            }

            Gap("FirstName", person => person.FirstName);
            Gap("LastName", person => person.LastName);
            Gap("Company", person => person.Company);
            Gap("City", person => person.City);
        }
        else
        {
            int skippedAtStart = await dbContext.CrmCampaignRecipients.AsNoTracking().CountAsync(row => row.CampaignId == campaignId && row.Status == RecipientStatus.Skipped && row.SentAt == null && row.ReleasedAt == null, cancellationToken);
            willGet = counts.Total - skippedAtStart;
            willSkip = skippedAtStart;
        }

        MarketingSender from = await sender.SenderAsync(cancellationToken);
        CrmMarketingSettings settings = await marketing.SettingsAsync(cancellationToken);
        return new MessageView(
            campaign.Id,
            campaign.Name,
            message.State,
            message.AudienceId,
            audience?.Name,
            message.TemplateId,
            message.Subject,
            message.PreviewText,
            message.BodyHtml,
            message.Timing,
            message.SendAt,
            message.PerDay,
            message.DailyAt.ToString("HH:mm", System.Globalization.CultureInfo.InvariantCulture),
            message.Missing,
            willGet,
            willSkip,
            gaps,
            counts,
            new SenderView(from.FromName, from.FromAddress, from.ReplyTo, from.Delivers, from.IsPaused),
            settings.DailyLimit,
            message.StartedAt,
            message.FinishedAt,
            await NextBatchAsync(message, counts, cancellationToken));
    }

    public async Task<MessageView> SaveAsync(Guid campaignId, MessageBody body, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(body);
        CrmCampaign campaign = await CampaignAsync(campaignId, cancellationToken);
        if (campaign.Type != CampaignType.Email)
        {
            throw new DomainRuleException("CRM_CAMPAIGN_NOT_EMAIL", "Only an email campaign sends emails.");
        }

        if (body.AudienceId is { } audienceId && !await dbContext.CrmAudiences.AnyAsync(row => row.Id == audienceId, cancellationToken))
        {
            throw new NotFoundException(nameof(CrmAudience), audienceId);
        }

        if (body.TemplateId is { } templateId && !await dbContext.CrmEmailTemplates.AnyAsync(row => row.Id == templateId, cancellationToken))
        {
            throw new NotFoundException(nameof(CrmEmailTemplate), templateId);
        }

        TimeOnly dailyAt = TimeOnly.TryParse(body.DailyAt, System.Globalization.CultureInfo.InvariantCulture, out TimeOnly parsed) ? parsed : new TimeOnly(10, 0);
        // A time with a zone is the instant it says; one without is the organisation's own wall clock.
        DateTime? sendAt = body.SendAt is not { } at ? null : at.Kind == DateTimeKind.Unspecified ? await access.UtcAsync(at, cancellationToken) : at.ToUniversalTime();
        CrmCampaignMessage message = await TrackedMessageAsync(campaignId, cancellationToken);
        message.Edit(new MessageDraft(body.AudienceId, body.TemplateId, body.Subject, body.PreviewText, body.BodyHtml, body.Timing, sendAt, body.PerDay, dailyAt));
        await dbContext.SaveChangesAsync(cancellationToken);
        return await ViewAsync(campaignId, cancellationToken);
    }

    /// <summary>Sends the email as it is now to one address, filled in with the first person on the list.</summary>
    public async Task<TestResult> TestAsync(Guid campaignId, TestBody body, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(body);
        string to = CrmText.Email(body.To) ?? throw new DomainRuleException("CRM_TEST_TO", "Say which address the test should go to.");
        await CampaignAsync(campaignId, cancellationToken);
        CrmCampaignMessage? message = await dbContext.CrmCampaignMessages.AsNoTracking().FirstOrDefaultAsync(row => row.CampaignId == campaignId, cancellationToken);
        if (message is null || string.IsNullOrWhiteSpace(message.Subject) || string.IsNullOrWhiteSpace(message.BodyHtml))
        {
            throw new DomainRuleException("CRM_TEST_EMPTY", "Write the subject and the email first, then send a test.");
        }

        AudienceEntry? person = null;
        if (message.AudienceId is { } audienceId && await dbContext.CrmAudiences.AsNoTracking().FirstOrDefaultAsync(row => row.Id == audienceId, cancellationToken) is { } audience)
        {
            person = (await audiences.PeopleAsync(audience, cancellationToken)).FirstOrDefault(entry => entry.Blocked is null);
        }

        MarketingSender from = await sender.SenderAsync(cancellationToken);
        RenderContext context = await marketing.RenderContextAsync(from, cancellationToken);
        MarketingSendResult result = await sender.SendAsync(CampaignEmailRenderer.ForTest(to, message.Subject, message.PreviewText, message.BodyHtml, person, context), cancellationToken);
        return result.Outcome switch
        {
            MarketingSendOutcome.Sent => new TestResult(true, $"Test sent to {to}{(person is null ? "." : $", filled in as {person.Name ?? person.Email}.")}"),
            MarketingSendOutcome.NotSent => new TestResult(false, "No mail connection is set up, so the test was written to the server log and not sent. Set one up in Studio › Email senders."),
            _ => new TestResult(false, $"The test could not be sent: {result.Message}"),
        };
    }

    /// <summary>
    /// Starts the send: one row per person on the list (people on the suppression list as skipped, with
    /// the reason), then the worker takes it from there.
    /// </summary>
    public async Task<MessageView> SendAsync(Guid campaignId, CancellationToken cancellationToken)
    {
        await CampaignAsync(campaignId, cancellationToken);
        CrmCampaignMessage message = await TrackedMessageAsync(campaignId, cancellationToken);
        CrmAudience? audience = message.AudienceId is { } audienceId ? await dbContext.CrmAudiences.AsNoTracking().FirstOrDefaultAsync(row => row.Id == audienceId, cancellationToken) : null;
        List<AudienceEntry> people = audience is null ? [] : await audiences.PeopleAsync(audience, cancellationToken);
        if (audience is not null && !people.Any(person => person.Blocked is null))
        {
            throw new DomainRuleException("CRM_CAMPAIGN_NOBODY", "Nobody on this list can be emailed. Add people to the audience first.");
        }

        message.Start(access.Now, access.Me);
        foreach (AudienceEntry person in people)
        {
            dbContext.CrmCampaignRecipients.Add(CrmCampaignRecipient.Create(campaignId, person.Email, person.FirstName, person.LastName, person.Company, person.City, person.ContactId, person.Blocked));
        }

        await dbContext.SaveChangesAsync(cancellationToken);
        return await ViewAsync(campaignId, cancellationToken);
    }

    public Task<MessageView> PauseAsync(Guid campaignId, CancellationToken cancellationToken) => ChangeAsync(campaignId, message => message.Pause(), cancellationToken);

    public Task<MessageView> ResumeAsync(Guid campaignId, CancellationToken cancellationToken) => ChangeAsync(campaignId, message => message.Resume(), cancellationToken);

    /// <summary>A scheduled campaign back to a draft: its list is built again when it is sent.</summary>
    public async Task<MessageView> CancelScheduleAsync(Guid campaignId, CancellationToken cancellationToken)
    {
        CrmCampaignMessage message = await TrackedMessageAsync(campaignId, cancellationToken);
        message.CancelSchedule();
        await dbContext.CrmCampaignRecipients.Where(row => row.CampaignId == campaignId).ExecuteDeleteAsync(cancellationToken);
        await dbContext.SaveChangesAsync(cancellationToken);
        return await ViewAsync(campaignId, cancellationToken);
    }

    /// <summary>Stops for good: everyone still waiting is marked skipped, so the list still says who got it.</summary>
    public async Task<MessageView> StopAsync(Guid campaignId, CancellationToken cancellationToken)
    {
        CrmCampaignMessage message = await TrackedMessageAsync(campaignId, cancellationToken);
        message.Stop(access.Now);
        await dbContext.CrmCampaignRecipients
            .Where(row => row.CampaignId == campaignId && (row.Status == RecipientStatus.Waiting || row.Status == RecipientStatus.Queued))
            .ExecuteUpdateAsync(set => set.SetProperty(row => row.Status, RecipientStatus.Skipped).SetProperty(row => row.Note, "The campaign was stopped before this email went."), cancellationToken);
        await dbContext.SaveChangesAsync(cancellationToken);
        return await ViewAsync(campaignId, cancellationToken);
    }

    /// <summary>Failed emails go again. Refused addresses are on the suppression list and stay skipped.</summary>
    public async Task<MessageView> RetryFailedAsync(Guid campaignId, CancellationToken cancellationToken)
    {
        CrmCampaignMessage message = await TrackedMessageAsync(campaignId, cancellationToken);
        if (message.State is SendState.Draft or SendState.Stopped)
        {
            throw new DomainRuleException("CRM_CAMPAIGN_RETRY", "Only failed emails of a campaign that was sent can be tried again.");
        }

        DateTime now = access.Now;
        int again = await dbContext.CrmCampaignRecipients
            .Where(row => row.CampaignId == campaignId && (row.Status == RecipientStatus.Failed || row.Status == RecipientStatus.NotSent))
            .ExecuteUpdateAsync(
                set => set.SetProperty(row => row.Status, RecipientStatus.Queued).SetProperty(row => row.Attempts, 0).SetProperty(row => row.NextAttemptAt, (DateTime?)null)
                    .SetProperty(row => row.ReleasedAt, now).SetProperty(row => row.Note, (string?)null),
                cancellationToken);
        if (again > 0)
        {
            message.Reopen();
        }

        await dbContext.SaveChangesAsync(cancellationToken);
        return await ViewAsync(campaignId, cancellationToken);
    }

    public async Task<RecipientPage> RecipientsAsync(Guid campaignId, string? show, string? search, int page, CancellationToken cancellationToken)
    {
        const int pageSize = 50;
        IQueryable<CrmCampaignRecipient> rows = dbContext.CrmCampaignRecipients.AsNoTracking().Where(row => row.CampaignId == campaignId);
        rows = (show ?? string.Empty).ToLowerInvariant() switch
        {
            "opened" => rows.Where(row => row.OpenedAt != null),
            "clicked" => rows.Where(row => row.ClickedAt != null),
            "notopened" => rows.Where(row => row.Status == RecipientStatus.Sent && row.OpenedAt == null),
            "waiting" => rows.Where(row => row.Status == RecipientStatus.Waiting || row.Status == RecipientStatus.Queued || row.Status == RecipientStatus.Sending),
            "unsubscribed" => rows.Where(row => row.UnsubscribedAt != null),
            "failed" => rows.Where(row => row.Status == RecipientStatus.Failed || row.Status == RecipientStatus.NotSent),
            "skipped" => rows.Where(row => row.Status == RecipientStatus.Skipped),
            _ => rows,
        };
        if (!string.IsNullOrWhiteSpace(search))
        {
            string term = search.Trim();
            rows = rows.Where(row => row.Email.Contains(term) || (row.FirstName != null && row.FirstName.Contains(term)) || (row.LastName != null && row.LastName.Contains(term)) || (row.Company != null && row.Company.Contains(term)));
        }

        int total = await rows.CountAsync(cancellationToken);
        int current = Math.Max(1, page);
        List<CrmCampaignRecipient> items = await rows.OrderByDescending(row => row.SentAt).ThenBy(row => row.Email).Skip((current - 1) * pageSize).Take(pageSize).ToListAsync(cancellationToken);
        List<RecipientRow> shown = [];
        foreach (CrmCampaignRecipient row in items)
        {
            shown.Add(new RecipientRow(
                row.Id, row.Email, row.FullName is { Length: > 0 } name ? name : null, row.Company, row.Status,
                row.SentAt, row.OpenedAt, row.ClickedAt,
                row.Opens, row.Clicks, row.UnsubscribedAt, row.Note));
        }

        return new RecipientPage(shown, total, current, pageSize);
    }

    /// <summary>A new draft campaign with the same email, to send something similar again.</summary>
    public async Task<CreatedId> DuplicateAsync(Guid campaignId, CancellationToken cancellationToken)
    {
        CrmCampaign campaign = await CampaignAsync(campaignId, cancellationToken);
        string name = campaign.Name.Length > 190 ? campaign.Name[..190] : campaign.Name;
        CrmCampaign copy = CrmCampaign.Create(new CampaignDetails($"{name} (copy)", campaign.Type, CampaignStatus.Planned, access.Me ?? campaign.OwnerEmployeeId, null, null, 0, 0, 0, 0, campaign.Description));
        dbContext.CrmCampaigns.Add(copy);
        if (await dbContext.CrmCampaignMessages.AsNoTracking().FirstOrDefaultAsync(row => row.CampaignId == campaignId, cancellationToken) is { } message)
        {
            dbContext.CrmCampaignMessages.Add(message.CopyFor(copy.Id));
        }

        await dbContext.SaveChangesAsync(cancellationToken);
        return new CreatedId(copy.Id);
    }

    /// <summary>The last 30 days of marketing email and every email campaign's send, for the Campaigns list.</summary>
    public async Task<MarketingSummary> SummaryAsync(CancellationToken cancellationToken)
    {
        DateTime since = access.Now.AddDays(-30);
        var recent = await dbContext.CrmCampaignRecipients.AsNoTracking()
            .Where(row => row.SentAt != null && row.SentAt >= since && row.Status == RecipientStatus.Sent)
            .GroupBy(row => 1)
            .Select(group => new { Sent = group.Count(), Opened = group.Count(row => row.OpenedAt != null), Clicked = group.Count(row => row.ClickedAt != null) })
            .FirstOrDefaultAsync(cancellationToken);
        List<CrmCampaignMessage> messages = await dbContext.CrmCampaignMessages.AsNoTracking().ToListAsync(cancellationToken);
        var stats = await dbContext.CrmCampaignRecipients.AsNoTracking()
            .GroupBy(row => row.CampaignId)
            .Select(group => new
            {
                CampaignId = group.Key,
                Total = group.Count(row => row.Status != RecipientStatus.Skipped || row.ReleasedAt != null),
                Sent = group.Count(row => row.Status == RecipientStatus.Sent),
                Opened = group.Count(row => row.OpenedAt != null),
                Clicked = group.Count(row => row.ClickedAt != null),
            })
            .ToDictionaryAsync(row => row.CampaignId, cancellationToken);
        List<Guid> audienceIds = [.. messages.Where(row => row.AudienceId is not null).Select(row => row.AudienceId!.Value).Distinct()];
        Dictionary<Guid, string> names = await dbContext.CrmAudiences.AsNoTracking().Where(row => audienceIds.Contains(row.Id)).ToDictionaryAsync(row => row.Id, row => row.Name, cancellationToken);
        List<CampaignSendRow> rows = [];
        foreach (CrmCampaignMessage message in messages)
        {
            var row = stats.GetValueOrDefault(message.CampaignId);
            rows.Add(new CampaignSendRow(
                message.CampaignId, message.State, message.AudienceId is { } id ? names.GetValueOrDefault(id) : null, message.Timing,
                message.SendAt, message.PerDay, row?.Total ?? 0, row?.Sent ?? 0, row?.Opened ?? 0, row?.Clicked ?? 0,
                message.StartedAt, message.FinishedAt));
        }

        return new MarketingSummary(recent?.Sent ?? 0, recent?.Opened ?? 0, recent?.Clicked ?? 0, rows);
    }

    // ----- Templates ----------------------------------------------------------------------------

    public async Task<IReadOnlyList<TemplateItem>> TemplatesAsync(CancellationToken cancellationToken)
    {
        List<CrmEmailTemplate> templates = await dbContext.CrmEmailTemplates.AsNoTracking().OrderBy(row => row.Name).ToListAsync(cancellationToken);
        Dictionary<Guid, int> used = await dbContext.CrmCampaignMessages.AsNoTracking().Where(row => row.TemplateId != null)
            .GroupBy(row => row.TemplateId!.Value).Select(group => new { group.Key, Count = group.Count() }).ToDictionaryAsync(row => row.Key, row => row.Count, cancellationToken);
        return [.. templates.Select(row => new TemplateItem(row.Id, row.Name, row.Description, row.Subject, row.PreviewText, row.BodyHtml, used.GetValueOrDefault(row.Id), row.ModifiedDate ?? row.CreatedDate))];
    }

    public async Task<TemplateItem> SaveTemplateAsync(Guid? id, TemplateBody body, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(body);
        CrmEmailTemplate template;
        if (id is { } existing)
        {
            template = await dbContext.CrmEmailTemplates.FirstOrDefaultAsync(row => row.Id == existing, cancellationToken) ?? throw new NotFoundException(nameof(CrmEmailTemplate), existing);
            template.Update(body.Name, body.Description, body.Subject, body.PreviewText, body.BodyHtml);
        }
        else
        {
            template = CrmEmailTemplate.Create(body.Name, body.Description, body.Subject, body.PreviewText, body.BodyHtml);
            dbContext.CrmEmailTemplates.Add(template);
        }

        await dbContext.SaveChangesAsync(cancellationToken);
        return (await TemplatesAsync(cancellationToken)).First(row => row.Id == template.Id);
    }

    public async Task DeleteTemplateAsync(Guid id, CancellationToken cancellationToken)
    {
        CrmEmailTemplate template = await dbContext.CrmEmailTemplates.FirstOrDefaultAsync(row => row.Id == id, cancellationToken) ?? throw new NotFoundException(nameof(CrmEmailTemplate), id);
        dbContext.CrmEmailTemplates.Remove(template);
        await dbContext.SaveChangesAsync(cancellationToken);
    }

    // ----- Audiences ----------------------------------------------------------------------------

    public async Task<IReadOnlyList<AudienceSummary>> AudiencesAsync(CancellationToken cancellationToken)
    {
        List<CrmAudience> rows = await dbContext.CrmAudiences.AsNoTracking().OrderBy(row => row.Name).ToListAsync(cancellationToken);
        List<AudienceSummary> result = [];
        foreach (CrmAudience audience in rows)
        {
            result.Add(Summary(audience, await audiences.PeopleAsync(audience, cancellationToken)));
        }

        return result;
    }

    public async Task<AudiencePeople> PeopleAsync(Guid audienceId, CancellationToken cancellationToken)
    {
        CrmAudience audience = await dbContext.CrmAudiences.AsNoTracking().FirstOrDefaultAsync(row => row.Id == audienceId, cancellationToken) ?? throw new NotFoundException(nameof(CrmAudience), audienceId);
        List<AudienceEntry> people = await audiences.PeopleAsync(audience, cancellationToken);
        return new AudiencePeople(
            Summary(audience, people),
            [.. people.Take(PeopleShown).Select(person => new AudiencePersonRow(person.Email, person.Name, person.Company, person.City, person.From, person.PersonId, person.Blocked))],
            people.Count > PeopleShown);
    }

    public async Task<AudiencePeople> AddPersonAsync(Guid audienceId, PersonBody body, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(body);
        await RequireAudienceAsync(audienceId, cancellationToken);
        CrmAudiencePerson person = CrmAudiencePerson.Create(audienceId, body.Email, body.FirstName, body.LastName, body.Company, body.City, AudiencePersonSource.Manual);
        if (await dbContext.CrmAudiencePeople.AnyAsync(row => row.AudienceId == audienceId && row.Email == person.Email, cancellationToken))
        {
            throw new DomainRuleException("CRM_PERSON_EXISTS", $"{person.Email} is already on this list.");
        }

        dbContext.CrmAudiencePeople.Add(person);
        await dbContext.SaveChangesAsync(cancellationToken);
        return await PeopleAsync(audienceId, cancellationToken);
    }

    public async Task<AudiencePeople> RemovePersonAsync(Guid audienceId, Guid personId, CancellationToken cancellationToken)
    {
        CrmAudiencePerson person = await dbContext.CrmAudiencePeople.FirstOrDefaultAsync(row => row.Id == personId && row.AudienceId == audienceId, cancellationToken)
            ?? throw new NotFoundException(nameof(CrmAudiencePerson), personId);
        dbContext.CrmAudiencePeople.Remove(person);
        await dbContext.SaveChangesAsync(cancellationToken);
        return await PeopleAsync(audienceId, cancellationToken);
    }

    private static readonly Dictionary<string, string> PeopleHeaders = new(StringComparer.OrdinalIgnoreCase)
    {
        ["email"] = "email", ["email address"] = "email", ["e-mail"] = "email", ["work email"] = "email", ["mail"] = "email",
        ["first name"] = "firstName", ["firstname"] = "firstName", ["given name"] = "firstName",
        ["last name"] = "lastName", ["lastname"] = "lastName", ["surname"] = "lastName", ["family name"] = "lastName",
        ["name"] = "fullName", ["full name"] = "fullName", ["contact"] = "fullName", ["contact name"] = "fullName",
        ["company"] = "company", ["organisation"] = "company", ["organization"] = "company", ["org"] = "company", ["account"] = "company",
        ["city"] = "city", ["town"] = "city", ["location"] = "city",
    };

    private static readonly IReadOnlyList<NamedField> PeopleFields =
    [
        new("email", "Email"), new("firstName", "First name"), new("lastName", "Last name"), new("fullName", "Full name"), new("company", "Company"), new("city", "City"),
    ];

    /// <summary>The file's columns, a guess at what each one is, and its first row: nothing is saved.</summary>
    public static ImportPreview PeoplePreview(string csv)
    {
        List<List<string>> rows = Csv.Parse(csv);
        if (rows.Count == 0)
        {
            throw new DomainRuleException("CRM_IMPORT_EMPTY", "The file is empty.");
        }

        List<string> headers = rows[0];
        List<string>? first = rows.Count > 1 ? rows[1] : null;
        return new ImportPreview(
            rows.Count - 1,
            [.. headers.Select((header, index) => new ImportColumn(header, PeopleHeaders.GetValueOrDefault(header.Trim()), first is not null && index < first.Count ? first[index] : null))],
            PeopleFields);
    }

    /// <summary>Adds the file's people with the columns as the person matched them. Bad, repeated and suppressed rows are counted, not added.</summary>
    public async Task<PeopleImportResult> ImportPeopleAsync(Guid audienceId, string csv, IReadOnlyDictionary<string, string?> mapping, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(mapping);
        await RequireAudienceAsync(audienceId, cancellationToken);
        List<List<string>> rows = Csv.Parse(csv);
        if (rows.Count < 2)
        {
            throw new DomainRuleException("CRM_IMPORT_EMPTY", "The file has no rows under its headings.");
        }

        if (rows.Count - 1 > MostRowsInFile)
        {
            throw new DomainRuleException("CRM_IMPORT_ROWS", $"The file has more than {MostRowsInFile:N0} rows; split it.");
        }

        List<string> headers = rows[0];
        int Column(string field) => headers.FindIndex(header => mapping.GetValueOrDefault(header) == field);
        int email = Column("email");
        if (email < 0)
        {
            throw new DomainRuleException("CRM_IMPORT_EMAIL", "Say which column holds the email address.");
        }

        int firstName = Column("firstName"), lastName = Column("lastName"), fullName = Column("fullName"), company = Column("company"), city = Column("city");
        string? Cell(List<string> row, int index) => index >= 0 && index < row.Count && !string.IsNullOrWhiteSpace(row[index]) ? row[index].Trim() : null;
        HashSet<string> existing = new(await dbContext.CrmAudiencePeople.Where(row => row.AudienceId == audienceId).Select(row => row.Email).ToListAsync(cancellationToken), StringComparer.OrdinalIgnoreCase);
        List<CrmSuppression> suppressed = await dbContext.CrmSuppressions.AsNoTracking().ToListAsync(cancellationToken);
        int added = 0, already = 0, blocked = 0, invalid = 0;
        foreach (List<string> row in rows.Skip(1).Where(row => row.Any(cell => !string.IsNullOrWhiteSpace(cell))))
        {
            CrmAudiencePerson person;
            try
            {
                (string? first, string? last) = Cell(row, firstName) is null && Cell(row, lastName) is null ? AudienceResolver.SplitName(Cell(row, fullName)) : (Cell(row, firstName), Cell(row, lastName));
                person = CrmAudiencePerson.Create(audienceId, Cell(row, email), first, last, Cell(row, company), Cell(row, city), AudiencePersonSource.File);
            }
            catch (DomainRuleException)
            {
                invalid++;
                continue;
            }

            if (!existing.Add(person.Email))
            {
                already++;
            }
            else if (AudienceResolver.BlockedBy(suppressed, person.Email) is not null)
            {
                blocked++;
            }
            else
            {
                dbContext.CrmAudiencePeople.Add(person);
                added++;
            }
        }

        await dbContext.SaveChangesAsync(cancellationToken);
        return new PeopleImportResult(added, already, blocked, invalid);
    }

    // ----- Settings -----------------------------------------------------------------------------

    public async Task<MarketingSettingsView> SettingsAsync(CancellationToken cancellationToken)
    {
        CrmMarketingSettings settings = await marketing.SettingsAsync(cancellationToken);
        MarketingSender from = await sender.SenderAsync(cancellationToken);
        return new MarketingSettingsView(settings.FooterAddress, await marketing.DefaultFooterAsync(cancellationToken), settings.DailyLimit, new SenderView(from.FromName, from.FromAddress, from.ReplyTo, from.Delivers, from.IsPaused));
    }

    public async Task<MarketingSettingsView> SaveSettingsAsync(MarketingSettingsBody body, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(body);
        CrmMarketingSettings settings = await marketing.SettingsAsync(cancellationToken);
        settings.Update(body.FooterAddress, body.DailyLimit);
        await dbContext.SaveChangesAsync(cancellationToken);
        return await SettingsAsync(cancellationToken);
    }

    // ----- Helpers ------------------------------------------------------------------------------

    private static AudienceSummary Summary(CrmAudience audience, List<AudienceEntry> people)
        => new(audience.Id, audience.Name, audience.Description, audience.Filter, people.Count, people.Count(person => person.Blocked is null), people.Count(person => person.PersonId is not null));

    private async Task<CrmCampaign> CampaignAsync(Guid id, CancellationToken cancellationToken)
        => await dbContext.CrmCampaigns.AsNoTracking().FirstOrDefaultAsync(row => row.Id == id, cancellationToken) ?? throw new NotFoundException(nameof(CrmCampaign), id);

    private async Task RequireAudienceAsync(Guid id, CancellationToken cancellationToken)
    {
        if (!await dbContext.CrmAudiences.AnyAsync(row => row.Id == id, cancellationToken))
        {
            throw new NotFoundException(nameof(CrmAudience), id);
        }
    }

    private async Task<CrmCampaignMessage> TrackedMessageAsync(Guid campaignId, CancellationToken cancellationToken)
    {
        CrmCampaignMessage? message = await dbContext.CrmCampaignMessages.FirstOrDefaultAsync(row => row.CampaignId == campaignId, cancellationToken);
        if (message is null)
        {
            message = CrmCampaignMessage.For(campaignId);
            dbContext.CrmCampaignMessages.Add(message);
        }

        return message;
    }

    private async Task<MessageView> ChangeAsync(Guid campaignId, Action<CrmCampaignMessage> change, CancellationToken cancellationToken)
    {
        CrmCampaignMessage message = await TrackedMessageAsync(campaignId, cancellationToken);
        change(message);
        await dbContext.SaveChangesAsync(cancellationToken);
        return await ViewAsync(campaignId, cancellationToken);
    }

    private async Task<RecipientCounts> CountsAsync(Guid campaignId, CancellationToken cancellationToken)
    {
        var counts = await dbContext.CrmCampaignRecipients.AsNoTracking().Where(row => row.CampaignId == campaignId)
            .GroupBy(row => 1)
            .Select(group => new
            {
                Total = group.Count(),
                Waiting = group.Count(row => row.Status == RecipientStatus.Waiting || row.Status == RecipientStatus.Queued || row.Status == RecipientStatus.Sending),
                Sent = group.Count(row => row.Status == RecipientStatus.Sent),
                NotSent = group.Count(row => row.Status == RecipientStatus.NotSent),
                Failed = group.Count(row => row.Status == RecipientStatus.Failed),
                Skipped = group.Count(row => row.Status == RecipientStatus.Skipped),
                Opened = group.Count(row => row.OpenedAt != null),
                Clicked = group.Count(row => row.ClickedAt != null),
                Unsubscribed = group.Count(row => row.UnsubscribedAt != null),
            })
            .FirstOrDefaultAsync(cancellationToken);
        return counts is null
            ? new RecipientCounts(0, 0, 0, 0, 0, 0, 0, 0, 0)
            : new RecipientCounts(counts.Total, counts.Waiting, counts.Sent, counts.NotSent, counts.Failed, counts.Skipped, counts.Opened, counts.Clicked, counts.Unsubscribed);
    }

    /// <summary>When the next day's people go, for a spread send with people still waiting.</summary>
    private async Task<DateTime?> NextBatchAsync(CrmCampaignMessage message, RecipientCounts counts, CancellationToken cancellationToken)
    {
        if (message.Timing != MessageTiming.Spread || message.State != SendState.Sending || counts.Waiting == 0)
        {
            return null;
        }

        DateOnly today = await access.TodayAsync(cancellationToken);
        DateTime local = await access.LocalAsync(access.Now, cancellationToken);
        DateOnly day = message.LastReleasedOn == today || TimeOnly.FromDateTime(local) >= message.DailyAt ? today.AddDays(1) : today;
        return await access.UtcAsync(day.ToDateTime(message.DailyAt), cancellationToken);
    }

}
