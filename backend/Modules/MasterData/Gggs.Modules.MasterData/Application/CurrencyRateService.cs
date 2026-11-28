using Gggs.BuildingBlocks.Domain.Exceptions;
using Gggs.Data;
using Gggs.Modules.MasterData.Contracts;
using Gggs.Modules.MasterData.Domain;
using Gggs.Modules.MasterData.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace Gggs.Modules.MasterData.Application;

public sealed record CurrencyRateItem(Guid Id, DateOnly Month, string FromCurrency, string ToCurrency, decimal Rate);

public sealed record CurrencyRateBody(DateOnly Month, string FromCurrency, string ToCurrency, decimal Rate);

/// <summary>Monthly exchange rates: listing a financial year, entering a month, and converting.</summary>
internal sealed class CurrencyRateService(AppDbContext dbContext, IMasterDataLookup lookups) : ICurrencyRates
{
    /// <summary>The rates of the financial year starting in April of <paramref name="startYear"/>.</summary>
    public async Task<IReadOnlyList<CurrencyRateItem>> ListAsync(int startYear, CancellationToken cancellationToken)
    {
        var from = new DateOnly(startYear, 4, 1);
        DateOnly to = from.AddYears(1);
        return await dbContext.CurrencyRates.AsNoTracking()
            .Where(rate => rate.Month >= from && rate.Month < to)
            .OrderBy(rate => rate.Month).ThenBy(rate => rate.FromCurrency).ThenBy(rate => rate.ToCurrency)
            .Select(rate => new CurrencyRateItem(rate.Id, rate.Month, rate.FromCurrency, rate.ToCurrency, rate.Rate))
            .ToListAsync(cancellationToken);
    }

    /// <summary>Adds the month's rate for the pair, or changes it if there is one.</summary>
    public async Task<CurrencyRateItem> SaveAsync(CurrencyRateBody body, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(body);
        string from = CurrencyRate.NormalizeCurrency(body.FromCurrency);
        string to = CurrencyRate.NormalizeCurrency(body.ToCurrency);
        foreach (string code in new[] { from, to })
        {
            if (!await lookups.IsValidAsync(LookupLists.Currency, code, cancellationToken))
            {
                throw new DomainRuleException("CURRENCY_RATE_CURRENCY", $"'{code}' is not a currency this organisation uses.");
            }
        }

        DateOnly month = CurrencyRate.FirstOfMonth(body.Month);
        CurrencyRate? rate = await dbContext.CurrencyRates
            .FirstOrDefaultAsync(row => row.Month == month && row.FromCurrency == from && row.ToCurrency == to, cancellationToken);
        if (rate is null)
        {
            rate = CurrencyRate.Create(month, from, to, body.Rate);
            dbContext.CurrencyRates.Add(rate);
        }
        else
        {
            rate.Update(body.Rate);
        }

        await dbContext.SaveChangesAsync(cancellationToken);
        return new CurrencyRateItem(rate.Id, rate.Month, rate.FromCurrency, rate.ToCurrency, rate.Rate);
    }

    public async Task RemoveAsync(Guid id, CancellationToken cancellationToken)
    {
        CurrencyRate rate = await dbContext.CurrencyRates.FirstOrDefaultAsync(row => row.Id == id, cancellationToken)
            ?? throw new NotFoundException(nameof(CurrencyRate), id);
        dbContext.CurrencyRates.Remove(rate);
        await dbContext.SaveChangesAsync(cancellationToken);
    }

    public async Task<CurrencyConversion?> ConvertAsync(decimal amount, string fromCurrency, string toCurrency, DateOnly onDate, CancellationToken cancellationToken = default)
    {
        string from = CurrencyRate.NormalizeCurrency(fromCurrency);
        string to = CurrencyRate.NormalizeCurrency(toCurrency);
        DateOnly month = CurrencyRate.FirstOfMonth(onDate);
        if (from == to)
        {
            return new CurrencyConversion(amount, 1m, month);
        }

        // The latest month on or before the date, in either direction of the pair.
        var found = await dbContext.CurrencyRates.AsNoTracking()
            .Where(rate => rate.Month <= month
                && ((rate.FromCurrency == from && rate.ToCurrency == to) || (rate.FromCurrency == to && rate.ToCurrency == from)))
            .OrderByDescending(rate => rate.Month)
            .ThenBy(rate => rate.FromCurrency == from ? 0 : 1)
            .Select(rate => new { rate.Month, rate.FromCurrency, rate.Rate })
            .FirstOrDefaultAsync(cancellationToken);
        if (found is null)
        {
            return null;
        }

        decimal used = found.FromCurrency == from ? found.Rate : decimal.Round(1m / found.Rate, 8);
        return new CurrencyConversion(decimal.Round(amount * used, 2), used, found.Month);
    }
}
