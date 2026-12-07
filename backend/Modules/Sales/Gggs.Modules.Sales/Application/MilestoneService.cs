using Gggs.BuildingBlocks.Installation;
using Gggs.Modules.MasterData.Contracts;
using Gggs.Modules.Project.Contracts;
using Gggs.Modules.ProjectFinancials.Contracts;
using Gggs.Modules.Sales.Domain;

namespace Gggs.Modules.Sales.Application;

/// <summary>
/// Billing milestones across customers, for the Sales › Billing milestones screen: what is overdue, ready
/// to invoice, coming up, invoiced and paid. Built from the bookings the user can see, their projects'
/// milestones (delivery status, acceptance, the date the project manager keeps) and the invoices raised.
/// </summary>
internal sealed class MilestoneService(
    BookingService bookings,
    IProjectDirectory projects,
    IProjectFinanceSetup finance,
    ICurrencyRates rates,
    IOrganisationClock clock)
{
    private static readonly BookingStatus[] Shown = [BookingStatus.Approved, BookingStatus.Submitted];

    public async Task<BillingMilestoneList> ListAsync(CancellationToken cancellationToken)
    {
        DateOnly today = await clock.TodayAsync(cancellationToken);
        List<SalesBooking> visible = await bookings.VisibleInAsync(Shown, cancellationToken);

        List<Guid> projectIds = [.. visible.Where(booking => booking.Status == BookingStatus.Approved).Select(booking => booking.ProjectId).OfType<Guid>().Distinct()];
        Dictionary<Guid, MilestoneFact> facts = projectIds.Count == 0
            ? []
            : (await projects.FinancialFactsAsync(projectIds, cancellationToken)).SelectMany(project => project.Milestones).ToDictionary(milestone => milestone.Id);
        IReadOnlyList<InvoiceFact> invoices = projectIds.Count == 0 ? [] : await finance.InvoicesAsync(projectIds, cancellationToken);
        var converter = new BookingService.Converter(rates);

        var items = new List<BillingMilestoneItem>();
        foreach (SalesBooking booking in visible)
        {
            IReadOnlyList<BookingMilestone> milestones = booking.Milestones;
            bool approved = booking.Status == BookingStatus.Approved;
            DateOnly? periodStart = booking.StartDate;
            for (int index = 0; index < milestones.Count; index++)
            {
                BookingMilestone milestone = milestones[index];
                MilestoneFact? fact = approved && milestone.ProjectMilestoneId is { } id ? facts.GetValueOrDefault(id) : null;
                if (approved && fact is null)
                {
                    // Cancelled in the project (or the project itself is gone): nothing left to bill.
                    continue;
                }

                DateOnly due = fact?.PlannedDate ?? ApprovalService.DueDateOf(booking, milestone);
                (decimal amount, bool estimated) = AmountOf(booking, milestone, milestones.Count);
                InvoiceFact? invoice = approved ? InvoiceFor(booking, milestone, periodStart, due, invoices) : null;
                BillingState state = StateOf(approved, booking.Model, milestone.DueRule, due, fact, invoice, today);

                items.Add(new BillingMilestoneItem(
                    booking.Id, booking.Reference, booking.Status, booking.Model, booking.CustomerName, booking.ClientId, booking.ProjectTitle, booking.ProjectId,
                    milestone.ProjectMilestoneId, fact?.Name ?? milestone.Description, milestone.SharePercent, milestone.DueRule, due,
                    booking.Currency, amount, estimated,
                    await ValueInAsync("USD", booking, amount, converter, cancellationToken),
                    await ValueInAsync("INR", booking, amount, converter, cancellationToken),
                    state, fact?.Status, fact?.ActualDate, fact?.RequiresAcceptance ?? false, fact?.AcceptedOn,
                    invoice?.Number, invoice?.InvoiceDate, invoice?.PaidOn));

                periodStart = due.AddDays(1);
            }
        }

        return new BillingMilestoneList([.. items.OrderBy(item => item.DueDate).ThenBy(item => item.Reference)], today);
    }

    /// <summary>
    /// Invoiced or paid when an invoice went out; otherwise overdue once its date has passed; ready to bill once
    /// delivered (and accepted where the contract needs it) or once its billing date arrives; else upcoming.
    /// </summary>
    internal static BillingState StateOf(bool approved, EngagementModel model, MilestoneDueRule rule, DateOnly due, MilestoneFact? delivery, InvoiceFact? invoice, DateOnly today)
    {
        if (!approved)
        {
            return BillingState.NotApproved;
        }

        if (invoice is not null)
        {
            return invoice.Paid ? BillingState.Paid : BillingState.Invoiced;
        }

        if (due < today)
        {
            return BillingState.Overdue;
        }

        bool delivered = delivery is { Status: "Achieved" } && (!delivery.RequiresAcceptance || delivery.AcceptedOn is not null);
        bool dateReached = due <= today && (model == EngagementModel.TimeAndMaterial || rule is MilestoneDueRule.SpecificDate or MilestoneDueRule.Immediate);
        return delivered || dateReached || rule == MilestoneDueRule.Immediate ? BillingState.ReadyToBill : BillingState.Upcoming;
    }

    /// <summary>A fixed-price milestone's share of the booked value; a T&amp;M one is an even split of it (an estimate).</summary>
    internal static (decimal Amount, bool Estimated) AmountOf(SalesBooking booking, BookingMilestone milestone, int count)
        => milestone.SharePercent is { } share
            ? (decimal.Round(booking.BookedValue * share / 100m, 2), false)
            : (count == 0 ? 0m : decimal.Round(booking.BookedValue / count, 2), true);

    /// <summary>
    /// The invoice for this milestone: one raised against it, or for T&amp;M one whose billing period starts
    /// inside the milestone's period (the day after the previous milestone up to its date).
    /// </summary>
    private static InvoiceFact? InvoiceFor(SalesBooking booking, BookingMilestone milestone, DateOnly? periodStart, DateOnly due, IReadOnlyList<InvoiceFact> invoices)
    {
        if (booking.ProjectId is not { } projectId)
        {
            return null;
        }

        InvoiceFact? linked = milestone.ProjectMilestoneId is { } id
            ? invoices.FirstOrDefault(invoice => invoice.ProjectId == projectId && invoice.MilestoneId == id)
            : null;
        if (linked is not null || booking.Model != EngagementModel.TimeAndMaterial)
        {
            return linked;
        }

        return invoices.FirstOrDefault(invoice => invoice.ProjectId == projectId && invoice.MilestoneId is null
            && (invoice.PeriodFrom ?? invoice.InvoiceDate) <= due
            && (periodStart is null || (invoice.PeriodFrom ?? invoice.InvoiceDate) >= periodStart));
    }

    /// <summary>The amount in USD or INR at the rate the booking was reconciled at, else the booking month's rate.</summary>
    private static async Task<decimal?> ValueInAsync(string currency, SalesBooking booking, decimal amount, BookingService.Converter converter, CancellationToken cancellationToken)
    {
        if (string.Equals(booking.Currency, currency, StringComparison.OrdinalIgnoreCase))
        {
            return amount;
        }

        decimal? reconciled = currency == "USD" ? booking.ValueUsd : booking.ValueInr;
        if (reconciled is { } total && booking.BookedValue != 0)
        {
            return decimal.Round(total * amount / booking.BookedValue, 2);
        }

        return await converter.ConvertAsync(amount, booking.Currency, currency, booking.BookingDate, cancellationToken);
    }
}
