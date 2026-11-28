using Gggs.Modules.Project.Contracts;
using Shouldly;

namespace Gggs.Delivery.UnitTests;

public sealed class PlannedEffortTests
{
    private static readonly DateOnly Monday = new(2026, 11, 23);

    private static ProjectAllocation Seat(int percent, DateOnly start, DateOnly? end = null, bool billable = true) => new(
        Guid.NewGuid(), Guid.NewGuid(), "NWCOM", "Commerce", "Active", Guid.NewGuid(), Guid.NewGuid(), "Developer", percent, start, end, billable, 2500m, 1200m, true);

    [Fact]
    public void An_allocation_plans_its_share_of_each_weekday()
    {
        List<PlannedHours> hours = [.. PlannedEffort.Daily([Seat(50, Monday)], Monday, Monday.AddDays(6))];

        hours.Count.ShouldBe(5);
        hours.ShouldAllBe(row => row.Hours == 4 && row.Billable);
        hours.Sum(row => row.Hours).ShouldBe(20);
    }

    [Fact]
    public void Only_the_days_on_the_project_and_in_the_window_count()
    {
        ProjectAllocation seat = Seat(100, Monday.AddDays(2), Monday.AddDays(3), billable: false);

        List<PlannedHours> hours = [.. PlannedEffort.Daily([seat], Monday, Monday.AddDays(13))];

        hours.Select(row => row.Date).ShouldBe([Monday.AddDays(2), Monday.AddDays(3)]);
        hours.ShouldAllBe(row => !row.Billable && row.Hours == 8);
    }

    [Fact]
    public void A_calendar_and_a_working_day_length_replace_the_defaults()
    {
        ProjectAllocation seat = Seat(100, Monday);

        List<PlannedHours> hours = [.. PlannedEffort.Daily([seat], Monday, Monday.AddDays(6), (_, day) => day != Monday, _ => 9)];

        hours.Count.ShouldBe(6);
        hours.ShouldAllBe(row => row.Hours == 9 && row.Date != Monday);
    }
}
