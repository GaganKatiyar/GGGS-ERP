using System.Text.Json;
using Gggs.BuildingBlocks.Domain.Exceptions;
using Gggs.Modules.Compensation.Domain;
using Gggs.Modules.Compliance.Contracts;
using Gggs.Modules.Compliance.Domain;
using Gggs.Modules.Payroll.Application;
using Gggs.Modules.Payroll.Contracts;
using Gggs.Modules.Organization.Contracts;
using Gggs.Modules.Payroll.Domain;
using Gggs.Modules.Project.Contracts;
using Gggs.Modules.ProjectFinancials.Domain;
using Shouldly;

namespace Gggs.Money.UnitTests;

public sealed class FormulaTests
{
    private static readonly Dictionary<string, decimal> Values = new() { ["BASIC"] = 120000m, ["GROSS"] = 18000m, ["CTC"] = 50000m };

    [Theory]
    [InlineData("MIN(BASIC * 0.5, 50000)", 50000)]
    [InlineData("BASIC * 0.4 + 100", 48100)]
    [InlineData("IF(GROSS <= 21000, GROSS * 0.0075, 0)", 135)]
    [InlineData("ROUND(CTC / 3, 2)", 16666.67)]
    [InlineData("-(BASIC - CTC) / 2", -35000)]
    [InlineData("BASIC / 0", 0)]
    public void Evaluates(string formula, double expected) => Formula.Evaluate(formula, Values).ShouldBe((decimal)expected);

    [Theory]
    [InlineData("BASIC * ")]
    [InlineData("BASIC; DROP TABLE")]
    [InlineData("SQRT(BASIC)")]
    [InlineData("UNKNOWN * 2")]
    public void Rejects(string formula) => Should.Throw<DomainRuleException>(() => Formula.Evaluate(formula, Values));

    [Fact]
    public void Validate_NamesTheUnknownCode()
        => Should.Throw<DomainRuleException>(() => Formula.Validate("BASIC + DA", ["BASIC", "CTC"])).Message.ShouldContain("DA");

    [Fact]
    public void References_AreTheVariablesNotTheFunctions()
        => Formula.References("MIN(basic, CTC * 0.1)").ShouldBe(["BASIC", "CTC"], ignoreOrder: true);
}

public sealed class SalaryBreakdownTests
{
    internal static ComponentRule Rule(string code, ComponentKind kind, CalculationType type, decimal? value = null, string? percentOf = null, bool pf = false, bool esi = true, int order = 0, bool taxable = true)
        => new(Guid.NewGuid(), code, code, kind, type, value, percentOf, null, null, taxable, pf, esi, kind == ComponentKind.Earning, true, true, order);

    internal static IReadOnlyList<ComponentRule> Standard() =>
    [
        Rule("BASIC", ComponentKind.Earning, CalculationType.Percentage, 40m, "CTC", pf: true, order: 1),
        Rule("HRA", ComponentKind.Earning, CalculationType.Percentage, 50m, "BASIC", order: 2),
        Rule("SPECIAL", ComponentKind.Earning, CalculationType.Balancing, order: 3),
        Rule(StatutoryKeys.ProvidentFundEmployer, ComponentKind.EmployerContribution, CalculationType.Statutory, esi: false, order: 4, taxable: false),
        Rule(StatutoryKeys.StateInsuranceEmployer, ComponentKind.EmployerContribution, CalculationType.Statutory, esi: false, order: 5, taxable: false),
        Rule(StatutoryKeys.Gratuity, ComponentKind.EmployerContribution, CalculationType.Statutory, esi: false, order: 6, taxable: false),
    ];

    internal static readonly ProvidentFundConfig Pf = new(12m, 8.33m, 3.67m, 15000m, true, true, 0.5m, 0.5m, 58);
    internal static readonly StateInsuranceConfig Esi = new(0.75m, 3.25m, 21000m);
    internal static readonly GratuityConfig Gratuity = new(15m, 26m, 5m, 2000000m, 4.81m);

    [Fact]
    public void AboveTheEsiThreshold_TheSpecialAllowanceTakesTheRest()
    {
        Breakdown breakdown = SalaryBreakdown.Calculate(600_000m, Standard(), new CtcRules(Pf, Esi, Gratuity, true));
        breakdown.Amount("BASIC").ShouldBe(20000m);
        breakdown.Amount("PF_ER").ShouldBe(1800m);
        breakdown.Amount("GRATUITY").ShouldBe(962m);
        breakdown.EsiApplies.ShouldBeFalse();
        breakdown.Amount("SPECIAL").ShouldBe(17238m);
        breakdown.Lines.Sum(line => line.Monthly).ShouldBe(50000m, "the breakdown adds up to the CTC");
    }

