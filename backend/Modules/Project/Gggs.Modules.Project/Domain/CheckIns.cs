using Gggs.BuildingBlocks.Domain.Abstractions;
using Gggs.BuildingBlocks.Domain.Exceptions;
using Gggs.BuildingBlocks.Domain.Primitives;

namespace Gggs.Modules.Project.Domain;

public enum CheckInCadence
{
    Daily = 1,
    Weekly = 2,
}

/// <summary>Which check-ins the reviewer must rate; the rest they may simply acknowledge.</summary>
public enum CheckInRatingRule
{
    EveryCheckIn = 1,

    /// <summary>Weekly check-ins, and the Friday check-in of a daily project.</summary>
    Weekly = 2,
    Never = 3,
}

public enum CheckInReviewer
{
    ProjectManager = 1,

    /// <summary>The delivery manager, or the project manager where there is none.</summary>
    DeliveryManager = 2,

    /// <summary>The person's own manager, or the project manager where there is none.</summary>
    ReportingManager = 3,
}

public enum CheckInWorkload
{
    TooLight = 1,
    AboutRight = 2,
    TooMuch = 3,
}

/// <summary>How the reviewer sees the person fitting the project.</summary>
public enum ProjectFit
{
    StrongFit = 1,
    GoodFit = 2,
    NeedsSupport = 3,
    NotAFit = 4,
}

public enum CheckInStatus
{
    Submitted = 1,
    Reviewed = 2,
}

/// <summary>The organisation's check-in rules: how often, when they are due, what is asked and how they are reviewed.</summary>
public sealed record CheckInRules(
    CheckInCadence DefaultCadence,
    DayOfWeek WeeklyDueDay,
    TimeOnly DueTime,
    int ReminderHoursBefore,
    int FlagAfterMissed,
    bool ProjectsCanOverride,
    CheckInReviewer Reviewer,
    int ReviewWithinDays,
    CheckInRatingRule RatingRule,
    bool AskFit,
    bool FeedbackVisible,
    bool PrivateNotes,
    bool AskNext,
    bool AskBlockers,
    bool AskMood,
    bool AskWorkload)
{
    /// <summary>Weekly check-ins, due Friday 6 PM.</summary>
    public static CheckInRules Default { get; } = new(
        CheckInCadence.Weekly, DayOfWeek.Friday, new TimeOnly(18, 0), 2, 2, true,
        CheckInReviewer.ProjectManager, 2, CheckInRatingRule.Weekly, true, true, true, true, true, true, true);
}

/// <summary>One row per organisation holding <see cref="CheckInRules"/>.</summary>
public sealed class CheckInSettings : AuditedAggregateRoot
{
    private CheckInSettings()
    {
    }

    public CheckInCadence DefaultCadence { get; private set; } = CheckInCadence.Weekly;

    public DayOfWeek WeeklyDueDay { get; private set; } = DayOfWeek.Friday;

    public TimeOnly DueTime { get; private set; } = new(18, 0);

    /// <summary>Hours before the due time that a reminder goes out; 0 sends none.</summary>
    public int ReminderHoursBefore { get; private set; } = 2;

    /// <summary>After this many missed check-ins in a row the delivery manager is told.</summary>
    public int FlagAfterMissed { get; private set; } = 2;

    public bool ProjectsCanOverride { get; private set; } = true;

    public CheckInReviewer Reviewer { get; private set; } = CheckInReviewer.ProjectManager;

    public int ReviewWithinDays { get; private set; } = 2;

    public CheckInRatingRule RatingRule { get; private set; } = CheckInRatingRule.Weekly;

    public bool AskFit { get; private set; } = true;

    public bool FeedbackVisible { get; private set; } = true;

    public bool PrivateNotes { get; private set; } = true;

    public bool AskNext { get; private set; } = true;

    public bool AskBlockers { get; private set; } = true;

    public bool AskMood { get; private set; } = true;

    public bool AskWorkload { get; private set; } = true;

