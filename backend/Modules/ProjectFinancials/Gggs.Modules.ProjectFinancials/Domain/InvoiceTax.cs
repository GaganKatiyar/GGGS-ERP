using System.Text.RegularExpressions;

namespace Gggs.Modules.ProjectFinancials.Domain;

/// <summary>
/// The tax an invoice should carry, and why. <paramref name="NeedsCheck"/> is set when something needed to be
/// sure - the customer's country or state, or our own GSTIN - is missing.
/// </summary>
public sealed record InvoiceTaxAdvice(InvoiceTaxMode Mode, string Reason, bool NeedsCheck = false);

/// <summary>
/// Which GST a service invoice from an Indian company starts with: none for a customer abroad (export under
/// LUT), CGST and SGST for one in our own state, IGST for any other in India. Accounts can still change it.
/// </summary>
public static partial class InvoiceTax
{
    /// <summary>GST on services, in percent.</summary>
    public const decimal Rate = 18m;

    /// <summary>The first two digits of a GSTIN, by state code (the part after <c>IN-</c>).</summary>
    private static readonly Dictionary<string, string> GstStates = new(StringComparer.OrdinalIgnoreCase)
    {
        ["JK"] = "01", ["HP"] = "02", ["PB"] = "03", ["CH"] = "04", ["UT"] = "05", ["HR"] = "06", ["DL"] = "07", ["RJ"] = "08", ["UP"] = "09",
        ["BR"] = "10", ["SK"] = "11", ["AR"] = "12", ["NL"] = "13", ["MN"] = "14", ["MZ"] = "15", ["TR"] = "16", ["ML"] = "17", ["AS"] = "18",
        ["WB"] = "19", ["JH"] = "20", ["OR"] = "21", ["CT"] = "22", ["MP"] = "23", ["GJ"] = "24", ["DH"] = "26", ["MH"] = "27", ["KA"] = "29",
        ["GA"] = "30", ["LD"] = "31", ["KL"] = "32", ["TN"] = "33", ["PY"] = "34", ["AN"] = "35", ["TG"] = "36", ["AP"] = "37", ["LA"] = "38",
    };

    public static InvoiceTaxAdvice For(string? country, string? state, string? customerGstin, string? ourGstin)
    {
        string? registeredIn = StateOf(customerGstin);
        bool countryKnown = !string.IsNullOrWhiteSpace(country);
        if (countryKnown && !IsIndia(country!))
        {
            return new(InvoiceTaxMode.None, "The customer is outside India, so this is an export of services: no tax under LUT.");
        }

        if (!countryKnown && registeredIn is null && GstStateOf(state) is null)
        {
            return new(InvoiceTaxMode.None, "The customer's country is not on record, so no tax was added. For a customer in India, choose IGST or CGST and SGST.", NeedsCheck: true);
        }

        if (StateOf(ourGstin) is not { } ours)
        {
            return new(InvoiceTaxMode.Igst, "The customer is in India. Our own GSTIN is not on record, so check whether CGST and SGST apply instead of IGST.", NeedsCheck: true);
        }

        return (registeredIn ?? GstStateOf(state)) switch
        {
            null => new(InvoiceTaxMode.Igst, "The customer is in India but their state is not on record. Choose CGST and SGST if they are in our state.", NeedsCheck: true),
            { } theirs when theirs == ours => new(InvoiceTaxMode.CgstSgst, "The customer is in our own state: CGST and SGST."),
            _ => new(InvoiceTaxMode.Igst, "The customer is in another Indian state: IGST."),
        };
    }

    private static bool IsIndia(string country) => country.Trim().ToUpperInvariant() is "IN" or "IND" or "INDIA";

    private static string? StateOf(string? gstin) => gstin is not null && Gstin().IsMatch(gstin.Trim()) ? gstin.Trim()[..2] : null;

    private static string? GstStateOf(string? state)
    {
        string code = (state ?? string.Empty).Trim();
        return GstStates.GetValueOrDefault(code.StartsWith("IN-", StringComparison.OrdinalIgnoreCase) ? code[3..] : code);
    }

    [GeneratedRegex("^[0-9]{2}[A-Z]{5}[0-9]{4}[A-Z][0-9A-Z]{3}$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Gstin();
}