    [Fact]
    public void WithinTheEsiThreshold_EmployerEsiIsCarvedOutOfTheCtc()
    {
        Breakdown breakdown = SalaryBreakdown.Calculate(240_000m, Standard(), new CtcRules(Pf, Esi, Gratuity, true));
        breakdown.EsiApplies.ShouldBeTrue();
        breakdown.Amount("PF_ER").ShouldBe(960m);
        breakdown.Amount("GRATUITY").ShouldBe(385m);
        breakdown.Amount("ESI_ER").ShouldBe(588m);
        breakdown.Amount("SPECIAL").ShouldBe(6067m);
        breakdown.Lines.Sum(line => line.Monthly).ShouldBe(20000m);
    }

    [Fact]
    public void ComponentsOverTheCtc_AreAnError()
    {
        IReadOnlyList<ComponentRule> greedy = [.. Standard().Select(rule => rule.Code == "BASIC" ? rule with { Value = 80m } : rule)];
        SalaryBreakdown.Calculate(600_000m, greedy, new CtcRules(Pf, Esi, Gratuity, true)).Errors.ShouldNotBeEmpty();
    }

    [Fact]
    public void ComponentsThatDependOnEachOther_AreAnError()
    {
        IReadOnlyList<ComponentRule> loop =
        [
            Rule("A", ComponentKind.Earning, CalculationType.Percentage, 10m, "B"),
            Rule("B", ComponentKind.Earning, CalculationType.Percentage, 10m, "A"),
        ];
        SalaryBreakdown.Calculate(600_000m, loop, new CtcRules(null, null, null, false)).Errors.ShouldHaveSingleItem();
    }
}

public sealed class StatutoryMathTests
{
    [Fact]
    public void ProvidentFund_IsCappedAtTheWageCeiling_AndSplitIntoPension()
    {
        ProvidentFundFigures pf = ProvidentFundMath.Calculate(20000m, SalaryBreakdownTests.Pf, age: 30);
        pf.EmployeeShare.ShouldBe(1800m);
        pf.PensionShare.ShouldBe(1250m);
        pf.EmployerShare.ShouldBe(550m);
        pf.EdliCharge.ShouldBe(75m);
        pf.AdminCharge.ShouldBe(75m);
    }

    [Fact]
    public void ProvidentFund_AbovePensionAge_HasNoPensionShare()
    {
        ProvidentFundFigures pf = ProvidentFundMath.Calculate(20000m, SalaryBreakdownTests.Pf, age: 59);
        pf.PensionShare.ShouldBe(0m);
        pf.EmployerShare.ShouldBe(1800m);
    }

    [Theory]
    [InlineData(30000, 10, 200)]
    [InlineData(30000, 2, 300)]
    [InlineData(20000, 10, 0)]
    [InlineData(0, 10, 0)]
    public void ProfessionalTax_FollowsTheStateSlabs(double gross, int month, double expected)
        => StatutoryMath.ProfessionalTax((decimal)gross, new ProfessionalTaxConfig([new(0m, 0m), new(25000m, 200m, 300m)]), month).ShouldBe((decimal)expected);

    [Fact]
    public void Gratuity_CountsAPartYearOverSixMonths()
    {
        (decimal years, decimal amount, bool eligible) = StatutoryMath.Gratuity(30000m, new DateOnly(2019, 1, 10), new DateOnly(2026, 10, 16), SalaryBreakdownTests.Gratuity);
        eligible.ShouldBeTrue();
        years.ShouldBe(7.75m);
        amount.ShouldBe(138462m, "8 years × 30,000 × 15 / 26");
    }

    [Fact]
    public void Gratuity_IsNothingBeforeFiveYears()
        => StatutoryMath.Gratuity(30000m, new DateOnly(2023, 1, 1), new DateOnly(2026, 10, 16), SalaryBreakdownTests.Gratuity).Amount.ShouldBe(0m);
}

public sealed class TaxMathTests
{
    internal static readonly IncomeTaxConfig Tax = new(
        "2025-26",
        new IncomeTaxRegime(75000m, [new(0m, 0m), new(400000m, 5m), new(800000m, 10m), new(1200000m, 15m), new(1600000m, 20m), new(2000000m, 25m), new(2400000m, 30m)], 1200000m, 60000m, true, false, 25m),
        new IncomeTaxRegime(50000m, [new(0m, 0m), new(250000m, 5m), new(500000m, 20m), new(1000000m, 30m)], 500000m, 12500m, false, true, 37m),
        4m,
        [new(5000000m, 10m), new(10000000m, 15m)],
        new Dictionary<string, decimal> { ["80C"] = 150000m, ["80D"] = 25000m });

    private static TaxInput Year(TaxRegime regime, decimal monthlyTaxable, DeclarationFacts? declaration = null, decimal basic = 0, decimal hra = 0, decimal pf = 0)
        => new(regime, 12, 11, monthlyTaxable, monthlyTaxable, basic, basic, hra, hra, 0, 0, pf, pf, YearToDate.None, declaration);

    [Fact]
    public void SlabTax_IsProgressive() => TaxMath.SlabTax(1_000_000m, Tax.NewRegime.Slabs).ShouldBe(40000m);

    [Fact]
    public void NewRegime_UpToTwelveLakhTaxable_PaysNothing()
        => TaxMath.Project(Year(TaxRegime.New, 1_275_000m / 12), Tax).AnnualTax.ShouldBe(0m);