    public static CheckInSettings Defaults() => new();

    public void Update(CheckInRules rules)
    {
        ArgumentNullException.ThrowIfNull(rules);

        if (!Enum.IsDefined(rules.DefaultCadence) || !Enum.IsDefined(rules.Reviewer) || !Enum.IsDefined(rules.RatingRule) || !Enum.IsDefined(rules.WeeklyDueDay))
        {
            throw new DomainRuleException("CHECKIN_SETTINGS", "One of the choices is not recognised.");
        }

        if (rules.ReminderHoursBefore is < 0 or > 12 || rules.FlagAfterMissed is < 1 or > 20 || rules.ReviewWithinDays is < 1 or > 14)
        {
            throw new DomainRuleException("CHECKIN_SETTINGS", "Reminders go out 0 to 12 hours ahead, missed check-ins are flagged after 1 to 20, and reviews are due within 1 to 14 days.");
        }

        DefaultCadence = rules.DefaultCadence;
        WeeklyDueDay = rules.WeeklyDueDay;
        DueTime = rules.DueTime;
        ReminderHoursBefore = rules.ReminderHoursBefore;
        FlagAfterMissed = rules.FlagAfterMissed;
        ProjectsCanOverride = rules.ProjectsCanOverride;
        Reviewer = rules.Reviewer;
        ReviewWithinDays = rules.ReviewWithinDays;
        RatingRule = rules.RatingRule;
        AskFit = rules.AskFit;
        FeedbackVisible = rules.FeedbackVisible;
        PrivateNotes = rules.PrivateNotes;
        AskNext = rules.AskNext;
        AskBlockers = rules.AskBlockers;
        AskMood = rules.AskMood;
        AskWorkload = rules.AskWorkload;
    }

    public CheckInRules ToRules() => new(
        DefaultCadence, WeeklyDueDay, DueTime, ReminderHoursBefore, FlagAfterMissed, ProjectsCanOverride,
        Reviewer, ReviewWithinDays, RatingRule, AskFit, FeedbackVisible, PrivateNotes, AskNext, AskBlockers, AskMood, AskWorkload);
}

/// <summary>A check-in period: one day, or a Monday-to-Sunday week.</summary>
public readonly record struct CheckInPeriod(CheckInCadence Cadence, DateOnly Start, DateOnly End)
{
    public static CheckInPeriod Of(CheckInCadence cadence, DateOnly day)
    {
        if (cadence == CheckInCadence.Daily)
        {
            return new CheckInPeriod(cadence, day, day);
        }

        DateOnly monday = day.AddDays(-(((int)day.DayOfWeek + 6) % 7));
        return new CheckInPeriod(cadence, monday, monday.AddDays(6));
    }

    /// <summary>The one before: the previous working day, or the previous week.</summary>
    public CheckInPeriod Previous()
    {
        if (Cadence == CheckInCadence.Weekly)
        {
            return Of(Cadence, Start.AddDays(-7));
        }

        DateOnly day = Start.AddDays(-1);
        while (!CheckInPolicy.IsWorkingDay(day))
        {
            day = day.AddDays(-1);
        }

        return Of(Cadence, day);
    }
}

/// <summary>The rules that tie projects, settings and periods together.</summary>
public static class CheckInPolicy
{
    /// <summary>Daily check-ins are expected Monday to Friday.</summary>
    public static bool IsWorkingDay(DateOnly day) => day.DayOfWeek is not (DayOfWeek.Saturday or DayOfWeek.Sunday);

    public static CheckInCadence CadenceOf(Project project, CheckInRules rules)
    {
        ArgumentNullException.ThrowIfNull(project);
        ArgumentNullException.ThrowIfNull(rules);
        return rules.ProjectsCanOverride && project.CheckInCadence is { } own ? own : rules.DefaultCadence;
    }

