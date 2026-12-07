using Gggs.BuildingBlocks.Domain.Abstractions;
using Gggs.BuildingBlocks.Domain.Exceptions;
using Gggs.BuildingBlocks.Domain.Primitives;

namespace Gggs.Modules.MasterData.Domain;

/// <summary>
/// The rate one unit of <see cref="FromCurrency"/> buys in <see cref="ToCurrency"/> for a month
/// (USD → INR 84.50 for November 2026), entered by the organisation's finance team. Sales totals
/// and booking reconciliation convert with the rate of the booking's month.
/// </summary>
public sealed class CurrencyRate : AuditedAggregateRoot
{
    private CurrencyRate()
    {
        FromCurrency = null!;
        ToCurrency = null!;
    }

    /// <summary>The first day of the month the rate applies to.</summary>
    public DateOnly Month { get; private set; }

    public string FromCurrency { get; private set; }

    public string ToCurrency { get; private set; }

    public decimal Rate { get; private set; }

    public static CurrencyRate Create(DateOnly month, string fromCurrency, string toCurrency, decimal rate)
    {
        string from = NormalizeCurrency(fromCurrency);
        string to = NormalizeCurrency(toCurrency);
        if (from == to)
        {
            throw new DomainRuleException("CURRENCY_RATE_SAME", "Choose two different currencies.");
        }

        var created = new CurrencyRate { Month = FirstOfMonth(month), FromCurrency = from, ToCurrency = to };
        created.Update(rate);
        return created;
    }

    public void Update(decimal rate)
        => Rate = rate is > 0 and < 1_000_000
            ? decimal.Round(rate, 6)
            : throw new DomainRuleException("CURRENCY_RATE_INVALID", "The rate must be more than zero.");

    public static DateOnly FirstOfMonth(DateOnly day) => new(day.Year, day.Month, 1);

    public static string NormalizeCurrency(string code)
        => Guard.MaxLength(Guard.NotNullOrWhiteSpace(code).Trim().ToUpperInvariant(), 3);
}
