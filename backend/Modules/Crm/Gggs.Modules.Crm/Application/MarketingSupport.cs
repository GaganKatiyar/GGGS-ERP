using System.Text.RegularExpressions;
using Gggs.BuildingBlocks.MultiTenancy;
using Gggs.Data;
using Gggs.Modules.Crm.Domain;
using Gggs.Modules.Crm.Infrastructure;
using Gggs.Modules.Notification.Contracts;
using Gggs.Modules.Organization.Contracts;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;

namespace Gggs.Modules.Crm.Application;

/// <summary>Someone an audience reaches. <see cref="Blocked"/> says why they will be skipped, when they will.</summary>
internal sealed record AudienceEntry(string Email, string? FirstName, string? LastName, string? Company, string? City, string From, Guid? ContactId, Guid? PersonId, string? Blocked)
{
    public string? Name => string.Join(' ', new[] { FirstName, LastName }.Where(part => !string.IsNullOrWhiteSpace(part))) is { Length: > 0 } name ? name : null;
}

/// <summary>
/// Who an audience reaches: CRM contacts at the companies its filter takes in (unless it is a list of
/// added people only), then the people added by hand or from a file. One entry per address, the CRM's
/// first; anyone on the suppression list stays in, marked as skipped, so the page can say who and why.
/// </summary>
internal sealed class AudienceResolver(AppDbContext dbContext)
{
    public const string FromCrm = "CRM";

    public async Task<List<AudienceEntry>> PeopleAsync(CrmAudience audience, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(audience);
        List<CrmSuppression> suppressed = await dbContext.CrmSuppressions.AsNoTracking().ToListAsync(cancellationToken);
        List<AudienceEntry> people = [];
        HashSet<string> seen = new(StringComparer.OrdinalIgnoreCase);

        void Add(AudienceEntry entry)
        {
            if (seen.Add(entry.Email))
            {
                people.Add(entry with { Blocked = BlockedBy(suppressed, entry.Email) });
            }
        }

        AudienceFilter filter = audience.Filter;
        if (!filter.PeopleOnly)
        {
            IQueryable<CrmCompany> companies = dbContext.CrmCompanies.AsNoTracking();
            if (filter.Industries.Count > 0)
            {
                List<string> industries = [.. filter.Industries];
                companies = companies.Where(row => row.Industry != null && industries.Contains(row.Industry));
            }

            if (filter.Lifecycles.Count > 0)
            {
                List<LifecycleStage> lifecycles = [.. filter.Lifecycles];
                companies = companies.Where(row => lifecycles.Contains(row.Lifecycle));
            }

            if (filter.City is { } city)
            {
                companies = companies.Where(row => row.City == city);
            }

            var contacts = await dbContext.CrmContacts.AsNoTracking().Where(row => row.Email != null)
                .Join(companies, contact => contact.CompanyId, company => company.Id, (contact, company) => new { contact.Id, contact.Name, contact.Title, contact.Email, Company = company.Name, company.City })
                .OrderBy(row => row.Company).ThenBy(row => row.Name)
                .ToListAsync(cancellationToken);
            string[] words = filter.TitleContains is { } title ? title.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries) : [];
            foreach (var contact in contacts.Where(row => words.Length == 0 || (row.Title is { } jobTitle && words.Any(word => jobTitle.Contains(word, StringComparison.OrdinalIgnoreCase)))))
            {
                (string? first, string? last) = SplitName(contact.Name);
                Add(new AudienceEntry(contact.Email!.Trim().ToLowerInvariant(), first, last, contact.Company, contact.City, FromCrm, contact.Id, null, null));
            }
        }

        List<CrmAudiencePerson> added = await dbContext.CrmAudiencePeople.AsNoTracking().Where(row => row.AudienceId == audience.Id).OrderBy(row => row.CreatedDate).ToListAsync(cancellationToken);
        foreach (CrmAudiencePerson person in added)
        {
            Add(new AudienceEntry(person.Email, person.FirstName, person.LastName, person.Company, person.City, person.Source == AudiencePersonSource.File ? "File" : "Added by hand", null, person.Id, null));
        }

