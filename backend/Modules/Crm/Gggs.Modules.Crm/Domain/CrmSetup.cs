using System.Text.RegularExpressions;
using Gggs.BuildingBlocks.Domain.Abstractions;
using Gggs.BuildingBlocks.Domain.Exceptions;
using Gggs.BuildingBlocks.Domain.Primitives;

namespace Gggs.Modules.Crm.Domain;

/// <summary>One organisation's CRM settings. Created with the defaults the first time the CRM is opened.</summary>
public sealed class CrmSettings : TenantAggregateRoot
{
    private CrmSettings()
    {
        Currency = "INR";
    }

    /// <summary>A lead scoring this much or more is hot.</summary>
    public int HotThreshold { get; private set; }

    /// <summary>A proposal discount above this needs approval; at or below it the deal owner approves.</summary>
    public decimal DiscountLimitPercent { get; private set; }

    /// <summary>The currency new deals start in.</summary>
    public string Currency { get; private set; }

    /// <summary>The month the financial year starts (4 = April), which sets the forecast's quarters.</summary>
    public int FiscalYearStartMonth { get; private set; }

    public static CrmSettings Default() => new() { HotThreshold = 60, DiscountLimitPercent = 10, FiscalYearStartMonth = 4 };

    public void Update(int hotThreshold, decimal discountLimitPercent, string currency, int fiscalYearStartMonth)
    {
        if (hotThreshold is < 1 or > 100 || discountLimitPercent is < 0 or > 100 || fiscalYearStartMonth is < 1 or > 12)
        {
            throw new DomainRuleException("CRM_SETTINGS", "The hot threshold runs 1 to 100, the discount limit 0 to 100% and the financial year starts in month 1 to 12.");
        }

        HotThreshold = hotThreshold;
        DiscountLimitPercent = discountLimitPercent;
        Currency = CrmText.Currency(currency);
        FiscalYearStartMonth = fiscalYearStartMonth;
    }

    /// <summary>The financial year (by its starting calendar year) and quarter (1-4) a date falls in.</summary>
    public (int Year, int Quarter) QuarterOf(DateOnly date)
    {
        int offset = ((date.Month - FiscalYearStartMonth) + 12) % 12;
        int year = date.Month >= FiscalYearStartMonth ? date.Year : date.Year - 1;
        return (year, (offset / 3) + 1);
    }

    /// <summary>The first and last day of a financial quarter.</summary>
    public (DateOnly First, DateOnly Last) QuarterRange(int year, int quarter)
    {
        var first = new DateOnly(year, FiscalYearStartMonth, 1).AddMonths((quarter - 1) * 3);
        return (first, first.AddMonths(3).AddDays(-1));
    }
}

public enum StageKind
{
    Open = 1,
    Won = 2,
    Lost = 3,
}

/// <summary>A pipeline stage. Open stages are the organisation's own; Won and Lost are always there.</summary>
public sealed class CrmStage : TenantAggregateRoot
{
    private CrmStage()
    {
        Name = string.Empty;
        Colour = "#64748B";
    }

    public string Name { get; private set; }

    /// <summary>How likely a deal here is to close, 0-100; it weights the pipeline.</summary>
    public int Probability { get; private set; }

    public string Colour { get; private set; }

    public int SortOrder { get; private set; }

    public StageKind Kind { get; private set; }

    public static CrmStage Create(string name, int probability, string colour, int sortOrder, StageKind kind)
    {
        var stage = new CrmStage { Kind = kind, SortOrder = sortOrder };
        stage.Update(name, probability, colour);
        return stage;
    }

    public void Update(string name, int probability, string colour)
    {
        Name = Guard.MaxLength(Guard.NotNullOrWhiteSpace(name).Trim(), 60);
        Probability = Kind switch
        {
            StageKind.Won => 100,
            StageKind.Lost => 0,
            _ => probability is >= 0 and <= 99 ? probability : throw new DomainRuleException("CRM_STAGE_PROBABILITY", "An open stage's probability runs 0 to 99%."),
        };
        Colour = CrmText.Colour(colour);
    }

    public void Reorder(int sortOrder) => SortOrder = sortOrder;
}

public enum ScoringRuleKind
{
    /// <summary>The job title contains one of the comma-separated words.</summary>
    TitleContains = 1,

