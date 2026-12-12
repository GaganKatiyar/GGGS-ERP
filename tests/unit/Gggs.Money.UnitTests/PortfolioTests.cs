using Gggs.Modules.ProjectFinancials.Domain;
using Shouldly;

namespace Gggs.Money.UnitTests;

public sealed class PortfolioTests
{
    private static readonly DateOnly Today = new(2026, 11, 15);

    private static PortfolioProject Row(
        string model = "TimeAndMaterial",
        string currency = "INR",
        string? client = "Acme",
        string? department = "Delivery",
        string health = "Green",
        decimal revenue = 100,
        decimal cost = 60,
        decimal forecast = 100,
        decimal unbilled = 0,
        DateOnly? end = null) => new(Guid.NewGuid(), "P1", "Project", currency, model, client, department, health, revenue, cost, forecast, 0, unbilled, end ?? new DateOnly(2027, 1, 31));

    // ----- Rollups --------------------------------------------------------------------------------

    [Fact]
    public void Money_InDifferentCurrencies_IsNeverAddedTogether()
    {
        PortfolioDashboard dashboard = PortfolioRollup.Build([Row(currency: "INR", revenue: 1000, cost: 400), Row(currency: "USD", revenue: 10, cost: 4)], Today);

        dashboard.Currencies.Select(row => row.Currency).ShouldBe(["INR", "USD"]);
        dashboard.Currencies[0].Totals.Revenue.ShouldBe(1000);
        dashboard.Currencies[1].Totals.Revenue.ShouldBe(10);
    }

    [Fact]
    public void Margin_AddsUpByModelClientAndDepartment_LargestFirst()
    {
        CurrencyPortfolio inr = PortfolioRollup.Build(
            [
                Row("TimeAndMaterial", client: "Acme", department: "Data", revenue: 100, cost: 60),
                Row("TimeAndMaterial", client: "Globex", department: "Data", revenue: 200, cost: 220),
                Row("ManagedService", client: "Acme", department: null, revenue: 500, cost: 100),
                Row("NonBillable", client: null, department: "Data", revenue: 0, cost: 50),
            ],
            Today).Currencies.Single();

        inr.Totals.Projects.ShouldBe(4);
        inr.Totals.Margin.ShouldBe(370);
        inr.ByModel[0].Label.ShouldBe("ManagedService");
        RollupRow tm = inr.ByModel.Single(row => row.Label == "TimeAndMaterial");
        tm.Revenue.ShouldBe(300);
        tm.Margin.ShouldBe(20);
        tm.MarginPercent.ShouldBe(6.7m);
        inr.ByModel.Single(row => row.Label == "NonBillable").MarginPercent.ShouldBeNull("no revenue, so no percentage");
        inr.ByClient.Single(row => row.Label == "Acme").Margin.ShouldBe(440);
        inr.ByClient.Select(row => row.Label).ShouldContain("No client");
        inr.ByDepartment.Select(row => row.Label).ShouldContain("No department");
        inr.ByDepartment.Sum(row => row.Revenue).ShouldBe(inr.Totals.Revenue);
    }

    [Fact]
    public void Health_CountsEveryProjectOnce()
    {
        HealthCount health = PortfolioRollup.Build([Row(health: "Green"), Row(health: "Amber"), Row(currency: "USD", health: "Red"), Row(health: "NotAssessed")], Today).Health;

        health.ShouldBe(new HealthCount(1, 1, 1, 1));
    }

    [Fact]
    public void TheWatchList_IsWhatIsRedOrLosingMoney_WorstFirst()
    {
        CurrencyPortfolio inr = PortfolioRollup.Build(
            [Row(revenue: 100, cost: 50), Row(health: "Red", revenue: 100, cost: 50), Row(revenue: 100, cost: 300), Row(revenue: 100, cost: 120)],
            Today).Currencies.Single();

        inr.Watch.Select(row => row.Margin).ShouldBe([-200m, -20m, 50m]);
    }

    // ----- Forecast -------------------------------------------------------------------------------

    [Fact]
    public void WhatIsLeftToEarn_SpreadsOverTheMonthsLeft()
    {
        (IReadOnlyList<ForecastMonth> months, decimal later) = PortfolioRollup.Forecast([Row(revenue: 100, forecast: 400, end: new DateOnly(2027, 1, 31))], Today);

        months.Count.ShouldBe(PortfolioRollup.ForecastMonths);
        months[0].Month.ShouldBe(new DateOnly(2026, 11, 1));
        months.Take(3).Select(month => month.Revenue).ShouldBe([100m, 100m, 100m]);
        months[3].Revenue.ShouldBe(0);
        later.ShouldBe(0);
    }

    [Fact]
    public void ALongProject_PutsTheRestInLater()
    {
        (IReadOnlyList<ForecastMonth> months, decimal later) = PortfolioRollup.Forecast([Row(revenue: 0, forecast: 1200, end: new DateOnly(2027, 10, 31))], Today);

        months.Sum(month => month.Revenue).ShouldBe(600);
        later.ShouldBe(600);
    }

    [Fact]
    public void AProjectPastItsEnd_ExpectsTheRestNow_AndOneAheadOfForecastExpectsNothing()
    {
        PortfolioRollup.Forecast([Row(revenue: 100, forecast: 300, end: new DateOnly(2026, 6, 30))], Today).Months[0].Revenue.ShouldBe(200);
        PortfolioRollup.Forecast([Row(revenue: 500, forecast: 300)], Today).Months.Sum(month => month.Revenue).ShouldBe(0);
    }
}
