using Gggs.BuildingBlocks.Domain.Exceptions;
using Gggs.Modules.Project.Contracts;
using Gggs.Modules.ProjectFinancials.Domain;
using Shouldly;

namespace Gggs.Money.UnitTests;

/// <summary>Billing from the plan: which period a milestone bills, when it is ready, who is billed for what, and the request's life.</summary>
public sealed class BillingRequestTests
{
    private static readonly Guid Asha = Guid.NewGuid();
    private static readonly Guid Ravi = Guid.NewGuid();
    private static readonly Guid Karan = Guid.NewGuid();
    private static readonly DateOnly Start = new(2026, 8, 1);
    private static readonly DateOnly OctFrom = new(2026, 10, 1);
    private static readonly DateOnly OctTo = new(2026, 10, 31);

    private static string NameOf(Guid id) => id == Asha ? "Asha" : id == Ravi ? "Ravi" : "Karan";

    private static MilestoneFact Milestone(string name, DateOnly date, string status = "Planned", bool billable = true, bool acceptance = false, DateOnly? accepted = null)
        => new(Guid.NewGuid(), name, date, status == "Achieved" ? date : null, status, billable, acceptance, accepted);

    private static ProjectAllocation Seat(Guid person, string role, decimal? rate, DateOnly? from = null, DateOnly? to = null, bool billable = true) => new(
        Guid.NewGuid(), Guid.NewGuid(), "P1", "Project", "Active", person, Guid.NewGuid(), role, 100, from ?? Start, to, billable, rate, 10m, true);

    private static FinanceInput Input(IReadOnlyList<ProjectAllocation> team)
    {
        var project = new ProjectFinancialFacts(
            Guid.NewGuid(), "P1", "Project", "Active", "TimeAndMaterial", "USD", null, null, null, null, null, null, null, Start, new DateOnly(2027, 1, 31), 0, [], team);
        return new FinanceInput(project, null, null, new Dictionary<Guid, decimal>(), [], [], [], [], [], new DateOnly(2026, 11, 26));
    }

    private static BillingRequest Request(string billingType = "FixedPrice")
        => BillingRequest.Raise(Guid.NewGuid(), Guid.NewGuid(), "Build phase 1", billingType, "usd", null, null,
            [new BillingRequestLine(InvoiceLineKind.Milestone, "Build phase 1", null, null, 1, 36000, 36000)], Guid.NewGuid(), OctTo, "Cost centre 42");

    // ----- Periods and readiness -------------------------------------------------------------------

    [Fact]
    public void APeriod_RunsFromTheDayAfterThePreviousBillingMilestone_ToItsOwnDate()
    {
        MilestoneFact sep = Milestone("September", new DateOnly(2026, 9, 30));
        MilestoneFact oct = Milestone("October", OctTo);
        MilestoneFact delivery = Milestone("Design review", new DateOnly(2026, 10, 15), billable: false);
        MilestoneFact cancelled = Milestone("Cancelled", new DateOnly(2026, 10, 20), "Cancelled");

        BillingRules.PeriodOf([sep, oct, delivery, cancelled], oct, Start).ShouldBe((OctFrom, OctTo));
        BillingRules.PeriodOf([sep, oct], sep, Start).ShouldBe((Start, new DateOnly(2026, 9, 30)));
    }

    [Fact]
    public void ATimePeriod_IsReadyOnItsLastDay_AndAFixedPriceMilestoneOnceDeliveredAndAccepted()
    {
        MilestoneFact oct = Milestone("October", OctTo);
        BillingRules.IsReady("TimeAndMaterial", oct, OctTo, new DateOnly(2026, 10, 30)).ShouldBeFalse();
        BillingRules.IsReady("TimeAndMaterial", oct, OctTo, OctTo).ShouldBeTrue();

        BillingRules.IsReady("FixedPrice", Milestone("Build", OctTo), OctTo, new DateOnly(2026, 12, 1)).ShouldBeFalse("not delivered yet");
        BillingRules.IsReady("FixedPrice", Milestone("Build", OctTo, "Achieved", acceptance: true), OctTo, OctTo).ShouldBeFalse("waiting for the client");
        BillingRules.IsReady("FixedPrice", Milestone("Build", OctTo, "Achieved", acceptance: true, accepted: OctTo), OctTo, OctTo).ShouldBeTrue();
        BillingRules.IsReady("FixedPrice", Milestone("Build", OctTo, "Achieved"), OctTo, OctTo).ShouldBeTrue("no acceptance asked for");
        BillingRules.DaysLate(OctTo, new DateOnly(2026, 11, 26)).ShouldBe(26);
        BillingRules.DaysLate(OctTo, OctFrom).ShouldBe(0);
    }