    /// <summary>The day a period's check-in is due: the day itself, or the week's due day (Monday meaning the next one).</summary>
    public static DateOnly DueOn(CheckInPeriod period, CheckInRules rules)
    {
        ArgumentNullException.ThrowIfNull(rules);
        if (period.Cadence == CheckInCadence.Daily)
        {
            return period.Start;
        }

        int offset = ((int)rules.WeeklyDueDay + 6) % 7;
        return period.Start.AddDays(offset == 0 ? 7 : offset);
    }

    /// <summary>Whether the period is past its due time at the given local moment.</summary>
    public static bool IsPastDue(CheckInPeriod period, CheckInRules rules, DateTime localNow)
    {
        DateOnly due = DueOn(period, rules);
        return due.ToDateTime(rules.DueTime) <= localNow;
    }

    /// <summary>
    /// Whether nobody expects a check-in for the period because the person was away: a day on full-day
    /// leave or a holiday, or a week in which every working day was.
    /// </summary>
    public static bool IsExcused(CheckInPeriod period, Func<DateOnly, bool> isAway)
    {
        ArgumentNullException.ThrowIfNull(isAway);
        if (period.Cadence == CheckInCadence.Daily)
        {
            return isAway(period.Start);
        }

        return Enumerable.Range(0, 7).Select(offset => period.Start.AddDays(offset)).Where(IsWorkingDay).All(isAway);
    }

    /// <summary>Whether the reviewer must rate this check-in rather than only acknowledge it.</summary>
    public static bool RatingRequired(CheckInRatingRule rule, CheckInCadence cadence, DateOnly periodStart) => rule switch
    {
        CheckInRatingRule.EveryCheckIn => true,
        CheckInRatingRule.Never => false,
        _ => cadence == CheckInCadence.Weekly || periodStart.DayOfWeek == DayOfWeek.Friday,
    };
}

/// <summary>One week of a person's check-ins on a project: average self-assessment, average rating and the last fit given.</summary>
public sealed record CheckInWeek(DateOnly WeekStart, decimal? Mood, decimal? Rating, ProjectFit? Fit);

/// <summary>What the check-ins say needs a manager's attention.</summary>
public enum CheckInSignal
{
    /// <summary>The person rates their work well above the reviewer's rating.</summary>
    PerceptionGap = 1,

    /// <summary>Unhappy with their own work three weeks running.</summary>
    LowSatisfaction = 2,

    /// <summary>The latest review says they are not a fit for the project.</summary>
    FitRisk = 3,

    /// <summary>The latest review says they need coaching or help to fit.</summary>
    NeedsSupport = 4,

    /// <summary>Fewer than three in four check-ins sent on time.</summary>
    IrregularCheckIns = 5,
}

/// <summary>Turns weeks of check-ins into averages and <see cref="CheckInSignal"/>s.</summary>
public static class CheckInSignals
{
    /// <summary>Weeks averaged for the headline numbers.</summary>
    public const int RecentWeeks = 4;

    public const decimal GapThreshold = 1.2m;

    public const decimal LowMoodThreshold = 2.4m;

    public static decimal? Average(IEnumerable<decimal?> values)
    {
        List<decimal> known = [.. values.OfType<decimal>()];
        return known.Count == 0 ? null : Math.Round(known.Average(), 1);
    }

    /// <summary>Average self-assessment over the recent weeks; <paramref name="weeks"/> oldest first.</summary>
    public static decimal? RecentMood(IReadOnlyList<CheckInWeek> weeks) => Average(weeks.TakeLast(RecentWeeks).Select(week => week.Mood));

    public static decimal? RecentRating(IReadOnlyList<CheckInWeek> weeks) => Average(weeks.TakeLast(RecentWeeks).Select(week => week.Rating));

    public static ProjectFit? LatestFit(IReadOnlyList<CheckInWeek> weeks) => weeks.LastOrDefault(week => week.Fit is not null)?.Fit;

