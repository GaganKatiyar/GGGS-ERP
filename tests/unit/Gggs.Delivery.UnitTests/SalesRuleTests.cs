using Gggs.BuildingBlocks.Domain.Exceptions;
using Gggs.Modules.MasterData.Domain;
using Gggs.Modules.Project.Contracts;
using Gggs.Modules.ProjectFinancials.Contracts;
using Gggs.Modules.Sales.Application;
using Gggs.Modules.Sales.Domain;
using Shouldly;

namespace Gggs.Delivery.UnitTests;

public sealed class SalesRuleTests
{
    private static readonly Guid Owner = Guid.NewGuid();
    private static readonly Guid Company = Guid.NewGuid();
    private static readonly DateTime Now = new(2026, 11, 23, 10, 0, 0, DateTimeKind.Utc);

    private static BookingCustomer NewCustomer(string name = "Seaboard Foods LLC")
        => new(name, null, "seaboard.example", "USA", "MANUFACTURING", null, null, null, "9000 W 67th Street", "Shawnee", null, "66202", "US", null, false);

    private static readonly BookingContact Delivery = new("Mr.", "Doug Engleman", "Director", "doug@seaboard.example", "DELIVERY_SPOC", null);

    private static BookingDraft Draft(
        Guid? client = null,
        Guid? project = null,
        EngagementModel model = EngagementModel.FixedPrice,
        decimal? value = 680000m,
        IReadOnlyList<BookingMilestone>? milestones = null,
        IReadOnlyList<BookingRate>? rates = null,
        IReadOnlyList<BookingContact>? contacts = null,
        bool signed = true,
        bool withDepartment = true)
        => new(
            new DateOnly(2026, 11, 21), "NEW_ORDER", Owner, null, null, signed ? Company : null, client, client is null ? NewCustomer() : null, contacts ?? [Delivery],
            project, "Support AS 400 ERP", new DateOnly(2026, 11, 1), new DateOnly(2029, 10, 31), null, null, withDepartment ? Guid.NewGuid() : null, model, "OFFSHORE", ["INDUSTRY_RETAIL"],
            "USD", 30, value, 5760m, model == EngagementModel.TimeAndMaterial ? BillingPeriod.Monthly : null,
            milestones ?? [new("Year 1 advance", 40m, MilestoneDueRule.Immediate, null), new("Year 2 advance", 60m, MilestoneDueRule.SpecificDate, new DateOnly(2027, 11, 1))],
            rates ?? [], null, null, new Dictionary<string, string>());

    private static SalesBooking Booking(BookingDraft? draft = null) => SalesBooking.Create("2026-27/Q3/SEA_001", draft ?? Draft());

    [Theory]
    [InlineData(2026, 4, 1, 2026, 1)]
    [InlineData(2026, 6, 30, 2026, 1)]
    [InlineData(2026, 7, 1, 2026, 2)]
    [InlineData(2026, 12, 31, 2026, 3)]
    [InlineData(2027, 1, 1, 2026, 4)]
    [InlineData(2027, 3, 31, 2026, 4)]
    public void The_financial_year_starts_in_April(int year, int month, int day, int fiscalYear, int quarter)
        => SalesBooking.FiscalPeriod(new DateOnly(year, month, day)).ShouldBe((fiscalYear, (byte)quarter));

    [Fact]
    public void A_reference_carries_year_quarter_customer_and_number()
    {
        SalesBooking.ReferenceFor(new DateOnly(2026, 11, 21), "Seaboard Foods", 9).ShouldBe("2026-27/Q3/SEA_009");
        SalesBooking.ReferenceFor(new DateOnly(2027, 2, 1), "3M", 120).ShouldBe("2026-27/Q4/MXX_120");
    }

    [Fact]
    public void A_booking_without_a_date_is_refused_and_a_draft_can_be_renumbered()
    {
        Should.Throw<DomainRuleException>(() => Booking(Draft() with { BookingDate = default })).ErrorCode.ShouldBe("BOOKING_DATE_MISSING");

        SalesBooking booking = Booking();
        booking.Renumber("2026-27/Q3/SEA_004");
        booking.Reference.ShouldBe("2026-27/Q3/SEA_004");
    }

    [Fact]
    public void The_category_follows_new_or_existing_customer_and_project()
    {
        Booking().Category.ShouldBe("NN");
        Booking(Draft(client: Guid.NewGuid())).Category.ShouldBe("EN");
        Booking(Draft(client: Guid.NewGuid(), project: Guid.NewGuid())).Category.ShouldBe("EE");
        Should.Throw<DomainRuleException>(() => Booking(Draft(project: Guid.NewGuid()))).ErrorCode.ShouldBe("BOOKING_PROJECT_CUSTOMER");
    }