    [Fact]
    public void NewRegime_JustAboveTheRebate_GetsMarginalRelief()
    {
        TaxComputation tax = TaxMath.Project(Year(TaxRegime.New, 1_285_000m / 12), Tax);
        tax.TaxableIncome.ShouldBe(1_210_000m);
        tax.TaxBeforeRebate.ShouldBe(61500m);
        tax.AnnualTax.ShouldBe(10400m, "tax is capped at the 10,000 above the limit, plus cess");
    }

    [Fact]
    public void MonthlyTds_SpreadsTheYearsTax()
    {
        TaxComputation tax = TaxMath.Project(Year(TaxRegime.New, 150000m), Tax);
        tax.AnnualTax.ShouldBe(150800m);
        tax.MonthlyTds.ShouldBe(12567m);
    }

    [Fact]
    public void OldRegime_CountsHraChapterViaAndPf()
    {
        var declaration = new DeclarationFacts(TaxRegime.Old, [("80C", 100000m), ("80D", 40000m)], 25000m, true, 0, 0, 0);
        TaxComputation tax = TaxMath.Project(Year(TaxRegime.Old, 100000m, declaration, basic: 40000m, hra: 20000m, pf: 1800m), Tax);
        tax.HraExemption.ShouldBe(240000m, "the least of HRA received, rent less 10% of basic, and half of basic");
        tax.ChapterVIA.ShouldBe(100000m + 21600m + 25000m, "80C counts the year's PF; 80D is capped at 25,000");
        tax.StandardDeduction.ShouldBe(50000m);
        tax.BasicYear.ShouldBe(480000m);
        tax.HraYear.ShouldBe(240000m);
        tax.Sections.ShouldBe([new TaxSectionClaim("80C", 121600m), new TaxSectionClaim("80D", 25000m)], "each section after its limit, for the payslip's TDS working");
    }

    [Fact]
    public void A_projection_saved_before_the_breakdown_existed_still_reads()
    {
        const string old = """{"Regime":"New","MonthsRemaining":7,"GrossTaxableYear":1743768,"StandardDeduction":75000,"HraExemption":0,"ProfessionalTax":0,"ChapterVIA":0,"TaxableIncome":1668770,"TaxBeforeRebate":133754,"Rebate":0,"Surcharge":0,"Cess":5350,"AnnualTax":139104,"AlreadyDeducted":57960,"MonthlyTds":11592}""";
        TaxComputation tax = JsonSerializer.Deserialize<TaxComputation>(old)!;
        tax.BasicYear.ShouldBeNull();
        tax.OtherIncome.ShouldBe(0m);
        tax.Sections.ShouldBeNull();
    }

    [Theory]
    [InlineData(5_100_000, 70_000, 1_227_200)] // tax 11,10,000; at 50 lakh 10,80,000 without surcharge, plus the 1,00,000 above it
    [InlineData(6_000_000, 138_000, 1_578_720)] // far enough above: the full 10% of 13,80,000
    [InlineData(10_100_000, 328_000, 3_055_520)] // tax 26,10,000; at 1 crore 25,80,000 + 10%, plus the 1,00,000 above it
    public void Surcharge_NeverTakesMoreThanTheIncomeAboveItsThreshold(int taxable, int surcharge, int annual)
    {
        TaxComputation tax = TaxMath.Project(Year(TaxRegime.New, (taxable + 75_000m) / 12), Tax);
        tax.TaxableIncome.ShouldBe(taxable);
        tax.Surcharge.ShouldBe(surcharge);
        tax.AnnualTax.ShouldBe(annual, "tax and surcharge, plus 4% cess");
    }

    [Fact]
    public void WithoutAPan_TaxIsAtLeastTwentyPercent()
    {
        TaxComputation tax = TaxMath.Project(Year(TaxRegime.New, 150_000m) with { HasPan = false }, Tax);
        tax.AnnualTax.ShouldBe(345_000m, "20% of 17,25,000, more than the normal 1,50,800");
        tax.WithoutPan.ShouldBe(194_200m);
        tax.MonthlyTds.ShouldBe(28_750m);

        TaxComputation high = TaxMath.Project(Year(TaxRegime.New, 6_075_000m / 12) with { HasPan = false }, Tax);
        high.AnnualTax.ShouldBe(1_578_720m, "the normal rate is already above 20%");
        high.WithoutPan.ShouldBe(0m);

        TaxMath.Project(Year(TaxRegime.New, 1_275_000m / 12) with { HasPan = false }, Tax).AnnualTax.ShouldBe(0m, "nothing is due, so nothing is deducted");
    }

    [Theory]
    [InlineData(59, 75_400)] // 12,500 + 60,000, plus cess
    [InlineData(60, 72_800)] // 10,000 + 60,000
    [InlineData(80, 62_400)] // 60,000
    public void OldRegime_ExemptsMoreFromSixtyAndEighty(int age, int annual)
        => TaxMath.Project(Year(TaxRegime.Old, 850_000m / 12) with { AgeInYear = age }, Tax).AnnualTax.ShouldBe(annual);

