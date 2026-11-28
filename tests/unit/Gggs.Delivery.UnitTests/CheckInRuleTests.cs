using Gggs.BuildingBlocks.Domain.Exceptions;
using Gggs.Modules.Project.Domain;
using Shouldly;
using ProjectEntity = Gggs.Modules.Project.Domain.Project;

namespace Gggs.Delivery.UnitTests;

public sealed class CheckInRuleTests
{
    private static readonly DateOnly Friday = new(2026, 11, 27);
    private static readonly DateTime Now = new(2026, 11, 27, 12, 0, 0, DateTimeKind.Utc);
    private static readonly CheckInAnswers Answers = new("Finished the retry API.", "Refund webhooks.", null, false, 4, CheckInWorkload.AboutRight);

    private static ProjectEntity NewProject() => ProjectEntity.Create("NWCOM", new ProjectProfile(
        "Commerce rebuild", ProjectType.Implementation, null, null, null, null, null, null, null, null, new DateOnly(2026, 1, 1), new DateOnly(2026, 12, 31), null,
        WorkPriority.Medium, ProjectBillingType.TimeAndMaterial, "USD", null, null, null, null, null, null, Confidentiality.Internal, DeliveryMethodology.Agile), ProjectStage.Execution);

    private static ProjectCheckIn NewCheckIn(CheckInCadence cadence = CheckInCadence.Weekly)
        => ProjectCheckIn.Submit(Guid.NewGuid(), Guid.NewGuid(), CheckInPeriod.Of(cadence, Friday), Answers, Now, late: false);

    [Fact]
    public void A_project_follows_the_organisation_cadence_until_it_chooses_and_overrides_can_be_switched_off()
    {
        ProjectEntity project = NewProject();
        CheckInRules rules = CheckInRules.Default with { DefaultCadence = CheckInCadence.Weekly };

        CheckInPolicy.CadenceOf(project, rules).ShouldBe(CheckInCadence.Weekly);

        project.SetCheckInCadence(CheckInCadence.Daily);
        CheckInPolicy.CadenceOf(project, rules).ShouldBe(CheckInCadence.Daily);
        CheckInPolicy.CadenceOf(project, rules with { ProjectsCanOverride = false }).ShouldBe(CheckInCadence.Weekly);

        project.SetCheckInCadence(null);
        CheckInPolicy.CadenceOf(project, rules with { DefaultCadence = CheckInCadence.Daily }).ShouldBe(CheckInCadence.Daily);
    }

    [Fact]
    public void Weeks_run_Monday_to_Sunday_and_the_due_day_can_be_the_next_Monday()
    {
        CheckInPeriod week = CheckInPeriod.Of(CheckInCadence.Weekly, Friday);
        week.Start.ShouldBe(new DateOnly(2026, 11, 23));
        week.End.ShouldBe(new DateOnly(2026, 11, 29));

        CheckInPolicy.DueOn(week, CheckInRules.Default).ShouldBe(Friday);
        CheckInPolicy.DueOn(week, CheckInRules.Default with { WeeklyDueDay = DayOfWeek.Monday }).ShouldBe(new DateOnly(2026, 11, 30));
        CheckInPolicy.IsPastDue(week, CheckInRules.Default, Friday.ToDateTime(new TimeOnly(17, 59))).ShouldBeFalse();
        CheckInPolicy.IsPastDue(week, CheckInRules.Default, Friday.ToDateTime(new TimeOnly(18, 0))).ShouldBeTrue();
    }

    [Fact]
    public void The_day_before_a_Monday_check_in_is_the_Friday()
    {
        CheckInPeriod monday = CheckInPeriod.Of(CheckInCadence.Daily, new DateOnly(2026, 11, 30));
        monday.Previous().Start.ShouldBe(Friday);
        CheckInPeriod.Of(CheckInCadence.Weekly, Friday).Previous().Start.ShouldBe(new DateOnly(2026, 11, 16));
    }