    [Fact]
    public void A_complete_fixed_price_booking_has_no_problems_and_shares_must_add_to_100()
    {
        Booking().Problems().ShouldBeEmpty();

        IReadOnlyList<string> problems = Booking(Draft(milestones: [new("Only part", 70m, MilestoneDueRule.MilestoneCompletion, null)])).Problems();
        problems.ShouldContain("Make the milestone shares add up to 100%");
    }

    [Fact]
    public void A_booking_needs_a_delivery_contact_and_complete_contacts()
    {
        IReadOnlyList<string> problems = Booking(Draft(contacts: [new BookingContact("Ms.", "Asha Rao", null, "asha@example", "ACCOUNTING_SPOC", null)])).Problems();
        problems.ShouldContain("Add a delivery contact with an email");
        problems.ShouldContain("Give every contact a job title, email and relationship");
    }

    [Fact]
    public void A_booking_needs_the_party_the_contract_is_signed_with()
        => Booking(Draft(signed: false)).Problems().ShouldContain("Choose who the contract is signed with");

    [Fact]
    public void A_time_and_material_booking_is_valued_from_its_rate_card()
    {
        BookingRate developer = new("Developer", BillingUnit.PerMonth, 100m, 10m, 0m, 10m);
        BookingRate tester = new("Tester", BillingUnit.PerMonth, 100m, 10m, 0m, 10m);
        SalesBooking booking = Booking(Draft(model: EngagementModel.TimeAndMaterial, value: 999m, rates: [developer, tester],
            milestones: [new("Nov 2026", 25m, MilestoneDueRule.MilestoneCompletion, new DateOnly(2026, 11, 30))]));

        booking.BookedValue.ShouldBe(2000m);
        booking.Milestones.Single().SharePercent.ShouldBeNull("T&M is billed as per actual");
        booking.Problems().ShouldBeEmpty();

        Booking(Draft(model: EngagementModel.TimeAndMaterial, rates: [])).Problems().ShouldContain("Add a rate card line with a rate and contract units");
    }

    [Fact]
    public void Billing_calendar_splits_the_dates_into_periods()
    {
        IReadOnlyList<BookingMilestone> monthly = BillingCalendar.Generate(new DateOnly(2026, 11, 15), new DateOnly(2027, 1, 10), BillingPeriod.Monthly);
        monthly.Select(milestone => milestone.DueDate).ShouldBe([new DateOnly(2026, 11, 30), new DateOnly(2026, 12, 31), new DateOnly(2027, 1, 10)]);
        monthly[0].Description.ShouldBe("Nov 15, 2026 - Nov 30, 2026");

        BillingCalendar.Generate(new DateOnly(2026, 11, 2), new DateOnly(2026, 11, 29), BillingPeriod.Weekly).Count.ShouldBe(4);
        BillingCalendar.Generate(new DateOnly(2026, 11, 2), new DateOnly(2026, 11, 29), BillingPeriod.Fortnightly).Count.ShouldBe(2);
        BillingCalendar.Generate(new DateOnly(2026, 11, 2), new DateOnly(2027, 6, 30), BillingPeriod.OneTime).Single().DueDate.ShouldBe(new DateOnly(2027, 6, 30));
        Should.Throw<DomainRuleException>(() => BillingCalendar.Generate(new DateOnly(2026, 11, 2), new DateOnly(2026, 11, 1), BillingPeriod.Monthly));
    }

    [Fact]
    public void Only_drafts_and_returned_bookings_are_submitted_and_approved_ones_are_locked()
    {
        SalesBooking booking = Booking();
        booking.Submit(Now);
        booking.Status.ShouldBe(BookingStatus.Submitted);
        Should.Throw<DomainRuleException>(() => booking.Submit(Now)).ErrorCode.ShouldBe("BOOKING_NOT_DRAFT");

        Should.Throw<DomainRuleException>(() => booking.Edit(Draft(), asApprover: false)).ErrorCode.ShouldBe("BOOKING_LOCKED");
        booking.Edit(Draft(value: 700000m), asApprover: true);
        booking.BookedValue.ShouldBe(700000m);

        booking.Return(null, "Split milestone 2", Now);
        booking.Status.ShouldBe(BookingStatus.Returned);
        booking.Edit(Draft(), asApprover: false);
        booking.Submit(Now);

        booking.Approve(Guid.NewGuid(), Guid.NewGuid(), [Guid.NewGuid(), Guid.NewGuid()], null, null, Now, 680000m, 57460000m);
        booking.Status.ShouldBe(BookingStatus.Approved);
        booking.Milestones.ShouldAllBe(milestone => milestone.ProjectMilestoneId != null);
        Should.Throw<DomainRuleException>(() => booking.Edit(Draft(), asApprover: true)).ErrorCode.ShouldBe("BOOKING_LOCKED");
    }