    [Fact]
    public void NewRegime_IsTheSameAtEveryAge()
        => TaxMath.Project(Year(TaxRegime.New, 150_000m) with { AgeInYear = 82 }, Tax).AnnualTax.ShouldBe(150_800m);

    [Theory]
    [InlineData(1967, 3, 31, 60)]
    [InlineData(1967, 4, 1, 60)] // turns 60 the day before the birthday, 31 March
    [InlineData(1967, 4, 2, 59)]
    public void SeniorAge_IsTheOneReachedByTheEndOfTheTaxYear(int year, int month, int day, int expected)
        => RunService.AgeInTaxYear(new DateOnly(year, month, day), new DateOnly(2026, 10, 1)).ShouldBe(expected);

    [Theory]
    [InlineData(4, 12)]
    [InlineData(10, 6)]
    [InlineData(3, 1)]
    public void MonthsRemaining_RunToMarch(int month, int expected) => TaxMath.MonthsRemaining(new DateOnly(2026, month, 1)).ShouldBe(expected);
}

public sealed class PayCalculatorTests
{
    private static PayContext Context(IReadOnlyList<SalarySegment> segments, DateOnly? joined = null, decimal lop = 0)
        => new(
            Guid.NewGuid(), "E1", "Test", null, null, new DateOnly(2026, 10, 1), new DateOnly(2026, 10, 31), ProrationBasis.CalendarDays, joined, null,
            segments, lop, [], [], new RulesInForce(null, null, null, null, null, null), 30, "IN-KA", null, TaxRegime.New, YearToDate.None, true, true, true);

    private static decimal Basic(PayResult result) => result.Lines.Single(line => line.Code == "BASIC").Amount;

    private static ComponentRule Terminal(string code, PayrollInputKind kind, bool taxable, ComponentKind componentKind = ComponentKind.Earning)
        => new(Guid.NewGuid(), code, code, componentKind, CalculationType.Input, null, null, null, kind, taxable, false, false, false, false, true, 45);

    [Fact]
    public void A_settlement_with_no_salary_left_pays_its_lines_and_recoveries_only()
    {
        PayContext context = Context([]) with
        {
            Inputs =
            [
                new InputLine(Terminal("GRATUITY_PAY", PayrollInputKind.Gratuity, taxable: false), 120_000m, "Gratuity"),
                new InputLine(Terminal("NOTICE_PAY", PayrollInputKind.NoticePay, taxable: true), 30_000m, "Pay in lieu of notice"),
                new InputLine(Terminal("RECOVERY", PayrollInputKind.Deduction, taxable: false, ComponentKind.Deduction), 5_000m, "Laptop not returned"),
            ],
            InputsOnly = true,
        };

        PayResult result = PayCalculator.Calculate(context);
        result.Status.ShouldBe(ItemStatus.Ok);
        result.Gross.ShouldBe(150_000m);
        result.TaxableEarnings.ShouldBe(30_000m, "gratuity within its limit is tax-free");
        result.Deductions.ShouldBe(5_000m, "no income-tax rule in force here, so recoveries only");
        result.Net.ShouldBe(145_000m);
        result.Lines.ShouldNotContain(line => line.Code == "BASIC");
    }

    [Fact]
    public void Without_the_settlement_flag_a_month_with_no_salary_is_an_error()
        => PayCalculator.Calculate(Context([])).Status.ShouldBe(ItemStatus.Error);

    [Fact]
    public void JoiningMidMonth_PaysTheDaysEmployed()
    {
        PayResult result = PayCalculator.Calculate(Context([new SalarySegment(Guid.NewGuid(), 600_000m, SalaryBreakdownTests.Standard(), true, new DateOnly(2026, 10, 16), null)], joined: new DateOnly(2026, 10, 16)));
        result.PaidDays.ShouldBe(16m);
        Basic(result).ShouldBe(10323m, "20,000 × 16 / 31");
    }

    [Fact]
    public void LossOfPay_ReducesProratedComponents()
    {
        PayResult result = PayCalculator.Calculate(Context([new SalarySegment(Guid.NewGuid(), 600_000m, SalaryBreakdownTests.Standard(), true, new DateOnly(2024, 1, 1), null)], lop: 2));
        result.PaidDays.ShouldBe(29m);
        result.LopDays.ShouldBe(2m);
        Basic(result).ShouldBe(18710m, "20,000 × 29 / 31");
    }

    [Fact]
    public void ARevisionMidMonth_PaysEachSalaryForItsDays()
    {
        PayResult result = PayCalculator.Calculate(Context(
        [
            new SalarySegment(Guid.NewGuid(), 600_000m, SalaryBreakdownTests.Standard(), true, new DateOnly(2024, 1, 1), new DateOnly(2026, 10, 15)),
            new SalarySegment(Guid.NewGuid(), 1_200_000m, SalaryBreakdownTests.Standard(), true, new DateOnly(2026, 10, 16), null),
        ]));
        Basic(result).ShouldBe(30323m, "20,000 × 15/31 + 40,000 × 16/31");
        result.AnnualCtc.ShouldBe(1_200_000m);
    }