    /// <summary>The company has at least this many employees.</summary>
    CompanySizeAtLeast = 2,

    /// <summary>The lead source is one of the comma-separated values.</summary>
    SourceIs = 3,

    /// <summary>The email is on a free mail domain (gmail.com and the like).</summary>
    FreeEmailDomain = 4,

    /// <summary>The company sits in one of the organisation's territories.</summary>
    InTerritory = 5,

    /// <summary>The lead has been marked with this signal by a rep (visited pricing, opened emails).</summary>
    Signal = 6,
}

/// <summary>One lead scoring rule: when it matches, the lead gains (or loses) its points.</summary>
public sealed class CrmScoringRule : TenantAggregateRoot
{
    private CrmScoringRule()
    {
        Label = string.Empty;
        Value = string.Empty;
    }

    public ScoringRuleKind Kind { get; private set; }

    public string Label { get; private set; }

    public string Value { get; private set; }

    public int Points { get; private set; }

    public bool Enabled { get; private set; }

    public int SortOrder { get; private set; }

    public static CrmScoringRule Create(ScoringRuleKind kind, string label, string? value, int points, bool enabled, int sortOrder)
    {
        var rule = new CrmScoringRule { SortOrder = sortOrder };
        rule.Update(kind, label, value, points, enabled);
        return rule;
    }

    public void Update(ScoringRuleKind kind, string label, string? value, int points, bool enabled)
    {
        if (!Enum.IsDefined(kind) || points is < -100 or > 100)
        {
            throw new DomainRuleException("CRM_SCORING_RULE", "A rule gives -100 to 100 points.");
        }

        string trimmed = (value ?? string.Empty).Trim();
        if (kind is ScoringRuleKind.TitleContains or ScoringRuleKind.SourceIs or ScoringRuleKind.Signal && trimmed.Length == 0)
        {
            throw new DomainRuleException("CRM_SCORING_VALUE", "Say what the rule looks for.");
        }

        if (kind == ScoringRuleKind.CompanySizeAtLeast && (!int.TryParse(trimmed, out int size) || size < 1))
        {
            throw new DomainRuleException("CRM_SCORING_VALUE", "Give the company size as a whole number.");
        }

        Kind = kind;
        Label = Guard.MaxLength(Guard.NotNullOrWhiteSpace(label).Trim(), 200);
        Value = Guard.MaxLength(trimmed, 200);
        Points = points;
        Enabled = enabled;
    }

    public void Reorder(int sortOrder) => SortOrder = sortOrder;

    /// <summary>The comma-separated words or values the rule lists, trimmed and lower-cased.</summary>
    public IReadOnlyList<string> Words() => [.. Value.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Select(word => word.ToLowerInvariant())];
}

/// <summary>A sales territory: the places it covers and who owns it. New companies there are put in it.</summary>
public sealed class CrmTerritory : TenantAggregateRoot
{
    private CrmTerritory()
    {
        Name = string.Empty;
        Covers = string.Empty;
    }

    public string Name { get; private set; }

    /// <summary>Comma-separated cities, states or countries.</summary>
    public string Covers { get; private set; }

    public Guid? OwnerEmployeeId { get; private set; }

    public static CrmTerritory Create(string name, string covers, Guid? ownerEmployeeId)
    {
        var territory = new CrmTerritory();
        territory.Update(name, covers, ownerEmployeeId);
        return territory;
    }

    public void Update(string name, string covers, Guid? ownerEmployeeId)
    {
        Name = Guard.MaxLength(Guard.NotNullOrWhiteSpace(name).Trim(), 100);
        Covers = Guard.MaxLength((covers ?? string.Empty).Trim(), 1000);
        OwnerEmployeeId = ownerEmployeeId;
    }

    /// <summary>Whether a city, state or country is one this territory lists.</summary>
    public bool CoversPlace(params string?[] places)
    {
        HashSet<string> listed = [.. Covers.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Select(place => place.ToLowerInvariant())];
        return places.Any(place => !string.IsNullOrWhiteSpace(place) && listed.Contains(place.Trim().ToLowerInvariant()));
    }
}

public enum TicketPriority
{
    Low = 1,
    Normal = 2,
    High = 3,
    Urgent = 4,
}