    // ----- Who is billed for what ------------------------------------------------------------------

    [Fact]
    public void People_AreTheBillableTeamInThePeriod_AtTheirRate_WithNoHoursUntilTheyAreEntered()
    {
        FinanceInput input = Input(
        [
            Seat(Asha, "Tech lead", 55),
            Seat(Ravi, "Developer", 42),
            Seat(Karan, "Developer", 35, from: new DateOnly(2026, 10, 20)),
            Seat(Guid.NewGuid(), "Shadow", 20, billable: false),
            Seat(Guid.NewGuid(), "Left in September", 30, to: new DateOnly(2026, 9, 30)),
        ]);

        IReadOnlyList<PeriodPerson> people = BillingRules.People(input, OctFrom, OctTo);

        people.Select(person => person.EmployeeId).ShouldBe([Asha, Ravi, Karan], ignoreOrder: true);
        PeriodPerson asha = people.Single(person => person.EmployeeId == Asha);
        asha.Role.ShouldBe("Tech lead");
        asha.Rate.ShouldBe(55);
        people.Single(person => person.EmployeeId == Karan).OnFrom.ShouldBe(new DateOnly(2026, 10, 20));
    }

    [Fact]
    public void People_TakeTheRoleAndRateTheyHoldAtTheEndOfThePeriod()
    {
        FinanceInput input = Input([Seat(Asha, "Developer", 40, to: new DateOnly(2026, 10, 15)), Seat(Asha, "Senior developer", 50, from: new DateOnly(2026, 10, 16))]);

        PeriodPerson asha = BillingRules.People(input, OctFrom, OctTo).ShouldHaveSingleItem();

        asha.Role.ShouldBe("Senior developer");
        asha.Rate.ShouldBe(50);
    }

    // ----- The trigger: hours worked, hours to bill, banked hours, units ----------------------------

    private static IReadOnlyList<PeriodPerson> TriggerPeople(out FinanceInput input)
    {
        input = Input([Seat(Asha, "Tech lead", 55), Seat(Ravi, "Developer", 42), Seat(Karan, "Cloud hosting", 450) with { BillingUnit = "Per environment" }]);
        return BillingRules.People(input, OctFrom, OctTo);
    }

    [Fact]
    public void TheTrigger_BillsNoHoursUntilTheyAreEntered_AndOneUnitForAUnitRate()
    {
        TimeBilling bill = BillingRules.Bill(TriggerPeople(out _), new Dictionary<Guid, PersonAdjustment>(), new Dictionary<Guid, decimal>(), new HashSet<Guid>(), NameOf);

        BillingRequestLine karan = bill.Lines.ShouldHaveSingleItem();
        karan.EmployeeId.ShouldBe(Karan);
        karan.Unit.ShouldBe("Per environment");
        karan.Quantity.ShouldBe(1);
        karan.Amount.ShouldBe(450m);
        bill.Bank.ShouldBeEmpty();
    }

    [Fact]
    public void EnteredHours_AreBilledAtEachPersonsRate()
    {
        var adjustments = new Dictionary<Guid, PersonAdjustment> { [Asha] = new(Asha, 168, null, null, null) };

        TimeBilling bill = BillingRules.Bill(TriggerPeople(out _), adjustments, new Dictionary<Guid, decimal>(), new HashSet<Guid> { Karan }, NameOf);

        BillingRequestLine asha = bill.Lines.ShouldHaveSingleItem();
        asha.Quantity.ShouldBe(168);
        asha.CustomerHours.ShouldBe(168);
        asha.Amount.ShouldBe(168 * 55m);
    }

    [Fact]
    public void HoursNotBilled_AreBanked_AndBankedHoursCanCoverAShortMonth()
    {
        var adjustments = new Dictionary<Guid, PersonAdjustment>
        {
            [Asha] = new(Asha, 168, 160, null, null),
            [Ravi] = new(Ravi, 152, 152, 8, null),
            [Karan] = new(Karan, null, null, null, 2),
        };
        TimeBilling bill = BillingRules.Bill(TriggerPeople(out _), adjustments, new Dictionary<Guid, decimal> { [Ravi] = 10 }, new HashSet<Guid>(), NameOf);

        BillingRequestLine asha = bill.Lines.Single(line => line.EmployeeId == Asha);
        asha.Quantity.ShouldBe(160);
        asha.CustomerHours.ShouldBe(168);
        BillingRequestLine ravi = bill.Lines.Single(line => line.EmployeeId == Ravi);
        ravi.Quantity.ShouldBe(160);
        ravi.AddedHours.ShouldBe(8);
        ravi.Amount.ShouldBe(160 * 42m);
        bill.Lines.Single(line => line.EmployeeId == Karan).Amount.ShouldBe(900m);
        bill.Bank.ShouldBe([new BankMove(Asha, 8), new BankMove(Ravi, -8)], ignoreOrder: true);
    }