        return people;
    }

    public static string? BlockedBy(IEnumerable<CrmSuppression> suppressed, string email)
        => suppressed.FirstOrDefault(item => item.Blocks(email)) is { } hit ? $"On the suppression list ({hit.Reason.ToLowerInvariant()})" : null;

    /// <summary>"Ananya Iyer" as first name "Ananya" and last name "Iyer".</summary>
    public static (string? First, string? Last) SplitName(string? name)
    {
        string text = (name ?? string.Empty).Trim();
        if (text.Length == 0)
        {
            return (null, null);
        }

        int space = text.IndexOf(' ', StringComparison.Ordinal);
        return space < 0 ? (text, null) : (text[..space], text[(space + 1)..].Trim());
    }
}

/// <summary>Where links in a campaign email point, the organisation's code, the footer and the settings.</summary>
internal sealed class MarketingContext(
    AppDbContext dbContext,
    IConfiguration configuration,
    ITenantContext tenantContext,
    ITenantRegistry tenants,
    IOrgStructure organization)
{
    private CrmMarketingSettings? settings;

    /// <summary>The app's public address (the API is served under it at /api), for links followed from a mail client.</summary>
    public string BaseUrl => (configuration["Gggs:Notifications:AppBaseUrl"] ?? "http://localhost:4200").TrimEnd('/');

    public async Task<string> TenantCodeAsync(CancellationToken cancellationToken)
        => tenantContext.Tenant?.Code
            ?? (await tenants.GetAsync(tenantContext.TenantId, cancellationToken))?.Code
            ?? throw new TenantNotResolvedException();

    /// <summary>The organisation's settings; defaults are added (not saved) the first time.</summary>
    public async Task<CrmMarketingSettings> SettingsAsync(CancellationToken cancellationToken)
    {
        if (settings is not null)
        {
            return settings;
        }

        settings = await dbContext.CrmMarketingSettings.FirstOrDefaultAsync(cancellationToken);
        if (settings is null)
        {
            settings = CrmMarketingSettings.Default();
            dbContext.CrmMarketingSettings.Add(settings);
        }

        return settings;
    }

    /// <summary>The company's name and address, for the footer when the settings leave it empty.</summary>
    public async Task<string> DefaultFooterAsync(CancellationToken cancellationToken)
    {
        IReadOnlyList<CompanyInfo> companies = await organization.CompaniesAsync(cancellationToken);
        CompanyInfo? company = companies.Count > 0 ? companies[0] : null;
        if (company is not null)
        {
            return string.Join(", ", new[] { company.DisplayName, company.Address }.Where(part => !string.IsNullOrWhiteSpace(part)));
        }

        // A background pass knows only the organisation's id: its name comes from the registry.
        return tenantContext.Tenant?.Name ?? (await tenants.GetAsync(tenantContext.TenantId, cancellationToken))?.Name ?? string.Empty;
    }

    public async Task<RenderContext> RenderContextAsync(MarketingSender sender, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(sender);
        CrmMarketingSettings current = await SettingsAsync(cancellationToken);
        string footer = current.FooterAddress ?? await DefaultFooterAsync(cancellationToken);
        return new RenderContext(BaseUrl, await TenantCodeAsync(cancellationToken), footer, sender.FromName);
    }
}

internal sealed record RenderContext(string BaseUrl, string TenantCode, string Footer, string? SenderName);

/// <summary>
/// Turns a campaign email into the message one person gets: their details filled in, each link sent
/// through a tracked address, an open pixel, and a footer with the company address and an unsubscribe
/// link that every email carries whatever its author wrote.
/// </summary>
internal static partial class CampaignEmailRenderer
{
    private const string ButtonStyle = "display:inline-block;background:#d81324;color:#ffffff;padding:10px 18px;border-radius:6px;text-decoration:none;font-weight:600";

    /// <summary>What a field reads when the person's record does not have it: "Hi there," rather than "Hi ,".</summary>
    public static string? Field(string field, string email, string? firstName, string? lastName, string? company, string? city, string? senderName)
    {
        string full = string.Join(' ', new[] { firstName, lastName }.Where(part => !string.IsNullOrWhiteSpace(part)));
        return field.ToLowerInvariant() switch
        {
            "firstname" => firstName ?? "there",
            "lastname" => lastName ?? string.Empty,
            "fullname" => full.Length > 0 ? full : "there",
            "company" => company ?? "your company",
            "city" => city ?? "your city",
            "email" => email,
            "sendername" => senderName ?? string.Empty,
            _ => null,
        };
    }