/// <summary>How fast a customer ticket of one priority must be answered and resolved.</summary>
public sealed class CrmSlaPolicy : TenantAggregateRoot
{
    private CrmSlaPolicy()
    {
    }

    public TicketPriority Priority { get; private set; }

    public int FirstResponseMinutes { get; private set; }

    public int ResolutionMinutes { get; private set; }

    /// <summary>The clock runs Monday to Friday, 9:00 to 18:00 local time; otherwise around the clock.</summary>
    public bool BusinessHoursOnly { get; private set; }

    public static CrmSlaPolicy Create(TicketPriority priority, int firstResponseMinutes, int resolutionMinutes, bool businessHoursOnly)
    {
        var policy = new CrmSlaPolicy { Priority = priority };
        policy.Update(firstResponseMinutes, resolutionMinutes, businessHoursOnly);
        return policy;
    }

    public void Update(int firstResponseMinutes, int resolutionMinutes, bool businessHoursOnly)
    {
        if (firstResponseMinutes < 1 || resolutionMinutes < firstResponseMinutes || resolutionMinutes > 60 * 24 * 90)
        {
            throw new DomainRuleException("CRM_SLA", "First response needs at least a minute and resolution no less than first response, within 90 days.");
        }

        FirstResponseMinutes = firstResponseMinutes;
        ResolutionMinutes = resolutionMinutes;
        BusinessHoursOnly = businessHoursOnly;
    }

    /// <summary>When a clock started at <paramref name="startLocal"/> (tenant local time) runs out after <paramref name="minutes"/>.</summary>
    public static DateTime AddWorkingMinutes(DateTime startLocal, int minutes, bool businessHoursOnly)
    {
        if (!businessHoursOnly)
        {
            return startLocal.AddMinutes(minutes);
        }

        const int open = 9, close = 18;
        DateTime at = startLocal;
        int left = minutes;
        while (left > 0)
        {
            if (at.DayOfWeek is DayOfWeek.Saturday or DayOfWeek.Sunday || at.Hour >= close)
            {
                at = at.Date.AddDays(1).AddHours(open);
                continue;
            }

            if (at.Hour < open)
            {
                at = at.Date.AddHours(open);
            }

            int today = (int)(at.Date.AddHours(close) - at).TotalMinutes;
            int step = Math.Min(today, left);
            at = at.AddMinutes(step);
            left -= step;
        }

        return at;
    }
}

/// <summary>A sales target: what an owner should close in one financial quarter.</summary>
public sealed class CrmTarget : TenantAggregateRoot
{
    private CrmTarget()
    {
    }

    public Guid OwnerEmployeeId { get; private set; }

    public int Year { get; private set; }

    public int Quarter { get; private set; }

    public decimal Amount { get; private set; }

    public static CrmTarget Create(Guid ownerEmployeeId, int year, int quarter, decimal amount)
    {
        if (quarter is < 1 or > 4 || year is < 2000 or > 2100)
        {
            throw new DomainRuleException("CRM_TARGET", "A target is for quarter 1 to 4 of a real year.");
        }

        var target = new CrmTarget { OwnerEmployeeId = Guard.NotEmpty(ownerEmployeeId), Year = year, Quarter = quarter };
        target.Set(amount);
        return target;
    }

    public void Set(decimal amount) => Amount = amount >= 0 ? decimal.Round(amount, 2) : throw new DomainRuleException("CRM_TARGET", "A target cannot be negative.");
}

/// <summary>A competitor and how we beat them: the battle card reps see on deals against them.</summary>
public sealed class CrmCompetitor : TenantAggregateRoot
{
    private CrmCompetitor()
    {
        Name = string.Empty;
    }

    public string Name { get; private set; }

    public string? Website { get; private set; }

    public string? Strengths { get; private set; }

    public string? Weaknesses { get; private set; }

    public string? HowToWin { get; private set; }

    public static CrmCompetitor Create(string name, string? website, string? strengths, string? weaknesses, string? howToWin)
    {
        var competitor = new CrmCompetitor();
        competitor.Update(name, website, strengths, weaknesses, howToWin);
        return competitor;
    }