    [Fact]
    public void A_day_away_is_excused_and_so_is_a_week_away_on_every_working_day()
    {
        HashSet<DateOnly> away = [Friday];
        CheckInPolicy.IsExcused(CheckInPeriod.Of(CheckInCadence.Daily, Friday), away.Contains).ShouldBeTrue();
        CheckInPolicy.IsExcused(CheckInPeriod.Of(CheckInCadence.Daily, Friday.AddDays(-1)), away.Contains).ShouldBeFalse();
        CheckInPolicy.IsExcused(CheckInPeriod.Of(CheckInCadence.Weekly, Friday), away.Contains).ShouldBeFalse();

        HashSet<DateOnly> wholeWeek = [.. Enumerable.Range(0, 5).Select(offset => new DateOnly(2026, 11, 23).AddDays(offset))];
        CheckInPolicy.IsExcused(CheckInPeriod.Of(CheckInCadence.Weekly, Friday), wholeWeek.Contains).ShouldBeTrue();
    }

    [Fact]
    public void Once_a_week_rating_asks_for_weekly_check_ins_and_the_Friday_of_daily_ones()
    {
        CheckInPolicy.RatingRequired(CheckInRatingRule.Weekly, CheckInCadence.Weekly, new DateOnly(2026, 11, 23)).ShouldBeTrue();
        CheckInPolicy.RatingRequired(CheckInRatingRule.Weekly, CheckInCadence.Daily, Friday).ShouldBeTrue();
        CheckInPolicy.RatingRequired(CheckInRatingRule.Weekly, CheckInCadence.Daily, new DateOnly(2026, 11, 26)).ShouldBeFalse();
        CheckInPolicy.RatingRequired(CheckInRatingRule.EveryCheckIn, CheckInCadence.Daily, new DateOnly(2026, 11, 26)).ShouldBeTrue();
        CheckInPolicy.RatingRequired(CheckInRatingRule.Never, CheckInCadence.Weekly, Friday).ShouldBeFalse();
    }

    [Fact]
    public void A_check_in_needs_what_was_done_and_a_mood_from_1_to_5()
    {
        Should.Throw<DomainRuleException>(() => ProjectCheckIn.Submit(Guid.NewGuid(), Guid.NewGuid(), CheckInPeriod.Of(CheckInCadence.Weekly, Friday), Answers with { Done = " " }, Now, false))
            .ErrorCode.ShouldBe("CHECKIN_DONE");
        Should.Throw<DomainRuleException>(() => ProjectCheckIn.Submit(Guid.NewGuid(), Guid.NewGuid(), CheckInPeriod.Of(CheckInCadence.Weekly, Friday), Answers with { Mood = 6 }, Now, false))
            .ErrorCode.ShouldBe("CHECKIN_MOOD");
    }

    [Fact]
    public void A_required_rating_needs_the_overall_score_and_the_fit()
    {
        ProjectCheckIn checkIn = NewCheckIn();
        Should.Throw<DomainRuleException>(() => checkIn.Review(new CheckInReviewDetails(null, 4, 4, 4, 4, ProjectFit.GoodFit, null, null), Guid.NewGuid(), Now, true, true))
            .ErrorCode.ShouldBe("CHECKIN_RATING_REQUIRED");
        Should.Throw<DomainRuleException>(() => checkIn.Review(new CheckInReviewDetails(4, null, null, null, null, null, null, null), Guid.NewGuid(), Now, true, true))
            .ErrorCode.ShouldBe("CHECKIN_FIT_REQUIRED");
        Should.Throw<DomainRuleException>(() => checkIn.Review(new CheckInReviewDetails(4, 7, null, null, null, ProjectFit.GoodFit, null, null), Guid.NewGuid(), Now, true, true))
            .ErrorCode.ShouldBe("CHECKIN_SCORE");
        Should.Throw<DomainRuleException>(() => checkIn.Acknowledge("Thanks", null, Guid.NewGuid(), Now, ratingRequired: true))
            .ErrorCode.ShouldBe("CHECKIN_RATING_REQUIRED");

        checkIn.Review(new CheckInReviewDetails(4, 4, 5, 3, 4, ProjectFit.StrongFit, " Good week. ", " Ready for more. "), Guid.NewGuid(), Now, true, true);

        checkIn.Status.ShouldBe(CheckInStatus.Reviewed);
        checkIn.Rating.ShouldBe(4);
        checkIn.Fit.ShouldBe(ProjectFit.StrongFit);
        checkIn.Feedback.ShouldBe("Good week.");
        checkIn.PrivateNote.ShouldBe("Ready for more.");
    }

