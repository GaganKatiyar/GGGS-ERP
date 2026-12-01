using System.Net;
using Gggs.BuildingBlocks.MultiTenancy;
using Gggs.Data;
using Gggs.Modules.Crm.Domain;
using Gggs.Modules.Crm.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace Gggs.Modules.Crm.Application;

/// <summary>
/// What a mail client follows from a campaign email: the open pixel, a link, the unsubscribe page.
/// Nobody is signed in, so the link carries the organisation's code and a random per-email token;
/// a token that matches nothing changes nothing and gives nothing away.
/// </summary>
internal sealed class CampaignTracking(
    AppDbContext dbContext,
    ITenantRegistry tenants,
    ITenantContextSetter tenantSetter,
    TimeProvider timeProvider)
{
    public static readonly byte[] Pixel = Convert.FromBase64String("R0lGODlhAQABAIAAAAAAAP///yH5BAEAAAAALAAAAAABAAEAAAIBRAA7");

    /// <summary>Signs the request in to the organisation; false when the code is unknown or the organisation is not active.</summary>
    public async Task<TenantInfo?> EnterAsync(string tenantCode, CancellationToken cancellationToken)
    {
        TenantInfo? tenant = await tenants.GetByCodeAsync(tenantCode, cancellationToken);
        if (tenant is null || !tenant.IsOperational)
        {
            return null;
        }

        tenantSetter.SetTenant(tenant);
        return tenant;
    }

    public async Task OpenedAsync(string token, CancellationToken cancellationToken)
    {
        DateTime now = timeProvider.GetUtcNow().UtcDateTime;
        await dbContext.CrmCampaignRecipients.Where(row => row.Token == token)
            .ExecuteUpdateAsync(set => set.SetProperty(row => row.Opens, row => row.Opens + 1).SetProperty(row => row.OpenedAt, row => row.OpenedAt ?? now), cancellationToken);
    }

    /// <summary>
    /// Records a click and gives back the address it stands for, taken from the campaign's own email by
    /// position - never from the link - so the address can never be made to point anywhere else.
    /// </summary>
    public async Task<string?> ClickedAsync(string token, int index, CancellationToken cancellationToken)
    {
        var recipient = await dbContext.CrmCampaignRecipients.AsNoTracking().Where(row => row.Token == token).Select(row => new { row.Id, row.CampaignId }).FirstOrDefaultAsync(cancellationToken);
        if (recipient is null)
        {
            return null;
        }

        string? body = await dbContext.CrmCampaignMessages.AsNoTracking().Where(row => row.CampaignId == recipient.CampaignId).Select(row => row.BodyHtml).FirstOrDefaultAsync(cancellationToken);
        IReadOnlyList<string> links = EmailHtml.Links(body ?? string.Empty);
        if (index < 0 || index >= links.Count)
        {
            return null;
        }

        // A click with no open yet counts as one too: most mail clients block the pixel.
        DateTime now = timeProvider.GetUtcNow().UtcDateTime;
        await dbContext.CrmCampaignRecipients.Where(row => row.Id == recipient.Id)
            .ExecuteUpdateAsync(
                set => set.SetProperty(row => row.Clicks, row => row.Clicks + 1).SetProperty(row => row.ClickedAt, row => row.ClickedAt ?? now)
                    .SetProperty(row => row.OpenedAt, row => row.OpenedAt ?? now).SetProperty(row => row.Opens, row => row.Opens == 0 ? 1 : row.Opens),
                cancellationToken);
        return links[index];
    }

    /// <summary>The address the token stands for, without changing anything: for the unsubscribe page.</summary>
    public async Task<string?> EmailOfAsync(string token, CancellationToken cancellationToken)
        => await dbContext.CrmCampaignRecipients.AsNoTracking().Where(row => row.Token == token).Select(row => row.Email).FirstOrDefaultAsync(cancellationToken);

    /// <summary>
    /// The person asked to stop: on the suppression list for every campaign and sequence from now on.
    /// Recorded once, however many times the link is followed.
    /// </summary>
    public async Task<bool> UnsubscribeAsync(string token, CancellationToken cancellationToken)
    {
        CrmCampaignRecipient? recipient = await dbContext.CrmCampaignRecipients.FirstOrDefaultAsync(row => row.Token == token, cancellationToken);
        if (recipient is null)
        {
            return false;
        }

        DateTime now = timeProvider.GetUtcNow().UtcDateTime;
        await dbContext.CrmCampaignRecipients.Where(row => row.Id == recipient.Id && row.UnsubscribedAt == null)
            .ExecuteUpdateAsync(set => set.SetProperty(row => row.UnsubscribedAt, now), cancellationToken);
        List<CrmSuppression> suppressed = await dbContext.CrmSuppressions.Where(row => row.Value == recipient.Email).ToListAsync(cancellationToken);
        if (suppressed.Count == 0)
        {
            string? campaign = await dbContext.CrmCampaigns.AsNoTracking().Where(row => row.Id == recipient.CampaignId).Select(row => row.Name).FirstOrDefaultAsync(cancellationToken);
            CrmSuppression entry = CrmSuppression.Create(recipient.Email, CrmSuppression.Unsubscribed, campaign);
            dbContext.CrmSuppressions.Add(entry);
            await MarketingService.StopSequencesAsync(dbContext, entry, cancellationToken);
            await dbContext.SaveChangesAsync(cancellationToken);
        }

        return true;
    }

    /// <summary>The small page a person sees from the unsubscribe link: a button first, so a link scanner opening it unsubscribes nobody.</summary>
    public static string Page(string organisation, string? email, bool done, bool known)
    {
        string who = WebUtility.HtmlEncode(organisation);
        string body = !known
            ? "<h1>This link has expired</h1><p>It may be from a test email. If you keep getting emails you do not want, reply to one and ask to be taken off the list.</p>"
            : done
                ? $"<h1>You are unsubscribed</h1><p>{WebUtility.HtmlEncode(email ?? string.Empty)} will not get marketing email from {who} again.</p>"
                : $"<h1>Unsubscribe?</h1><p>Stop marketing email from {who} to {WebUtility.HtmlEncode(email ?? string.Empty)}.</p><form method=\"post\"><button type=\"submit\">Unsubscribe</button></form>";
        return "<!doctype html><html lang=\"en\"><head><meta charset=\"utf-8\"><meta name=\"viewport\" content=\"width=device-width,initial-scale=1\"><meta name=\"robots\" content=\"noindex\">"
            + $"<title>{who}</title><style>body{{margin:0;background:#f5f7fa;font-family:'Segoe UI',Arial,sans-serif;color:#0f172a}}main{{max-width:440px;margin:12vh auto;background:#fff;border:1px solid #e2e8f0;border-radius:12px;padding:28px}}"
            + "h1{font-size:20px;margin:0 0 8px}p{color:#475569;line-height:1.5}button{background:#d81324;color:#fff;border:0;border-radius:8px;padding:10px 18px;font:inherit;font-weight:600;cursor:pointer}</style></head>"
            + $"<body><main><p style=\"margin-top:0;font-weight:600;color:#0f172a\">{who}</p>{body}</main></body></html>";
    }
}