    [Fact]
    public void TheTrigger_RefusesMoreThanTheCustomerHours_OrMoreThanIsBanked()
    {
        IReadOnlyList<PeriodPerson> people = TriggerPeople(out _);
        Should.Throw<DomainRuleException>(() => BillingRules.Bill(people, new Dictionary<Guid, PersonAdjustment> { [Asha] = new(Asha, 100, 120, null, null) }, new Dictionary<Guid, decimal>(), new HashSet<Guid>(), NameOf))
            .Message.ShouldContain("more than the customer timesheet hours");
        Should.Throw<DomainRuleException>(() => BillingRules.Bill(people, new Dictionary<Guid, PersonAdjustment> { [Ravi] = new(Ravi, null, null, 5, null) }, new Dictionary<Guid, decimal> { [Ravi] = 2 }, new HashSet<Guid>(), NameOf))
            .Message.ShouldContain("banked hours");
    }

    // ----- The request's life ----------------------------------------------------------------------

    [Fact]
    public void ARequest_IsRaisedForApproval_AndCarriesItsLinesAndAmount()
    {
        BillingRequest request = Request();

        request.Status.ShouldBe(BillingRequestStatus.PendingApproval);
        request.Amount.ShouldBe(36000m);
        request.Currency.ShouldBe("USD");
        request.Hours.ShouldBeNull();
        request.Lines.ShouldHaveSingleItem().Kind.ShouldBe(InvoiceLineKind.Milestone);
    }

    [Fact]
    public void ARequest_WithNothingToBill_CannotBeRaised()
    {
        Should.Throw<DomainRuleException>(() => BillingRequest.Raise(Guid.NewGuid(), Guid.NewGuid(), "October", "TimeAndMaterial", "USD", OctFrom, OctTo, [], null, OctTo, null))
            .Message.ShouldContain("Enter the hours to bill");
    }

    [Fact]
    public void ReturningOrRejecting_NeedsAComment_AndAReturnedRequestCanBeRaisedAgain()
    {
        BillingRequest request = Request();
        Should.Throw<DomainRuleException>(() => request.Return(Guid.NewGuid(), OctTo, " "));
        Should.Throw<DomainRuleException>(() => request.Reject(Guid.NewGuid(), OctTo, null));

        request.Return(Guid.NewGuid(), OctTo, "Attach the signed acceptance");
        request.Status.ShouldBe(BillingRequestStatus.Returned);
        request.DecisionComment.ShouldBe("Attach the signed acceptance");
        Should.Throw<DomainRuleException>(() => request.Approve(Guid.NewGuid(), OctTo, null));

        request.Resubmit([new BillingRequestLine(InvoiceLineKind.Milestone, "Build phase 1", null, null, 1, 36000, 36000)], Guid.NewGuid(), new DateOnly(2026, 11, 2), null);
        request.Status.ShouldBe(BillingRequestStatus.PendingApproval);
        request.DecisionComment.ShouldBeNull();
    }

    [Fact]
    public void OnlyApprovedBilling_IsInvoiced_AndCancellingTheInvoiceMakesItWaitAgain()
    {
        BillingRequest request = Request();
        Should.Throw<DomainRuleException>(() => request.Invoice(Guid.NewGuid()));

        request.Approve(Guid.NewGuid(), OctTo, null);
        Guid invoice = Guid.NewGuid();
        request.Invoice(invoice);
        request.Status.ShouldBe(BillingRequestStatus.Invoiced);
        request.InvoiceId.ShouldBe(invoice);
        Should.Throw<DomainRuleException>(() => request.Invoice(Guid.NewGuid())).Message.ShouldContain("already been invoiced");

        request.ReleaseInvoice();
        request.Status.ShouldBe(BillingRequestStatus.Approved);
        request.InvoiceId.ShouldBeNull();
    }

    [Fact]
    public void AnInvoiceSentByEmail_RemembersWhoItWentTo()
    {
        ProjectInvoice invoice = ProjectInvoice.Raise(Guid.NewGuid(), "INV-2026-0001", new InvoiceDetails(OctTo, null, null, null, 100, 0, null, null));
        invoice.SendTo("ap@customer.example", new DateOnly(2026, 11, 26));

        invoice.Status.ShouldBe(InvoiceStatus.Sent);
        invoice.SentTo.ShouldBe("ap@customer.example");
        invoice.SentOn.ShouldBe(new DateOnly(2026, 11, 26));
    }
}