    public static IReadOnlyList<CheckInSignal> For(IReadOnlyList<CheckInWeek> weeks, int onTime, int expected)
    {
        ArgumentNullException.ThrowIfNull(weeks);
        List<CheckInSignal> signals = [];

        if (RecentMood(weeks) is { } mood && RecentRating(weeks) is { } rating && mood - rating >= GapThreshold)
        {
            signals.Add(CheckInSignal.PerceptionGap);
        }

        List<CheckInWeek> lastThree = [.. weeks.TakeLast(3)];
        if (lastThree.Count == 3 && lastThree.All(week => week.Mood is not null) && lastThree.Average(week => week.Mood!.Value) <= LowMoodThreshold)
        {
            signals.Add(CheckInSignal.LowSatisfaction);
        }

        switch (LatestFit(weeks))
        {
            case ProjectFit.NotAFit:
                signals.Add(CheckInSignal.FitRisk);
                break;
            case ProjectFit.NeedsSupport:
                signals.Add(CheckInSignal.NeedsSupport);
                break;
        }

        if (expected >= 3 && onTime * 4 < expected * 3)
        {
            signals.Add(CheckInSignal.IrregularCheckIns);
        }

        return signals;
    }
}

/// <summary>What the person says about their period.</summary>
public sealed record CheckInAnswers(string Done, string? Next, string? Blockers, bool NeedsHelp, int? Mood, CheckInWorkload? Workload);

/// <summary>What the reviewer says back: an overall rating, four scores, fit, feedback and a note for managers only.</summary>
public sealed record CheckInReviewDetails(int? Rating, int? Delivery, int? Quality, int? Communication, int? Ownership, ProjectFit? Fit, string? Feedback, string? PrivateNote);

/// <summary>
/// One person's update on one project for one day or week: what they did, what's next, what's in the
/// way and how they feel about it - and then the reviewer's rating, fit and feedback.
/// </summary>
public sealed class ProjectCheckIn : AuditedAggregateRoot
{
    private ProjectCheckIn()
    {
        Done = null!;
    }

    public Guid ProjectId { get; private set; }

    public Guid EmployeeId { get; private set; }

    public CheckInCadence Cadence { get; private set; }

    public DateOnly PeriodStart { get; private set; }

    public DateOnly PeriodEnd { get; private set; }

    public string Done { get; private set; }

    public string? Next { get; private set; }

    public string? Blockers { get; private set; }

    public bool NeedsHelp { get; private set; }

    /// <summary>How the person feels about their work, 1 (struggling) to 5 (great).</summary>
    public int? Mood { get; private set; }

    public CheckInWorkload? Workload { get; private set; }

    public DateTime SubmittedAt { get; private set; }

    /// <summary>Sent after the period's due time.</summary>
    public bool SubmittedLate { get; private set; }

    public CheckInStatus Status { get; private set; }

    public Guid? ReviewedByEmployeeId { get; private set; }

    public DateTime? ReviewedAt { get; private set; }

    /// <summary>Overall rating 1-5; null when the reviewer only acknowledged it.</summary>
    public int? Rating { get; private set; }

    public int? Delivery { get; private set; }

    public int? Quality { get; private set; }

    public int? Communication { get; private set; }

    public int? Ownership { get; private set; }

    public ProjectFit? Fit { get; private set; }

    public string? Feedback { get; private set; }

    public string? PrivateNote { get; private set; }

    public static ProjectCheckIn Submit(Guid projectId, Guid employeeId, CheckInPeriod period, CheckInAnswers answers, DateTime now, bool late)
    {
        var checkIn = new ProjectCheckIn
        {
            ProjectId = Guard.NotEmpty(projectId),
            EmployeeId = Guard.NotEmpty(employeeId),
            Cadence = period.Cadence,
            PeriodStart = period.Start,
            PeriodEnd = period.End,
            SubmittedAt = now,
            SubmittedLate = late,
            Status = CheckInStatus.Submitted,
        };
        checkIn.Apply(answers);
        return checkIn;
    }

