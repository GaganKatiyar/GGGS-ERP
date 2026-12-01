using Gggs.Data;
using Gggs.Modules.Crm.Domain;
using Gggs.Modules.Crm.Infrastructure;
using Gggs.Modules.Notification.Contracts;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace Gggs.Modules.Crm.Application;

/// <summary>
/// The worker's half of email campaigns, once a minute for each organisation. <b>Release</b> decides
/// who becomes due: everyone for a send now or at a time, one day's people for a spread send.
/// <b>Dispatch</b> sends what is due, up to <see cref="BatchSize"/> a pass and the daily limit, checking
/// the suppression list again just before each email - someone who unsubscribed on day two of a
/// spread send must not get day nineteen's email.
/// </summary>
internal sealed class CampaignRunner(
    AppDbContext dbContext,
    CrmAccess access,
    MarketingContext marketing,
    IMarketingEmailSender sender,
    ILogger<CampaignRunner> logger)
{
    /// <summary>Emails a pass sends at most: about 6,000 an hour.</summary>
    public const int BatchSize = 100;

    /// <summary>How long a claimed email may stay claimed before another pass takes it back (a crashed worker).</summary>
    public static readonly TimeSpan Lease = TimeSpan.FromMinutes(15);

    public async Task<int> RunAsync(CancellationToken cancellationToken)
    {
        List<CrmCampaignMessage> live = await dbContext.CrmCampaignMessages
            .Where(row => row.State == SendState.Scheduled || row.State == SendState.Sending)
            .ToListAsync(cancellationToken);
        if (live.Count == 0)
        {
            return 0;
        }

        DateTime now = access.Now;
        DateOnly today = await access.TodayAsync(cancellationToken);
        TimeOnly localTime = TimeOnly.FromDateTime(await access.LocalAsync(now, cancellationToken));
        foreach (CrmCampaignMessage message in live)
        {
            message.BeginIfDue(now);
            if (message.State != SendState.Sending)
            {
                continue;
            }

            IQueryable<CrmCampaignRecipient> waiting = dbContext.CrmCampaignRecipients.Where(row => row.CampaignId == message.CampaignId && row.Status == RecipientStatus.Waiting);
            if (message.Timing != MessageTiming.Spread)
            {
                await waiting.ExecuteUpdateAsync(set => set.SetProperty(row => row.Status, RecipientStatus.Queued).SetProperty(row => row.ReleasedAt, now), cancellationToken);
            }
            else if (message.LastReleasedOn != today && localTime >= message.DailyAt)
            {
                List<Guid> batch = await waiting.OrderBy(row => row.Id).Select(row => row.Id).Take(message.PerDay).ToListAsync(cancellationToken);
                await dbContext.CrmCampaignRecipients.Where(row => batch.Contains(row.Id))
                    .ExecuteUpdateAsync(set => set.SetProperty(row => row.Status, RecipientStatus.Queued).SetProperty(row => row.ReleasedAt, now), cancellationToken);
                message.Released(today);
            }
        }

        await dbContext.SaveChangesAsync(cancellationToken);
        int sent = await DispatchAsync([.. live.Where(row => row.State == SendState.Sending)], now, cancellationToken);

        foreach (CrmCampaignMessage message in live.Where(row => row.State == SendState.Sending))
        {
            bool open = await dbContext.CrmCampaignRecipients.AnyAsync(
                row => row.CampaignId == message.CampaignId && (row.Status == RecipientStatus.Waiting || row.Status == RecipientStatus.Queued || row.Status == RecipientStatus.Sending),
                cancellationToken);
            if (!open)
            {
                message.Finish(now);
            }
        }

        await dbContext.SaveChangesAsync(cancellationToken);
        return sent;
    }

    private async Task<int> DispatchAsync(List<CrmCampaignMessage> sending, DateTime now, CancellationToken cancellationToken)
    {
        if (sending.Count == 0)
        {
            return 0;
        }

        MarketingSender from = await sender.SenderAsync(cancellationToken);
        if (from.IsPaused)
        {
            return 0;
        }

        List<Guid> campaignIds = [.. sending.Select(row => row.CampaignId)];
        DateTime staleBefore = now - Lease;
        await dbContext.CrmCampaignRecipients.Where(row => campaignIds.Contains(row.CampaignId) && row.Status == RecipientStatus.Sending && row.ClaimedAt < staleBefore)
            .ExecuteUpdateAsync(set => set.SetProperty(row => row.Status, RecipientStatus.Queued), cancellationToken);

        CrmMarketingSettings settings = await marketing.SettingsAsync(cancellationToken);
        DateTime dayStart = await access.UtcAsync((await access.TodayAsync(cancellationToken)).ToDateTime(TimeOnly.MinValue), cancellationToken);
        int sentToday = await dbContext.CrmCampaignRecipients.CountAsync(row => row.SentAt >= dayStart && (row.Status == RecipientStatus.Sent || row.Status == RecipientStatus.NotSent), cancellationToken);
        int room = Math.Min(BatchSize, settings.DailyLimit - sentToday);
        if (room <= 0)
        {
            return 0;
        }

        List<CrmCampaignRecipient> due = await dbContext.CrmCampaignRecipients.AsNoTracking()
            .Where(row => campaignIds.Contains(row.CampaignId) && row.Status == RecipientStatus.Queued && (row.NextAttemptAt == null || row.NextAttemptAt <= now))
            .OrderBy(row => row.ReleasedAt).ThenBy(row => row.Id)
            .Take(room)
            .ToListAsync(cancellationToken);
        if (due.Count == 0)
        {
            return 0;
        }

        Dictionary<Guid, CrmCampaignMessage> messages = sending.ToDictionary(row => row.CampaignId);
        List<CrmSuppression> suppressed = await dbContext.CrmSuppressions.AsNoTracking().ToListAsync(cancellationToken);
        Dictionary<Guid, string> campaignNames = await dbContext.CrmCampaigns.AsNoTracking().Where(row => campaignIds.Contains(row.Id)).ToDictionaryAsync(row => row.Id, row => row.Name, cancellationToken);
        RenderContext context = await marketing.RenderContextAsync(from, cancellationToken);
        int sent = 0;
        foreach (CrmCampaignRecipient recipient in due)
        {
            // Claimed in one statement before anything goes, so a second pass running alongside never sends it twice.
            int claimed = await dbContext.CrmCampaignRecipients.Where(row => row.Id == recipient.Id && row.Status == RecipientStatus.Queued)
                .ExecuteUpdateAsync(set => set.SetProperty(row => row.Status, RecipientStatus.Sending).SetProperty(row => row.ClaimedAt, now), cancellationToken);
            if (claimed == 0)
            {
                continue;
            }

            if (AudienceResolver.BlockedBy(suppressed, recipient.Email) is { } blocked)
            {
                await SetAsync(recipient.Id, RecipientStatus.Skipped, blocked, sentAt: null, cancellationToken);
                continue;
            }

            MarketingSendResult result = await sender.SendAsync(CampaignEmailRenderer.ForRecipient(messages[recipient.CampaignId], recipient, context), cancellationToken);
            DateTime at = access.Now;
            switch (result.Outcome)
            {
                case MarketingSendOutcome.Sent:
                    await SetAsync(recipient.Id, RecipientStatus.Sent, null, at, cancellationToken);
                    sent++;
                    break;
                case MarketingSendOutcome.NotSent:
                    await SetAsync(recipient.Id, RecipientStatus.NotSent, result.Message, at, cancellationToken);
                    break;
                case MarketingSendOutcome.Rejected:
                    await SetAsync(recipient.Id, RecipientStatus.Failed, result.Message, null, cancellationToken);
                    if (AudienceResolver.BlockedBy(suppressed, recipient.Email) is null)
                    {
                        CrmSuppression bounce = CrmSuppression.Create(recipient.Email, CrmSuppression.Bounced, campaignNames.GetValueOrDefault(recipient.CampaignId));
                        dbContext.CrmSuppressions.Add(bounce);
                        suppressed.Add(bounce);
                        await dbContext.SaveChangesAsync(cancellationToken);
                    }

                    break;
                default:
                    int attempts = recipient.Attempts + 1;
                    bool giveUp = attempts >= CrmCampaignRecipient.MostAttempts;
                    await dbContext.CrmCampaignRecipients.Where(row => row.Id == recipient.Id).ExecuteUpdateAsync(
                        set => set.SetProperty(row => row.Status, giveUp ? RecipientStatus.Failed : RecipientStatus.Queued)
                            .SetProperty(row => row.Attempts, attempts)
                            .SetProperty(row => row.NextAttemptAt, giveUp ? null : at.AddMinutes(5 * attempts))
                            .SetProperty(row => row.Note, Trim(result.Message)),
                        cancellationToken);
                    break;
            }
        }

        if (sent > 0)
        {
            logger.LogInformation("Marketing: {Sent} campaign email(s) sent.", sent);
        }

        return sent;
    }

    private Task<int> SetAsync(Guid id, RecipientStatus status, string? note, DateTime? sentAt, CancellationToken cancellationToken)
        => dbContext.CrmCampaignRecipients.Where(row => row.Id == id).ExecuteUpdateAsync(
            set => set.SetProperty(row => row.Status, status).SetProperty(row => row.Note, Trim(note)).SetProperty(row => row.SentAt, sentAt).SetProperty(row => row.Attempts, row => row.Attempts + 1),
            cancellationToken);

    private static string? Trim(string? text) => text is { Length: > 300 } ? text[..300] : text;
}