    private static StatutoryRuleVersion Version<T>(StatutoryRuleType type, T config)
        => new(Guid.NewGuid(), type.ToString(), type, "IN", null, 1, new DateOnly(2020, 4, 1), null, type.ToString(), JsonSerializer.Serialize(config, StatutoryJson.Options));

    [Fact]
    public void StateInsurance_RunsToTheEndOfItsContributionPeriod()
    {
        PayContext raised = Context([new SalarySegment(Guid.NewGuid(), 360_000m, SalaryBreakdownTests.Standard(), false, new DateOnly(2024, 1, 1), null)])
            with { Rules = new RulesInForce(null, Version(StatutoryRuleType.StateInsurance, SalaryBreakdownTests.Esi), null, null, null, null) };

        PayCalculator.Calculate(raised).Lines.ShouldNotContain(line => line.Code == StatutoryKeys.StateInsuranceEmployee, "30,000 is above the 21,000 limit");

        PayResult covered = PayCalculator.Calculate(raised with { StateInsuranceCovered = true });
        covered.Lines.Single(line => line.Code == StatutoryKeys.StateInsuranceEmployee).Amount.ShouldBe(225m, "0.75% of the full 30,000");
        covered.Lines.Single(line => line.Code == StatutoryKeys.StateInsuranceEmployer).Amount.ShouldBe(975m, "3.25%");
    }

    [Theory]
    [InlineData(2026, 4, 2026, 4)]
    [InlineData(2026, 9, 2026, 4)]
    [InlineData(2026, 10, 2026, 10)]
    [InlineData(2027, 3, 2026, 10)]
    public void ContributionPeriods_StartInAprilAndOctober(int year, int month, int startYear, int startMonth)
        => StateInsurancePeriod.Start(new DateOnly(year, month, 1)).ShouldBe(new DateOnly(startYear, startMonth, 1));

    [Fact]
    public void WithoutAPan_TheMonthDeductsAtTwentyPercent_AndSaysWhy()
    {
        PayContext context = Context([new SalarySegment(Guid.NewGuid(), 4_800_000m, SalaryBreakdownTests.Standard(), false, new DateOnly(2024, 1, 1), null)])
            with { Rules = new RulesInForce(null, null, null, null, Version(StatutoryRuleType.IncomeTax, TaxMathTests.Tax), null) };
        decimal Tds(PayResult result) => result.Lines.Single(line => line.Code == StatutoryKeys.IncomeTax).Amount;

        PayResult known = PayCalculator.Calculate(context);
        Tds(known).ShouldBe(48_750m, "2,92,500 on 23,25,000 over six months");
        known.Issues.ShouldNotContain(issue => issue.Contains("PAN", StringComparison.Ordinal));

        PayResult unknown = PayCalculator.Calculate(context with { HasPan = false });
        Tds(unknown).ShouldBe(77_500m, "20% of 23,25,000 over six months");
        unknown.Issues.ShouldContain(issue => issue.Contains("No PAN", StringComparison.Ordinal));
    }

    [Fact]
    public void EarlierSalary_CountsForTax_AndCannotHaveMoreTaxThanPay()
    {
        TaxDeclaration declaration = TaxDeclaration.Start(Guid.NewGuid(), 2026, TaxRegime.New);
        Should.Throw<DomainRuleException>(() => declaration.EarlierSalary(100m, 200m)).ErrorCode.ShouldBe("DECLARATION_EARLIER_SALARY");
        declaration.EarlierSalary(600_000m, 40_000m);
        DeclarationService.Facts(declaration).PreviousEmployerIncome.ShouldBe(600_000m);
        DeclarationService.Facts(declaration).PreviousEmployerTds.ShouldBe(40_000m);
    }

    [Fact]
    public void NoSalary_IsAnError()
    {
        PayResult result = PayCalculator.Calculate(Context([]));
        result.Status.ShouldBe(ItemStatus.Error);
        result.Net.ShouldBe(0m);
    }

    [Fact]
    public void AmountInWords_UsesLakhAndCrore()
        => Gggs.Modules.Payroll.Application.AmountInWords.Of(12_45_678.50m).ShouldBe("Rupees Twelve Lakh Forty-Five Thousand Six Hundred Seventy-Eight and Fifty Paise only");
}

public sealed class ComplianceRuleTests
{
    [Fact]
    public void Configurations_AreCheckedAgainstTheirScheme()
    {
        Should.Throw<DomainRuleException>(() => StatutoryConfigValidator.Normalise(StatutoryRuleType.StateInsurance, """{"employeeRate":140,"employerRate":3.25,"wageThreshold":21000}"""));
        Should.Throw<DomainRuleException>(() => StatutoryConfigValidator.Normalise(StatutoryRuleType.ProfessionalTax, """{"slabs":[{"from":5000,"amount":200}]}"""));
        Should.Throw<DomainRuleException>(() => StatutoryConfigValidator.Normalise(StatutoryRuleType.ProvidentFund, "not json"));

        string normalised = StatutoryConfigValidator.Normalise(StatutoryRuleType.ProfessionalTax, """{"slabs":[{"from":25000,"amount":200},{"from":0,"amount":0}]}""");
        JsonDocument.Parse(normalised).RootElement.GetProperty("slabs")[0].GetProperty("from").GetDecimal().ShouldBe(0m, "slabs are stored in order");
    }