    /// <summary>Changes the answers; only until it is reviewed.</summary>
    public void Edit(CheckInAnswers answers)
    {
        if (Status != CheckInStatus.Submitted)
        {
            throw new DomainRuleException("CHECKIN_REVIEWED", "This check-in has been reviewed and can no longer be changed.");
        }

        Apply(answers);
    }

    /// <summary>Rates and comments on the check-in. A required rating needs the overall score, and the fit when it is asked.</summary>
    public void Review(CheckInReviewDetails review, Guid reviewerId, DateTime now, bool ratingRequired, bool askFit)
    {
        ArgumentNullException.ThrowIfNull(review);
        EnsureOpen();

        int?[] scores = [review.Rating, review.Delivery, review.Quality, review.Communication, review.Ownership];
        if (scores.Any(score => score is < 1 or > 5))
        {
            throw new DomainRuleException("CHECKIN_SCORE", "Ratings go from 1 to 5.");
        }

        if (review.Fit is { } fit && !Enum.IsDefined(fit))
        {
            throw new DomainRuleException("CHECKIN_FIT", "Choose how the person fits the project.");
        }

        if (ratingRequired && review.Rating is null)
        {
            throw new DomainRuleException("CHECKIN_RATING_REQUIRED", "Give an overall rating for this check-in.");
        }

        if (ratingRequired && askFit && review.Fit is null)
        {
            throw new DomainRuleException("CHECKIN_FIT_REQUIRED", "Say how the person fits the project.");
        }

        Rating = review.Rating;
        Delivery = review.Delivery;
        Quality = review.Quality;
        Communication = review.Communication;
        Ownership = review.Ownership;
        Fit = askFit ? review.Fit : null;
        Close(review.Feedback, review.PrivateNote, reviewerId, now);
    }

    /// <summary>Marks it seen, with an optional comment; not allowed where a rating is required.</summary>
    public void Acknowledge(string? feedback, string? privateNote, Guid reviewerId, DateTime now, bool ratingRequired)
    {
        EnsureOpen();
        if (ratingRequired)
        {
            throw new DomainRuleException("CHECKIN_RATING_REQUIRED", "This check-in needs a rating, not only an acknowledgement.");
        }

        Rating = Delivery = Quality = Communication = Ownership = null;
        Fit = null;
        Close(feedback, privateNote, reviewerId, now);
    }

    private void EnsureOpen()
    {
        if (Status != CheckInStatus.Submitted)
        {
            throw new DomainRuleException("CHECKIN_REVIEWED", "This check-in has already been reviewed.");
        }
    }

    private void Close(string? feedback, string? privateNote, Guid reviewerId, DateTime now)
    {
        Feedback = Clean(feedback, 2000);
        PrivateNote = Clean(privateNote, 2000);
        ReviewedByEmployeeId = Guard.NotEmpty(reviewerId);
        ReviewedAt = now;
        Status = CheckInStatus.Reviewed;
    }

    private void Apply(CheckInAnswers answers)
    {
        ArgumentNullException.ThrowIfNull(answers);
        if (string.IsNullOrWhiteSpace(answers.Done))
        {
            throw new DomainRuleException("CHECKIN_DONE", "Say what you got done.");
        }

        if (answers.Mood is < 1 or > 5)
        {
            throw new DomainRuleException("CHECKIN_MOOD", "How you feel about your work goes from 1 to 5.");
        }

        if (answers.Workload is { } workload && !Enum.IsDefined(workload))
        {
            throw new DomainRuleException("CHECKIN_WORKLOAD", "Choose how your workload was.");
        }

        Done = Guard.MaxLength(answers.Done.Trim(), 4000);
        Next = Clean(answers.Next, 4000);
        Blockers = Clean(answers.Blockers, 4000);
        NeedsHelp = answers.NeedsHelp;
        Mood = answers.Mood;
        Workload = answers.Workload;
    }

    private static string? Clean(string? text, int max) => string.IsNullOrWhiteSpace(text) ? null : Guard.MaxLength(text.Trim(), max);
}