    [Fact]
    public void A_submitted_booking_can_be_withdrawn_by_its_owner()
    {
        SalesBooking booking = Booking();
        Should.Throw<DomainRuleException>(booking.Withdraw);
        booking.Submit(Now);
        booking.Withdraw();
        booking.Status.ShouldBe(BookingStatus.Draft);
    }

    [Fact]
    public void Approval_needs_the_customer_code_department_category_and_project_manager()
    {
        // The department on the booking is enough when the approver does not pick another.
        SalesBooking withDepartment = Booking();
        withDepartment.Submit(Now);
        withDepartment.SaveSetup(new BookingSetup("SBF", null, null, null, null, null, null, null, null, null, "DELIVERY", [], [], new BookingTeam(Guid.NewGuid())));
        withDepartment.SetupProblems().ShouldBeEmpty();

        SalesBooking booking = Booking(Draft(withDepartment: false));
        booking.Problems().ShouldContain("Choose the department");
        booking.Submit(Now);
        booking.SaveSetup(new BookingSetup(null, null, null, null, null, null, null, null, null, null, null, [], [], new BookingTeam(null)));
        booking.SetupProblems().ShouldBe([
            "Give the new customer a code",
            "Choose the project's department",
            "Choose the project category",
            "Choose the project manager",
        ]);

        booking.SaveSetup(new BookingSetup("SBF", null, null, null, null, null, null, null, Guid.NewGuid(), null, "DELIVERY", [], [], new BookingTeam(Guid.NewGuid())));
        booking.SetupProblems().ShouldBeEmpty();
    }

    [Fact]
    public void A_milestone_falls_due_by_its_rule_unless_it_has_a_date()
    {
        SalesBooking booking = Booking();
        ApprovalService.DueDateOf(booking, new("A", 10m, MilestoneDueRule.Immediate, null)).ShouldBe(new DateOnly(2026, 11, 21));
        ApprovalService.DueDateOf(booking, new("B", 10m, MilestoneDueRule.MilestoneStart, null)).ShouldBe(new DateOnly(2026, 11, 1));
        ApprovalService.DueDateOf(booking, new("C", 10m, MilestoneDueRule.MilestoneCompletion, null)).ShouldBe(new DateOnly(2029, 10, 31));
        ApprovalService.DueDateOf(booking, new("D", 10m, MilestoneDueRule.SpecificDate, new DateOnly(2027, 2, 1))).ShouldBe(new DateOnly(2027, 2, 1));
    }

    [Fact]
    public void Invoiced_counts_the_bookings_own_milestones_and_for_t_and_m_its_period_invoices()
    {
        SalesBooking booking = Booking();
        booking.Submit(Now);
        Guid project = Guid.NewGuid(), first = Guid.NewGuid(), second = Guid.NewGuid();
        booking.Approve(Guid.NewGuid(), project, [first, second], null, null, Now, null, null);
        InvoiceFact[] invoices =
        [
            new(project, first, new DateOnly(2026, 12, 1), null, 272000m),
            new(project, Guid.NewGuid(), new DateOnly(2026, 12, 1), null, 5000m),
            new(Guid.NewGuid(), second, new DateOnly(2026, 12, 1), null, 1m),
        ];
        BookingService.InvoicedFor(booking, invoices).ShouldBe(272000m);
    }

