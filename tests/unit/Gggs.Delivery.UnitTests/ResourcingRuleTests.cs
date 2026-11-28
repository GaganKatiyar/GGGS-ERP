using Gggs.BuildingBlocks.Domain.Exceptions;
using Gggs.Modules.Resources.Domain;
using Gggs.Modules.Skills.Domain;
using Shouldly;

namespace Gggs.Delivery.UnitTests;

public sealed class CapacityTests
{
    private static readonly Guid ProjectA = Guid.NewGuid();
    private static readonly Guid ProjectB = Guid.NewGuid();
    private static readonly DateOnly Monday = new(2026, 10, 5);

    private static List<DateOnly> Weekdays(DateOnly from, int count) => [.. Enumerable.Range(0, count).Select(from.AddDays).Where(day => day.DayOfWeek is not (DayOfWeek.Saturday or DayOfWeek.Sunday))];

    [Fact]
    public void TheSpecExample_AddsUpToTenPercentAvailable()
    {
        // Project A 50%, project B 30%, leave the equivalent of 10%: 10% available (spec section 59).
        List<DateOnly> days = Weekdays(Monday, 14);
        var leave = new Dictionary<DateOnly, decimal> { [days[0]] = 1m };
        CapacityCell cell = Capacity.For(days[0], days[^1], days, leave,
            [new AllocationSpan(ProjectA, "A", 50, Monday, null, true), new AllocationSpan(ProjectB, "B", 30, Monday, null, false)]);

        cell.AllocatedPercent.ShouldBe(80);
        cell.BillablePercent.ShouldBe(50);
        cell.LeavePercent.ShouldBe(10);
        cell.AvailablePercent.ShouldBe(10);
        cell.State.ShouldBe(CapacityState.PartiallyAvailable);
    }

    [Fact]
    public void AnAllocationCoveringHalfThePeriod_CountsHalf()
    {
        List<DateOnly> days = Weekdays(Monday, 14);
        CapacityCell cell = Capacity.For(days[0], days[^1], days, new Dictionary<DateOnly, decimal>(), [new AllocationSpan(ProjectA, "A", 100, Monday, Monday.AddDays(4), true)]);
        cell.AllocatedPercent.ShouldBe(50);
    }

    [Fact]
    public void OverAHundredPercent_IsOverallocated_AndNothingIsBench()
    {
        List<DateOnly> days = Weekdays(Monday, 7);
        Capacity.For(days[0], days[^1], days, new Dictionary<DateOnly, decimal>(), [new AllocationSpan(ProjectA, "A", 60, Monday, null, true), new AllocationSpan(ProjectB, "B", 50, Monday, null, true)])
            .State.ShouldBe(CapacityState.Overallocated);
        Capacity.For(days[0], days[^1], days, new Dictionary<DateOnly, decimal>(), []).State.ShouldBe(CapacityState.Bench);
    }

    [Fact]
    public void ThePeak_IsTheBusiestDay_NotTheAverage()
    {
        List<AllocationSpan> spans =
        [
            new(ProjectA, "A", 60, Monday, Monday.AddDays(9), true),
            new(ProjectB, "B", 50, Monday.AddDays(7), null, true),
        ];

        Capacity.PeakAllocation(Monday, Monday.AddDays(30), spans).ShouldBe(110);
        Capacity.PeakAllocation(Monday.AddDays(10), Monday.AddDays(30), spans).ShouldBe(50);
    }
}

public sealed class MatchingTests
{
    private static readonly Guid Dotnet = Guid.NewGuid();
    private static readonly Guid Office = Guid.NewGuid();

    private static ResourceRequest Request(decimal? maxCost = null, Guid? location = null) => ResourceRequest.Raise(Guid.NewGuid(), null, new RequestDetails(
        null, "Senior .NET", [new SkillRequirement(Dotnet, 4)], 5, 1, 100, new DateOnly(2026, 12, 1), new DateOnly(2027, 1, 31), true, location, null, maxCost, RequestPriority.High, null));

    private static CandidateFacts Candidate(int level, decimal years, int peak, decimal? cost = null, DateOnly? exit = null, Guid? location = null)
        => new(Guid.NewGuid(), new Dictionary<Guid, int> { [Dotnet] = level }, new Dictionary<Guid, decimal> { [Dotnet] = years }, 3, peak, location, "HYBRID", cost, true, exit);

    private static readonly Dictionary<Guid, string> Names = new() { [Dotnet] = ".NET" };

    [Fact]
    public void ThePerfectCandidate_ScoresAHundred()
        => Matching.Score(Request(), Candidate(5, 8, 0), Names).Overall.ShouldBe(100);

    [Fact]
    public void SkillsExperienceAndAvailability_EachPullTheScoreDown()
    {
        MatchScore score = Matching.Score(Request(), Candidate(level: 2, years: 2.5m, peak: 50), Names);
        score.Skills.ShouldBe(50);
        score.Experience.ShouldBe(50);
        score.Availability.ShouldBe(50);
        score.Overall.ShouldBe(60);
    }

    [Fact]
    public void AMissingSkill_IsNamed_AndScoresZero()
    {
        var facts = new CandidateFacts(Guid.NewGuid(), new Dictionary<Guid, int>(), new Dictionary<Guid, decimal>(), 1, 0, null, null, null, true, null);
        MatchScore score = Matching.Score(Request(), facts, Names);
        score.Skills.ShouldBe(0);
        score.MissingSkills.ShouldBe([".NET"]);
    }

    [Fact]
    public void LeavingHalfwayThrough_HalvesAvailability()
    {
        var request = Request();
        DateOnly halfway = request.StartDate.AddDays((request.EndDate.DayNumber - request.StartDate.DayNumber) / 2);
        Matching.Score(request, Candidate(5, 8, 0, exit: halfway), Names).Availability.ShouldBeInRange(49, 51);
    }

    [Fact]
    public void CostAboveBudget_AndAnotherLocation_CostSomething()
    {
        MatchScore score = Matching.Score(Request(maxCost: 1000, location: Office), Candidate(5, 8, 0, cost: 2000, location: Guid.NewGuid()), Names);
        score.Cost.ShouldBe(50);
        score.Location.ShouldBe(70);
    }

    [Fact]
    public void ARequest_IsFulfilledSeatBySeat()
    {
        ResourceRequest request = ResourceRequest.Raise(Guid.NewGuid(), null, new RequestDetails(
            null, "QA", [], null, 2, 100, new DateOnly(2026, 11, 1), new DateOnly(2026, 12, 1), true, null, null, null, RequestPriority.Medium, null));
        request.Fulfil();
        request.Status.ShouldBe(RequestStatus.PartiallyFulfilled);
        request.Fulfil();
        request.Status.ShouldBe(RequestStatus.Fulfilled);
        Should.Throw<DomainRuleException>(() => request.Fulfil());
    }
}