    public static MarketingEmail ForRecipient(CrmCampaignMessage message, CrmCampaignRecipient recipient, RenderContext context)
    {
        ArgumentNullException.ThrowIfNull(message);
        ArgumentNullException.ThrowIfNull(recipient);
        ArgumentNullException.ThrowIfNull(context);
        string Tracked(string kind) => $"{context.BaseUrl}/api/v1/m/{kind}/{Uri.EscapeDataString(context.TenantCode)}/{recipient.Token}";
        return Render(
            message.Subject ?? string.Empty,
            message.PreviewText,
            message.BodyHtml ?? string.Empty,
            field => Field(field, recipient.Email, recipient.FirstName, recipient.LastName, recipient.Company, recipient.City, context.SenderName),
            recipient.Email,
            index => $"{Tracked("c")}/{index}",
            Tracked("u"),
            Tracked("o"),
            context.Footer);
    }

    /// <summary>A test or preview: real details, links left as written, an unsubscribe link that only explains itself.</summary>
    public static MarketingEmail ForTest(string to, string subject, string? previewText, string body, AudienceEntry? person, RenderContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        return Render(
            $"[Test] {subject}",
            previewText,
            body,
            field => Field(field, person?.Email ?? to, person?.FirstName, person?.LastName, person?.Company, person?.City, context.SenderName),
            to,
            null,
            $"{context.BaseUrl}/api/v1/m/u/{Uri.EscapeDataString(context.TenantCode)}/test",
            null,
            context.Footer);
    }

    private static MarketingEmail Render(
        string subject,
        string? previewText,
        string body,
        Func<string, string?> fields,
        string to,
        Func<int, string>? link,
        string unsubscribe,
        string? pixel,
        string footer)
    {
        string html = EmailHtml.Merge(body, fields, html: true);
        string text = EmailHtml.Text(html);
        if (link is not null)
        {
            int index = 0;
            html = Href().Replace(html, match =>
            {
                int mine = index++;
                return match.Groups[1].Value.StartsWith("mailto:", StringComparison.OrdinalIgnoreCase) ? match.Value : $"<a href=\"{System.Net.WebUtility.HtmlEncode(link(mine))}\"";
            });
        }

        html = html.Replace(" class=\"btn\">", $" style=\"{ButtonStyle}\">", StringComparison.Ordinal)
            .Replace("<img ", "<img style=\"max-width:100%;height:auto\" ", StringComparison.Ordinal)
            .Replace("<p>", "<p style=\"margin:0 0 14px\">", StringComparison.Ordinal);
        string preheader = string.IsNullOrWhiteSpace(previewText)
            ? string.Empty
            : $"<div style=\"display:none;max-height:0;overflow:hidden\">{System.Net.WebUtility.HtmlEncode(EmailHtml.Merge(previewText, fields, html: false))}</div>";
        string encodedFooter = System.Net.WebUtility.HtmlEncode(footer);
        string document =
            "<!doctype html><html><body style=\"margin:0;padding:24px 0;background:#f5f7fa\">"
            + preheader
            + "<div style=\"max-width:600px;margin:0 auto;background:#ffffff;border-radius:8px;padding:24px;font-family:'Segoe UI',Arial,sans-serif;font-size:15px;line-height:1.6;color:#0f172a\">"
            + html
            + "</div><div style=\"max-width:600px;margin:0 auto;padding:16px 24px;font-family:Arial,sans-serif;font-size:12px;line-height:1.5;color:#64748b;text-align:center\">"
            + encodedFooter
            + $"<br><a href=\"{System.Net.WebUtility.HtmlEncode(unsubscribe)}\" style=\"color:#64748b\">Unsubscribe</a> from these emails</div>"
            + (pixel is null ? string.Empty : $"<img src=\"{System.Net.WebUtility.HtmlEncode(pixel)}\" width=\"1\" height=\"1\" alt=\"\" style=\"display:block\">")
            + "</body></html>";
        string plain = $"{text}\n\n--\n{footer}\nUnsubscribe: {unsubscribe}";
        return new MarketingEmail(to, EmailHtml.Merge(subject, fields, html: false), plain, document);
    }

    [GeneratedRegex("<a href=\"([^\"]*)\"")]
    private static partial Regex Href();
}