    [Fact]
    public void EverySeededRule_IsValid()
    {
        foreach (RuleSeed seed in IndiaStatutoryDefaults.Rules)
        {
            Should.NotThrow(() => StatutoryConfigValidator.Normalise(seed.Type, JsonSerializer.Serialize(seed.Configuration, seed.Configuration.GetType(), StatutoryJson.Options)), seed.Code);
        }
    }

    [Fact]
    public void APublishedRule_CannotBeEdited_AndANewVersionClosesTheOld()
    {
        StatutoryRule rule = StatutoryRule.Draft("IN-ESI", "ESI", StatutoryRuleType.StateInsurance, "IN", null, 1, new DateOnly(2019, 7, 1), "{}", null, null);
        rule.Publish(DateTime.UtcNow);
        Should.Throw<DomainRuleException>(() => rule.Edit("ESI", new DateOnly(2019, 7, 1), "{}", null, null));
        Should.Throw<DomainRuleException>(() => rule.SupersedeFrom(new DateOnly(2019, 7, 1)));
        rule.SupersedeFrom(new DateOnly(2027, 4, 1));
        rule.EffectiveTo.ShouldBe(new DateOnly(2027, 3, 31));
        rule.InForceOn(new DateOnly(2027, 4, 1)).ShouldBeFalse();
    }

    [Fact]
    public void StateRules_NeedAState()
        => Should.Throw<DomainRuleException>(() => StatutoryRule.Draft("PT", "PT", StatutoryRuleType.ProfessionalTax, "IN", null, 1, new DateOnly(2025, 4, 1), "{}", null, null));

    [Fact]
    public void FilingPeriods_FollowTheFinancialYear()
    {
        FilingPeriod quarter = FilingCalendar.PeriodOf(FilingFrequency.Quarterly, new DateOnly(2026, 10, 16));
        quarter.Start.ShouldBe(new DateOnly(2026, 10, 1));
        quarter.End.ShouldBe(new DateOnly(2026, 12, 31));
        quarter.Label.ShouldBe("Q3 FY2026-27");
        FilingCalendar.DueDate(quarter, 1, 31).ShouldBe(new DateOnly(2027, 1, 31));

        FilingPeriod year = FilingCalendar.PeriodOf(FilingFrequency.Annual, new DateOnly(2027, 2, 1));
        year.Start.ShouldBe(new DateOnly(2026, 4, 1));
        FilingCalendar.DueDate(year, 3, 15).ShouldBe(new DateOnly(2027, 6, 15));

        FilingPeriod january = FilingCalendar.PeriodOf(FilingFrequency.Monthly, new DateOnly(2027, 1, 20));
        FilingCalendar.DueDate(january, 1, 30).ShouldBe(new DateOnly(2027, 2, 28), "a due day past the month's end falls on its last day");
    }
}

public sealed class CompensationRuleTests
{
    private static EquityGrant Grant(int frequency) => EquityGrant.Create(Guid.NewGuid(), new GrantDetails("ESOP", new DateOnly(2024, 1, 1), 4800m, 10m, 60m, null, null, 48, 12, frequency, null));

    [Fact]
    public void Vesting_StartsAtTheCliff_AndEndsWithEveryUnit()
    {
        EquityGrant grant = Grant(1);
        IReadOnlyList<VestingEvent> schedule = grant.Schedule();
        schedule.Count.ShouldBe(37);
        schedule[0].ShouldBe(new VestingEvent(new DateOnly(2025, 1, 1), 1200m, 1200m));
        schedule[^1].Cumulative.ShouldBe(4800m);
        grant.VestedOn(new DateOnly(2024, 12, 31)).ShouldBe(0m);
        grant.VestedOn(new DateOnly(2026, 1, 15)).ShouldBe(2400m);
    }

    [Fact]
    public void YearlyVesting_HasFourEvents() => Grant(12).Schedule().Select(vest => vest.Units).ShouldBe([1200m, 1200m, 1200m, 1200m]);

    [Fact]
    public void OnlyVestedUnitsCanBeExercised()
    {
        EquityGrant grant = Grant(1);
        Should.Throw<DomainRuleException>(() => grant.Exercise(2500m, new DateOnly(2026, 1, 15)));
        grant.Exercise(2400m, new DateOnly(2026, 1, 15));
        grant.ExercisedUnits.ShouldBe(2400m);
    }