    public void Update(string name, string? website, string? strengths, string? weaknesses, string? howToWin)
    {
        Name = Guard.MaxLength(Guard.NotNullOrWhiteSpace(name).Trim(), 100);
        Website = CrmText.Optional(website, 200);
        Strengths = CrmText.Optional(strengths, 1000);
        Weaknesses = CrmText.Optional(weaknesses, 1000);
        HowToWin = CrmText.Optional(howToWin, 1000);
    }
}

/// <summary>Small text rules the CRM's records share.</summary>
public static partial class CrmText
{
    private static readonly HashSet<string> FreeMailDomains = new(StringComparer.OrdinalIgnoreCase)
    {
        "gmail.com", "googlemail.com", "yahoo.com", "yahoo.co.in", "hotmail.com", "outlook.com", "live.com", "msn.com",
        "icloud.com", "me.com", "aol.com", "proton.me", "protonmail.com", "rediffmail.com", "zoho.com", "yandex.com", "gmx.com", "mail.com",
    };

    private static readonly string[] CompanySuffixes = ["private limited", "pvt ltd", "pvt. ltd.", "limited", "ltd", "pvt", "private", "inc", "llc", "llp", "corp", "corporation", "co", "company", "plc", "gmbh"];

    public static string? Optional(string? value, int maxLength)
        => string.IsNullOrWhiteSpace(value) ? null : Guard.MaxLength(value.Trim(), maxLength);

    public static string Currency(string? value)
    {
        string code = (value ?? string.Empty).Trim().ToUpperInvariant();
        return code.Length == 3 && code.All(char.IsLetter) ? code : throw new DomainRuleException("CRM_CURRENCY", "Give the currency as a three-letter code, such as INR or USD.");
    }

    public static string Colour(string? value)
    {
        string colour = (value ?? string.Empty).Trim();
        return ColourPattern().IsMatch(colour) ? colour.ToUpperInvariant() : throw new DomainRuleException("CRM_COLOUR", "Give the colour as #RRGGBB.");
    }

    /// <summary>A website or email reduced to its domain: no scheme, "www.", path or user, lower case.</summary>
    public static string? Domain(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        string text = value.Trim().ToLowerInvariant();
        int at = text.LastIndexOf('@');
        if (at >= 0)
        {
            text = text[(at + 1)..];
        }

        int scheme = text.IndexOf("://", StringComparison.Ordinal);
        if (scheme >= 0)
        {
            text = text[(scheme + 3)..];
        }

        int end = text.IndexOfAny(['/', '?', '#', ':']);
        if (end >= 0)
        {
            text = text[..end];
        }

        if (text.StartsWith("www.", StringComparison.Ordinal))
        {
            text = text[4..];
        }

        return text.Contains('.', StringComparison.Ordinal) && text.Length <= 200 ? text : null;
    }

    /// <summary>A company name for matching: lower case, letters and digits only, legal suffixes dropped.</summary>
    public static string NameKey(string name)
    {
        string text = (name ?? string.Empty).Trim().ToLowerInvariant().Replace('&', ' ');
        bool trimmed = true;
        while (trimmed)
        {
            trimmed = false;
            foreach (string suffix in CompanySuffixes)
            {
                if (text.EndsWith(" " + suffix, StringComparison.Ordinal))
                {
                    text = text[..^(suffix.Length + 1)].TrimEnd(' ', ',', '.');
                    trimmed = true;
                }
            }
        }

        if (text.StartsWith("the ", StringComparison.Ordinal))
        {
            text = text[4..];
        }

        string key = new([.. text.Where(char.IsLetterOrDigit)]);
        return key.Length > 200 ? key[..200] : key;
    }

    public static bool IsFreeMail(string? email) => Domain(email) is { } domain && email!.Contains('@', StringComparison.Ordinal) && FreeMailDomains.Contains(domain);

    public static string? Email(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        string email = value.Trim().ToLowerInvariant();
        return EmailPattern().IsMatch(email) && email.Length <= 256 ? email : throw new DomainRuleException("CRM_EMAIL", $"\"{value.Trim()}\" is not a valid email address.");
    }

    [GeneratedRegex("^#[0-9A-Fa-f]{6}$")]
    private static partial Regex ColourPattern();

    [GeneratedRegex(@"^[^@\s]+@[^@\s]+\.[^@\s]+$")]
    private static partial Regex EmailPattern();
}