    [Fact]
    public void A_reviewed_check_in_can_no_longer_change()
    {
        ProjectCheckIn checkIn = NewCheckIn(CheckInCadence.Daily);
        checkIn.Edit(Answers with { Done = "Finished the retry API and the tests." });
        checkIn.Done.ShouldBe("Finished the retry API and the tests.");

        checkIn.Acknowledge(null, null, Guid.NewGuid(), Now, ratingRequired: false);

        checkIn.Rating.ShouldBeNull();
        Should.Throw<DomainRuleException>(() => checkIn.Edit(Answers)).ErrorCode.ShouldBe("CHECKIN_REVIEWED");
        Should.Throw<DomainRuleException>(() => checkIn.Acknowledge(null, null, Guid.NewGuid(), Now, false)).ErrorCode.ShouldBe("CHECKIN_REVIEWED");
    }

    [Fact]
    public void Settings_keep_their_numbers_in_range()
    {
        CheckInSettings settings = CheckInSettings.Defaults();
        Should.Throw<DomainRuleException>(() => settings.Update(CheckInRules.Default with { FlagAfterMissed = 0 })).ErrorCode.ShouldBe("CHECKIN_SETTINGS");

        settings.Update(CheckInRules.Default with { DefaultCadence = CheckInCadence.Daily, DueTime = new TimeOnly(17, 0) });

        settings.ToRules().DefaultCadence.ShouldBe(CheckInCadence.Daily);
        settings.ToRules().DueTime.ShouldBe(new TimeOnly(17, 0));
    }

    [Fact]
    public void Rating_ones_work_well_above_the_reviewer_is_a_perception_gap()
    {
        CheckInWeek[] weeks = [.. Enumerable.Range(0, 6).Select(index => new CheckInWeek(Friday.AddDays(7 * (index - 5)), 5, 3, ProjectFit.GoodFit))];

        CheckInSignals.For(weeks, 10, 10).ShouldBe([CheckInSignal.PerceptionGap]);
        CheckInSignals.RecentMood(weeks).ShouldBe(5m);
        CheckInSignals.RecentRating(weeks).ShouldBe(3m);
    }

    [Fact]
    public void Three_unhappy_weeks_a_not_a_fit_review_and_late_check_ins_each_raise_a_signal()
    {
        CheckInWeek[] weeks =
        [
            new(Friday.AddDays(-35), 4, 4, ProjectFit.GoodFit),
            new(Friday.AddDays(-28), 4, null, null),
            new(Friday.AddDays(-21), 3, 3, ProjectFit.NeedsSupport),
            new(Friday.AddDays(-14), 2, 2, ProjectFit.NotAFit),
            new(Friday.AddDays(-7), 2, null, null),
            new(Friday, 2, 2, null),
        ];

        CheckInSignals.LatestFit(weeks).ShouldBe(ProjectFit.NotAFit);
        CheckInSignals.For(weeks, 2, 6).ShouldBe([CheckInSignal.LowSatisfaction, CheckInSignal.FitRisk, CheckInSignal.IrregularCheckIns]);
    }

    [Fact]
    public void Too_few_check_ins_to_judge_raise_nothing()
    {
        CheckInWeek[] weeks = [new(Friday, null, null, null)];

        CheckInSignals.For(weeks, 0, 2).ShouldBeEmpty();
        CheckInSignals.RecentMood(weeks).ShouldBeNull();
    }
}