    [Fact]
    public void Bands_MeasureCompaRatioAndPosition()
    {
        var band = SalaryBand.Create(Guid.NewGuid(), "INR", 900_000m, 1_200_000m, 1_500_000m, new DateOnly(2024, 1, 1), null);
        band.CompaRatio(1_000_000m).ShouldBe(0.83m);
        band.Penetration(1_200_000m).ShouldBe(50m);
        band.Position(800_000m).ShouldBe("Below");
        Should.Throw<DomainRuleException>(() => SalaryBand.Create(Guid.NewGuid(), "INR", 1_300_000m, 1_200_000m, 1_500_000m, new DateOnly(2024, 1, 1), null));
    }

    [Fact]
    public void OnlyACorrectionCanLowerPay()
    {
        Should.Throw<DomainRuleException>(() => CompensationRevision.Propose(Guid.NewGuid(), 1_000_000m, "INR", null,
            new RevisionDetails(null, RevisionType.Merit, 900_000m, new DateOnly(2026, 4, 1), null, null, null, "Cut", null)));
        CompensationRevision.Propose(Guid.NewGuid(), 1_000_000m, "INR", null,
            new RevisionDetails(null, RevisionType.Correction, 900_000m, new DateOnly(2026, 4, 1), null, null, null, "Keyed wrongly", null)).IncreasePercent.ShouldBe(-10m);
    }

    [Fact]
    public void TheNewRegime_RefusesDeductions()
    {
        TaxDeclaration declaration = TaxDeclaration.Start(Guid.NewGuid(), 2026, TaxRegime.New);
        Should.Throw<DomainRuleException>(() => declaration.Declare(new DeclarationValues(TaxRegime.New, [new DeclarationItem("80C", "PPF", 150000m, null)], null, false, null, null, null, null)));
    }
}

public sealed class FinanceCalculatorTests
{
    private static readonly Guid Person = Guid.NewGuid();
    private static readonly Guid Role = Guid.NewGuid();
    private static readonly DateOnly Today = new(2026, 10, 16);

    private static ProjectFinancialFacts Project(string billing, decimal progress = 0, IReadOnlyList<MilestoneFact>? milestones = null) => new(
        Guid.NewGuid(), "P1", "Project", "Active", billing, "INR", 500000m, 400000m, 300000m, null, null, null, null, new DateOnly(2026, 9, 1), new DateOnly(2026, 10, 16),
        progress, milestones ?? [],
        [new ProjectAllocation(Guid.NewGuid(), Guid.NewGuid(), "P1", "Project", "Active", Person, Role, "Developer", 100, new DateOnly(2026, 9, 1), null, true, 2500m, 1200m, true)]);

    private static FinanceInput Input(ProjectFinancialFacts project, IReadOnlyList<ProjectRate>? rates = null, IReadOnlyDictionary<Guid, decimal>? milestones = null) => new(
        project, null, null, milestones ?? new Dictionary<Guid, decimal>(),
        [new PlannedHours(Person, project.Id, new DateOnly(2026, 10, 5), true, 40m), new PlannedHours(Person, project.Id, new DateOnly(2026, 10, 6), false, 8m)],
        rates ?? [], [ProjectCost.Record(project.Id, new CostDetails(CostCategory.Vendor, new DateOnly(2026, 10, 1), 5000m, null, "Licences", null, false))], [], [], Today);

    [Fact]
    public void TimeAndMaterial_BillsBillableHoursAndCostsAllHours()
    {
        FinanceSummary summary = FinanceCalculator.Calculate(Input(Project("TimeAndMaterial")));
        summary.LabourCost.ShouldBe(48m * 1200m);
        summary.Revenue.ShouldBe(40m * 2500m);
        summary.ActualCost.ShouldBe((48m * 1200m) + 5000m);
        summary.Budget.ShouldBe(300000m, "the project's cost budget, with no budget lines");
    }

    [Fact]
    public void APersonalRateCard_BeatsTheTeamRate()
    {
        ProjectFinancialFacts project = Project("TimeAndMaterial");
        FinanceSummary summary = FinanceCalculator.Calculate(Input(project, [ProjectRate.Create(project.Id, null, Person, 2000m, 1000m, new DateOnly(2026, 1, 1))]));
        summary.LabourCost.ShouldBe(48000m);
        summary.Revenue.ShouldBe(80000m);
    }

    [Fact]
    public void FixedPrice_RecognisesTheContractValueByProgress()
        => FinanceCalculator.Calculate(Input(Project("FixedPrice", progress: 25m))).Revenue.ShouldBe(100000m, "25% of the 400,000 revenue target");

}

public sealed class PayslipTaxWorkingTests
{
    private static readonly DateOnly YearStart = new(2026, 4, 1);

    private static PayrollRunItem Month(decimal tds, TaxComputation? tax = null)
    {
        List<PayLine> lines =
        [
            new("BASIC", "Basic", ComponentKind.Earning, 60000m, true, 60000m),
            new("HRA", "House rent allowance", ComponentKind.Earning, 30000m, true, 30000m),
            new("SPECIAL", "Special allowance", ComponentKind.Earning, 55314m, true, 55314m),
        ];
        if (tds > 0)
        {
            lines.Add(new(StatutoryKeys.IncomeTax, "Income tax (TDS)", ComponentKind.Deduction, tds, false));
        }

        return PayrollRunItem.For(Guid.NewGuid(), new PayResult(
            Guid.NewGuid(), "E1", "Test", null, null, null, ItemStatus.Ok, 30, 30, 0, 1_743_768m, 145314m, 0, tds, 145314m - tds, 0, 145314m,
            lines, [], tax, null, [], null));
    }