    [Fact]
    public void Core_form_fields_stay_asked_and_custom_ones_can_be_removed_and_restored()
    {
        FormField core = BookingFormDefaults.Fields().First(field => field.Kind == FormFieldKind.Core);
        Should.Throw<DomainRuleException>(() => core.Configure(visible: false, required: false)).ErrorCode.ShouldBe("FORM_FIELD_CORE");

        FormField website = BookingFormDefaults.Fields().First(field => field.Key == "customer.website");
        website.Required.ShouldBeFalse("the company website is optional unless an organisation asks for it");
        website.Configure(visible: true, required: true);
        website.Required.ShouldBeTrue();
        BookingFormDefaults.Fields().First(field => field.Key == "customer.code").Visible.ShouldBeFalse("the approver sets the customer code");

        Should.Throw<DomainRuleException>(() => FormField.Custom("booking", Guid.NewGuid(), "Additional details", "Campaign", FormFieldType.Dropdown, false, null, null, [], 10))
            .ErrorCode.ShouldBe("FORM_FIELD_OPTIONS");
        FormField campaign = FormField.Custom("booking", Guid.NewGuid(), "Additional details", "Campaign", FormFieldType.Dropdown, true, null, null, ["Website", "Event"], 10);
        campaign.Remove();
        campaign.IsRemoved.ShouldBeTrue();
        campaign.Visible.ShouldBeFalse();
        campaign.Restore();
        campaign.Visible.ShouldBeTrue();
    }

    [Fact]
    public void A_currency_rate_is_positive_between_two_currencies_for_a_month()
    {
        CurrencyRate rate = CurrencyRate.Create(new DateOnly(2026, 11, 17), "usd", "inr", 84.5m);
        rate.Month.ShouldBe(new DateOnly(2026, 11, 1));
        rate.FromCurrency.ShouldBe("USD");
        Should.Throw<DomainRuleException>(() => CurrencyRate.Create(new DateOnly(2026, 11, 1), "USD", "USD", 1m)).ErrorCode.ShouldBe("CURRENCY_RATE_SAME");
        Should.Throw<DomainRuleException>(() => rate.Update(0m)).ErrorCode.ShouldBe("CURRENCY_RATE_INVALID");
    }

    [Fact]
    public void A_billing_milestone_is_invoiced_paid_overdue_ready_or_upcoming()
    {
        DateOnly today = new(2026, 11, 24);
        MilestoneFact Delivery(string status, bool acceptance = false, DateOnly? accepted = null)
            => new(Guid.NewGuid(), "Design sign-off", today, null, status, true, acceptance, accepted);
        InvoiceFact Invoice(bool paid) => new(Guid.NewGuid(), Guid.NewGuid(), today, null, 1000m, "INV-1", paid, paid ? today : null);
        BillingState State(DateOnly due, MilestoneFact? delivery = null, InvoiceFact? invoice = null, EngagementModel model = EngagementModel.FixedPrice, MilestoneDueRule rule = MilestoneDueRule.MilestoneCompletion, bool approved = true)
            => MilestoneService.StateOf(approved, model, rule, due, delivery, invoice, today);

        State(today.AddDays(30), approved: false).ShouldBe(BillingState.NotApproved);
        State(today.AddDays(-5), invoice: Invoice(paid: false)).ShouldBe(BillingState.Invoiced);
        State(today.AddDays(-5), invoice: Invoice(paid: true)).ShouldBe(BillingState.Paid);
        State(today.AddDays(-1), Delivery("InProgress")).ShouldBe(BillingState.Overdue);
        State(today.AddDays(10), Delivery("Achieved")).ShouldBe(BillingState.ReadyToBill);
        State(today.AddDays(10), Delivery("Achieved", acceptance: true)).ShouldBe(BillingState.Upcoming, "delivered but not yet accepted");
        State(today.AddDays(10), Delivery("Achieved", acceptance: true, accepted: today)).ShouldBe(BillingState.ReadyToBill);
        State(today, model: EngagementModel.TimeAndMaterial).ShouldBe(BillingState.ReadyToBill, "the billing period ends today");
        State(today.AddDays(6), model: EngagementModel.TimeAndMaterial).ShouldBe(BillingState.Upcoming);
        State(today.AddDays(3), rule: MilestoneDueRule.Immediate).ShouldBe(BillingState.ReadyToBill);
    }

    [Fact]
    public void A_fixed_price_milestone_is_its_share_and_a_time_and_material_one_an_even_estimate()
    {
        SalesBooking booking = Booking();
        MilestoneService.AmountOf(booking, new BookingMilestone("Go-live", 40m, MilestoneDueRule.MilestoneCompletion, null), 3)
            .ShouldBe((decimal.Round(booking.BookedValue * 0.4m, 2), false));
        MilestoneService.AmountOf(booking, new BookingMilestone("March", null, MilestoneDueRule.SpecificDate, null), 4)
            .ShouldBe((decimal.Round(booking.BookedValue / 4m, 2), true));
    }
}