    private static TaxComputation September(decimal? basicYear = null, decimal? hraYear = null)
        => new("New", 7, 1_743_768m, 75000m, 0, 0, 0, 1_668_770m, 133754m, 0, 0, 5350m, 139104m, 57960m, 11592m, basicYear, hraYear);

    private static List<(Guid, DateOnly, PayrollRunItem)> Year(TaxComputation september, out Guid payslipId)
    {
        List<(Guid, DateOnly, PayrollRunItem)> year = [.. Enumerable.Range(0, 5).Select(offset => (Guid.NewGuid(), YearStart.AddMonths(offset), Month(11592m)))];
        payslipId = Guid.NewGuid();
        year.Add((payslipId, YearStart.AddMonths(5), Month(11592m, september)));
        return year;
    }

    [Fact]
    public void Splits_the_years_salary_by_head_and_lists_tax_paid_by_month()
    {
        List<(Guid, DateOnly, PayrollRunItem)> year = Year(September(720000m, 360000m), out Guid id);
        PayslipTaxDetails details = PayslipTaxWorking.Build(id, YearStart, year)!;

        details.Heads.Single(head => head.Name == "Basic Salary").Gross.ShouldBe(720000m);
        details.Heads.Single(head => head.Name == "HRA").Gross.ShouldBe(360000m);
        details.Heads.Single(head => head.Name == "Any Other Allowance").Gross.ShouldBe(663768m, "the rest of the projected taxable salary");
        details.GrossSalary.ShouldBe(1_743_768m);
        details.TotalTax.ShouldBe(133754m);
        details.SurchargeAndCess.ShouldBe(5350m);
        details.DeductedTillDate.ShouldBe(69552m, "April to September, this month included");
        details.ToBeDeducted.ShouldBe(139104m - 69552m);
        details.MonthlyProjected.ShouldBe(11592m);
        details.Months.Count.ShouldBe(12);
        details.Months[5].Tds.ShouldBe(11592m);
        details.Months[6].Tds.ShouldBeNull("October is not paid yet");
        details.Months[0].Label.ShouldBe("APR");
    }

    [Fact]
    public void Estimates_basic_and_hra_for_projections_saved_without_them()
    {
        List<(Guid, DateOnly, PayrollRunItem)> year = Year(September(), out Guid id);
        PayslipTaxDetails details = PayslipTaxWorking.Build(id, YearStart, year)!;
        details.Heads.Single(head => head.Name == "Basic Salary").Gross.ShouldBe((60000m * 6) + (60000m * 6), "six months paid and six at this month's rate");
        details.Heads.Single(head => head.Name == "HRA").Gross.ShouldBe(360000m);
    }

    [Fact]
    public void Has_nothing_to_show_without_a_tax_projection()
    {
        Guid id = Guid.NewGuid();
        PayslipTaxWorking.Build(id, YearStart, [(id, YearStart, Month(0))]).ShouldBeNull();
    }
}

public sealed class EmployerTests
{
    private static readonly CompanyInfo Gggs = new(Guid.NewGuid(), "GGGS Technologies", "GGGS Technologies Pvt Ltd", "Outer Ring Road, Kannauj, Uttar Pradesh - 209737", "ABCDE1234F", "BLRA00001A");

    private static PayrollSettings Settings(string? name = null, string? address = null)
    {
        PayrollSettings settings = PayrollSettings.Defaults();
        settings.Update(new PayrollSettingsValues(30, ProrationBasis.CalendarDays, false, 8m, TaxRegime.New, "IN-KA", "INR", name, address, null, null, null, null));
        return settings;
    }

    [Fact]
    public void Payroll_settings_name_the_employer_when_they_have_one()
        => Employer.For(Settings("Acme Payroll Pvt Ltd", "1 Main Road"), [Gggs], Gggs.Id).ShouldBe(new EmployerDetails("Acme Payroll Pvt Ltd", "1 Main Road", null, null));

    [Fact]
    public void Otherwise_the_employees_company_does_with_its_legal_name_address_and_registrations()
        => Employer.For(Settings(), [Gggs], Gggs.Id).ShouldBe(new EmployerDetails("GGGS Technologies Pvt Ltd", Gggs.Address, "ABCDE1234F", "BLRA00001A"));

    [Fact]
    public void The_only_company_stands_in_for_an_employee_without_one()
        => Employer.For(Settings(), [Gggs], null).Name.ShouldBe("GGGS Technologies Pvt Ltd");

    [Fact]
    public void With_several_companies_and_none_chosen_nobody_is_guessed()
    {
        CompanyInfo other = Gggs with { Id = Guid.NewGuid(), LegalName = "Other Ltd" };
        Employer.For(Settings(), [Gggs, other], null).Name.ShouldBe(Employer.Unnamed);
    }
}
