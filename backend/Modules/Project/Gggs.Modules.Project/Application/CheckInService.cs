using Gggs.BuildingBlocks.Domain.Exceptions;
using Gggs.BuildingBlocks.Installation;
using Gggs.BuildingBlocks.Security;
using Gggs.Data;
using Gggs.Modules.Client.Contracts;
using Gggs.Modules.Employee.Contracts;
using Gggs.Modules.Leave.Contracts;
using Gggs.Modules.Notification.Contracts;
using Gggs.Modules.Project.Domain;
using Gggs.Modules.Project.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace Gggs.Modules.Project.Application;

/// <summary>
/// Project check-ins: people say what they did and how it went, daily or weekly; the reviewer rates the
/// work and says how the person fits the project; the ratings add up to resource performance. Every project
/// uses check-ins; how often is an organisation setting each project may override.
/// </summary>
internal sealed class CheckInService(
    AppDbContext dbContext,
    ProjectAccess access,
    DefaultProjectService defaults,
    IEmployeeDirectory employees,
    IClientDirectory clients,
    ILeaveCalendar leave,
    INotifier notifier,
    IOrganisationClock clock,
    TimeProvider timeProvider)
{
    /// <summary>Weeks shown on trends and resource performance.</summary>
    public const int TrendWeeks = 6;

    private DateTime Now => timeProvider.GetUtcNow().UtcDateTime;

    // ----- Settings -----------------------------------------------------------------------------

    public async Task<CheckInRules> RulesAsync(CancellationToken cancellationToken)
        => (await dbContext.CheckInSettings.AsNoTracking().FirstOrDefaultAsync(cancellationToken))?.ToRules() ?? CheckInRules.Default;

    public async Task<CheckInSettingsView> SettingsAsync(CancellationToken cancellationToken)
    {
        CheckInRules rules = await RulesAsync(cancellationToken);
        List<ProjectEntityRow> projects = await OpenProjectsAsync(null, cancellationToken);
        IReadOnlyDictionary<Guid, ClientSummary> customers = await clients.GetManyAsync(projects.Where(row => row.ClientId is not null).Select(row => row.ClientId!.Value).Distinct(), cancellationToken);
        Dictionary<Guid, string> names = await NamesAsync(projects.Where(row => row.ProjectManagerId is not null).Select(row => row.ProjectManagerId!.Value), cancellationToken);

        return new CheckInSettingsView(
            rules,
            [.. projects.OrderBy(row => row.Code, StringComparer.OrdinalIgnoreCase).Select(row => new ProjectCheckInRow(
                row.Id,
                row.Code,
                row.Name,
                row.ClientId is { } client && customers.TryGetValue(client, out ClientSummary? customer) ? customer.Name : null,
                row.BillingType.ToString(),
                row.ProjectManagerId is { } pm ? names.GetValueOrDefault(pm) : null,
                row.Entity.CheckInCadence,
                CheckInPolicy.CadenceOf(row.Entity, rules)))]);
    }

    public async Task<CheckInSettingsView> SaveSettingsAsync(CheckInRules rules, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(rules);
        CheckInSettings? settings = await dbContext.CheckInSettings.FirstOrDefaultAsync(cancellationToken);
        if (settings is null)
        {
            settings = CheckInSettings.Defaults();
            dbContext.CheckInSettings.Add(settings);
        }

        settings.Update(rules);
        await dbContext.SaveChangesAsync(cancellationToken);
        return await SettingsAsync(cancellationToken);
    }

    public async Task<CheckInSettingsView> SetProjectCadenceAsync(Guid projectId, ProjectCadenceBody body, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(body);
        Domain.Project project = await dbContext.Projects.FirstOrDefaultAsync(row => row.Id == projectId, cancellationToken)
            ?? throw new NotFoundException("Project", projectId);
        project.SetCheckInCadence(body.Cadence);
        await dbContext.SaveChangesAsync(cancellationToken);
        return await SettingsAsync(cancellationToken);
    }

    // ----- My check-ins -------------------------------------------------------------------------

    public async Task<MyCheckInsView> MineAsync(CancellationToken cancellationToken)
    {
        Guid me = access.RequireEmployee();
        CheckInRules rules = await RulesAsync(cancellationToken);
        DateTime localNow = await clock.ToLocalAsync(Now, cancellationToken);
        DateOnly today = DateOnly.FromDateTime(localNow);

        List<Member> mine = [.. (await MembersAsync(null, me, cancellationToken)).Where(member => member.IsOn(today)), .. await DefaultPlacesAsync(me, today, cancellationToken)];
        List<ProjectEntityRow> projects = await OpenProjectsAsync([.. mine.Select(member => member.ProjectId).Distinct()], cancellationToken, includeDefaults: true);
        DateOnly from = CheckInPeriod.Of(CheckInCadence.Weekly, today).Start.AddDays(-7 * (TrendWeeks - 1));

        List<ProjectCheckIn> checkIns = await dbContext.ProjectCheckIns.AsNoTracking()
            .Where(row => row.EmployeeId == me && row.PeriodStart >= from)
            .ToListAsync(cancellationToken);
        EmployeeSummary? self = await employees.GetAsync(me, cancellationToken);
        Dictionary<Guid, string> names = await NamesAsync(projects.SelectMany(row => new[] { row.ProjectManagerId, row.DeliveryManagerId }).Append(self?.ManagerEmployeeId).OfType<Guid>(), cancellationToken);
        Away away = await AwayAsync([me], from, today.AddDays(7), cancellationToken);

        List<MyCheckInProject> rows = [];
        foreach (ProjectEntityRow project in projects.OrderBy(row => row.IsDefault).ThenBy(row => row.Code, StringComparer.OrdinalIgnoreCase))
        {
            CheckInCadence cadence = CheckInPolicy.CadenceOf(project.Entity, rules);
            CheckInPeriod current = CurrentPeriod(cadence, today);
            Member member = mine.First(row => row.ProjectId == project.Id);
            List<ProjectCheckIn> onProject = [.. checkIns.Where(row => row.ProjectId == project.Id && row.Cadence == cadence)];
            Guid? reviewerId = ReviewerOf(rules, project, self?.ManagerEmployeeId);

            List<CheckInPeriodState> periods = [];
            CheckInPeriod period = current;
            for (int index = 0; index < (cadence == CheckInCadence.Daily ? 5 : 4); index++)
            {
                ProjectCheckIn? found = onProject.FirstOrDefault(row => row.PeriodStart == period.Start);
                string state = found is not null
                    ? found.Status == CheckInStatus.Submitted ? "Sent" : found.Rating is not null ? "Rated" : "Seen"
                    : !member.IsOn(period.Start) || project.IsDefault ? "None"
                    : away.Excused(me, period) ? "Away"
                    : CheckInPolicy.IsPastDue(period, rules, localNow) ? "Missed"
                    : "Due";
                periods.Insert(0, new CheckInPeriodState(period.Start, period.End, state, rules.FeedbackVisible ? found?.Rating : null));
                period = period.Previous();
            }

            // Checking in on a default project is a choice, so nothing is ever owed, late or missed there.
            (int onTime, int expected) = project.IsDefault ? (0, 0) : Punctuality(onProject, member, cadence, from, today, rules, localNow, away);
            ProjectCheckIn? now = onProject.FirstOrDefault(row => row.PeriodStart == current.Start);
            rows.Add(new MyCheckInProject(
                project.Id,
                project.Code,
                project.Name,
                cadence,
                reviewerId is { } reviewer ? names.GetValueOrDefault(reviewer) : null,
                current.Start,
                current.End,
                CheckInPolicy.DueOn(current, rules).ToDateTime(rules.DueTime),
                !project.IsDefault && CheckInPolicy.IsPastDue(current, rules, localNow) && !away.Excused(me, current),
                now is null ? null : ForOwner(now, project, rules, names),
                periods,
                [.. Weeks(onProject, today).Select(week => rules.FeedbackVisible ? week : week with { Rating = null, Fit = null })],
                onTime,
                expected,
                project.IsDefault));
        }

        Dictionary<Guid, ProjectEntityRow> byId = projects.ToDictionary(row => row.Id);
        List<ProjectCheckIn> reviewed = await dbContext.ProjectCheckIns.AsNoTracking()
            .Where(row => row.EmployeeId == me && row.Status == CheckInStatus.Reviewed)
            .OrderByDescending(row => row.ReviewedAt)
            .Take(10)
            .ToListAsync(cancellationToken);
        Dictionary<Guid, string> reviewers = await NamesAsync(reviewed.Select(row => row.ReviewedByEmployeeId).OfType<Guid>(), cancellationToken);
        foreach ((Guid id, string name) in reviewers)
        {
            names.TryAdd(id, name);
        }

        List<ProjectEntityRow> otherProjects = await OpenProjectsAsync([.. reviewed.Select(row => row.ProjectId).Where(id => !byId.ContainsKey(id)).Distinct()], cancellationToken, includeClosed: true, includeDefaults: true);
        foreach (ProjectEntityRow other in otherProjects)
        {
            byId[other.Id] = other;
        }

        return new MyCheckInsView(
            new CheckInQuestions(rules.AskNext, rules.AskBlockers, rules.AskMood, rules.AskWorkload, rules.FeedbackVisible),
            rows,
            [.. reviewed.Where(row => byId.ContainsKey(row.ProjectId)).Select(row => ForOwner(row, byId[row.ProjectId], rules, names))]);
    }

    public async Task<MyCheckInsView> SubmitAsync(SubmitCheckInBody body, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(body);
        Guid me = access.RequireEmployee();
        CheckInRules rules = await RulesAsync(cancellationToken);
        DateTime localNow = await clock.ToLocalAsync(Now, cancellationToken);
        DateOnly today = DateOnly.FromDateTime(localNow);

        Domain.Project project = await dbContext.Projects.AsNoTracking().FirstOrDefaultAsync(row => row.Id == body.ProjectId, cancellationToken)
            ?? throw new NotFoundException("Project", body.ProjectId);
        if (!(await MembersAsync([project.Id], me, cancellationToken)).Any(member => member.IsOn(today))
            && !(await DefaultPlacesAsync(me, today, cancellationToken)).Any(member => member.ProjectId == project.Id))
        {
            throw new ForbiddenException("CHECKIN_NOT_ON_PROJECT", "You are not on this project's team.");
        }

        if (rules.AskMood && body.Mood is null)
        {
            throw new DomainRuleException("CHECKIN_MOOD", "Pick how you feel about your work.");
        }

        var answers = new CheckInAnswers(
            body.Done,
            rules.AskNext ? body.Next : null,
            rules.AskBlockers ? body.Blockers : null,
            rules.AskBlockers && body.NeedsHelp,
            rules.AskMood ? body.Mood : null,
            rules.AskWorkload ? body.Workload : null);

        CheckInCadence cadence = CheckInPolicy.CadenceOf(project, rules);
        CheckInPeriod period = CurrentPeriod(cadence, today);
        ProjectCheckIn? existing = await dbContext.ProjectCheckIns
            .FirstOrDefaultAsync(row => row.ProjectId == project.Id && row.EmployeeId == me && row.Cadence == cadence && row.PeriodStart == period.Start, cancellationToken);
        if (existing is null)
        {
            dbContext.ProjectCheckIns.Add(ProjectCheckIn.Submit(
                project.Id, me, period, answers, Now, project.Type != ProjectType.DepartmentDefault && CheckInPolicy.IsPastDue(period, rules, localNow)));
        }
        else
        {
            existing.Edit(answers);
        }

        await dbContext.SaveChangesAsync(cancellationToken);
        return await MineAsync(cancellationToken);
    }

    // ----- Review -------------------------------------------------------------------------------

    public async Task<CheckInReviewList> ReviewListAsync(int? days, CancellationToken cancellationToken)
    {
        CheckInRules rules = await RulesAsync(cancellationToken);
        DateTime localNow = await clock.ToLocalAsync(Now, cancellationToken);
        DateOnly today = DateOnly.FromDateTime(localNow);
        DateOnly from = today.AddDays(-Math.Clamp(days ?? 14, 1, 90));
        Scope scope = await ScopeAsync(rules, cancellationToken);

        List<ProjectEntityRow> projects = [.. await OpenProjectsAsync(scope.AllProjects ? null : scope.ProjectIds, cancellationToken)];
        List<Guid> projectIds = [.. projects.Select(row => row.Id)];
        List<Member> members = await MembersAsync(projectIds, null, cancellationToken);
        Dictionary<Guid, EmployeeSummary> people = (await employees.GetManyAsync(members.Select(member => member.EmployeeId).Distinct(), cancellationToken)).ToDictionary(person => person.Id);
        members = [.. members.Where(member => scope.Sees(member.ProjectId, people.GetValueOrDefault(member.EmployeeId)?.ManagerEmployeeId))];

        List<ProjectCheckIn> checkIns = await dbContext.ProjectCheckIns.AsNoTracking()
            .Where(row => projectIds.Contains(row.ProjectId) && row.PeriodStart >= from)
            .ToListAsync(cancellationToken);
        HashSet<(Guid, Guid)> visible = [.. members.Select(member => (member.ProjectId, member.EmployeeId))];
        checkIns = [.. checkIns.Where(row => visible.Contains((row.ProjectId, row.EmployeeId)))];
        List<(ProjectCheckIn CheckIn, ProjectEntityRow Project, EmployeeSummary? Person)> onDefaults = await OnDefaultProjectsAsync(scope, from, cancellationToken);

        Dictionary<Guid, string> roles = await RoleNamesAsync(members, cancellationToken);
        Dictionary<Guid, string> names = await NamesAsync(checkIns.Concat(onDefaults.Select(row => row.CheckIn)).Select(row => row.ReviewedByEmployeeId).OfType<Guid>(), cancellationToken);
        Away away = await AwayAsync(members.Select(member => member.EmployeeId), CheckInPeriod.Of(CheckInCadence.Weekly, from).Start, today, cancellationToken);

        List<CheckInItem> items = [];
        foreach (ProjectEntityRow project in projects)
        {
            CheckInCadence cadence = CheckInPolicy.CadenceOf(project.Entity, rules);
            foreach (ProjectCheckIn row in checkIns.Where(row => row.ProjectId == project.Id))
            {
                Member? member = members.FirstOrDefault(candidate => candidate.ProjectId == row.ProjectId && candidate.EmployeeId == row.EmployeeId);
                items.Add(ForReviewer(row, project, people.GetValueOrDefault(row.EmployeeId), member is null ? null : roles.GetValueOrDefault(member.RoleId), rules, names,
                    row.Status == CheckInStatus.Submitted && row.EmployeeId != access.Me));
            }

            foreach (Member member in members.Where(candidate => candidate.ProjectId == project.Id))
            {
                foreach (CheckInPeriod period in PeriodsBetween(cadence, from, today))
                {
                    if (!member.IsOn(period.Start) || !CheckInPolicy.IsPastDue(period, rules, localNow) || away.Excused(member.EmployeeId, period)
                        || checkIns.Any(row => row.ProjectId == project.Id && row.EmployeeId == member.EmployeeId && row.Cadence == cadence && row.PeriodStart == period.Start))
                    {
                        continue;
                    }

                    EmployeeSummary? person = people.GetValueOrDefault(member.EmployeeId);
                    items.Add(Missed(project, member, person, roles.GetValueOrDefault(member.RoleId), period, rules));
                }
            }
        }

        // Only what was sent: nobody owes a check-in on a default project, so none is missing.
        items.AddRange(onDefaults.Select(row => ForReviewer(row.CheckIn, row.Project, row.Person, DefaultRole, rules, names,
            row.CheckIn.Status == CheckInStatus.Submitted && row.CheckIn.EmployeeId != access.Me)));

        List<CheckInItem> ordered = [.. items
            .OrderBy(item => item.Status switch { "Submitted" => 0, "Missed" => 1, _ => 2 })
            .ThenByDescending(item => item.NeedsHelp)
            .ThenByDescending(item => item.PeriodStart)
            .ThenBy(item => item.EmployeeName, StringComparer.OrdinalIgnoreCase)];

        return new CheckInReviewList(
            ordered,
            [.. projects.Concat(onDefaults.Select(row => row.Project).DistinctBy(row => row.Id)).OrderBy(row => row.IsDefault).ThenBy(row => row.Code, StringComparer.OrdinalIgnoreCase)
                .Select(row => new CheckInProjectOption(row.Id, row.Code, row.Name))],
            rules.RatingRule,
            rules.AskFit,
            rules.PrivateNotes,
            rules.FeedbackVisible,
            rules.FlagAfterMissed);
    }

    public async Task<CheckInItem> ReviewAsync(Guid checkInId, CheckInReviewDetails body, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(body);
        (ProjectCheckIn checkIn, ProjectEntityRow project, CheckInRules rules, Guid me) = await LoadForReviewAsync(checkInId, cancellationToken);
        bool required = CheckInPolicy.RatingRequired(rules.RatingRule, checkIn.Cadence, checkIn.PeriodStart);
        checkIn.Review(body with { PrivateNote = rules.PrivateNotes ? body.PrivateNote : null }, me, Now, required, rules.AskFit);
        await NotifyReviewedAsync(checkIn, project, rules, cancellationToken);
        await dbContext.SaveChangesAsync(cancellationToken);
        return await ItemAsync(checkIn, project, rules, cancellationToken);
    }

    public async Task<CheckInItem> AcknowledgeAsync(Guid checkInId, AcknowledgeCheckInBody body, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(body);
        (ProjectCheckIn checkIn, ProjectEntityRow project, CheckInRules rules, Guid me) = await LoadForReviewAsync(checkInId, cancellationToken);
        bool required = CheckInPolicy.RatingRequired(rules.RatingRule, checkIn.Cadence, checkIn.PeriodStart);
        checkIn.Acknowledge(body.Feedback, rules.PrivateNotes ? body.PrivateNote : null, me, Now, required);
        await NotifyReviewedAsync(checkIn, project, rules, cancellationToken);
        await dbContext.SaveChangesAsync(cancellationToken);
        return await ItemAsync(checkIn, project, rules, cancellationToken);
    }

    /// <summary>Nudges someone whose check-in is missing.</summary>
    public async Task RemindAsync(RemindCheckInBody body, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(body);
        CheckInRules rules = await RulesAsync(cancellationToken);
        Scope scope = await ScopeAsync(rules, cancellationToken);
        ProjectEntityRow project = (await OpenProjectsAsync([body.ProjectId], cancellationToken)).FirstOrDefault()
            ?? throw new NotFoundException("Project", body.ProjectId);
        EmployeeSummary? person = await employees.GetAsync(body.EmployeeId, cancellationToken);
        if (person is null || !scope.Sees(project.Id, person.ManagerEmployeeId)
            || !(await MembersAsync([project.Id], body.EmployeeId, cancellationToken)).Any(member => member.IsOn(body.PeriodStart)))
        {
            throw new NotFoundException("Check-in", body.ProjectId);
        }

        CheckInPeriod period = CheckInPeriod.Of(CheckInPolicy.CadenceOf(project.Entity, rules), body.PeriodStart);
        await notifier.NotifyAsync(
            new NotificationRequest(
                NotificationTemplates.ProjectCheckIn,
                [new NotificationRecipient(body.EmployeeId)],
                new Dictionary<string, string>
                {
                    ["subject"] = $"Your {project.Code} check-in is missing",
                    ["message"] = $"your check-in on {project.Code} - {project.Name} for {Describe(period)} hasn't been sent. Please add it under My check-ins.",
                },
                "/me/check-ins"),
            cancellationToken);
        await dbContext.SaveChangesAsync(cancellationToken);
    }

    // ----- Resource performance -----------------------------------------------------------------

    public async Task<CheckInPerformance> PerformanceAsync(CancellationToken cancellationToken)
    {
        CheckInRules rules = await RulesAsync(cancellationToken);
        DateTime localNow = await clock.ToLocalAsync(Now, cancellationToken);
        DateOnly today = DateOnly.FromDateTime(localNow);
        DateOnly from = CheckInPeriod.Of(CheckInCadence.Weekly, today).Start.AddDays(-7 * (TrendWeeks - 1));
        Scope scope = await ScopeAsync(rules, cancellationToken);

        List<ProjectEntityRow> projects = [.. await OpenProjectsAsync(scope.AllProjects ? null : scope.ProjectIds, cancellationToken)];
        List<Guid> projectIds = [.. projects.Select(row => row.Id)];
        List<Member> members = [.. (await MembersAsync(projectIds, null, cancellationToken)).Where(member => member.Start <= today && (member.End is null || member.End >= from))];
        Dictionary<Guid, EmployeeSummary> people = (await employees.GetManyAsync(members.Select(member => member.EmployeeId).Distinct(), cancellationToken)).ToDictionary(person => person.Id);
        members = [.. members.Where(member => scope.Sees(member.ProjectId, people.GetValueOrDefault(member.EmployeeId)?.ManagerEmployeeId))];
        Dictionary<Guid, string> roles = await RoleNamesAsync(members, cancellationToken);
        IReadOnlyDictionary<Guid, ClientSummary> customers = await clients.GetManyAsync(projects.Where(row => row.ClientId is not null).Select(row => row.ClientId!.Value).Distinct(), cancellationToken);

        List<ProjectCheckIn> checkIns = await dbContext.ProjectCheckIns.AsNoTracking()
            .Where(row => projectIds.Contains(row.ProjectId) && row.PeriodStart >= from)
            .ToListAsync(cancellationToken);
        Dictionary<Guid, string> names = await NamesAsync(checkIns.Select(row => row.ReviewedByEmployeeId).OfType<Guid>(), cancellationToken);
        Away away = await AwayAsync(members.Select(member => member.EmployeeId), from, today, cancellationToken);

        List<PerformanceRow> rows = [];
        foreach (Member member in members)
        {
            ProjectEntityRow project = projects.First(row => row.Id == member.ProjectId);
            CheckInCadence cadence = CheckInPolicy.CadenceOf(project.Entity, rules);
            List<ProjectCheckIn> theirs = [.. checkIns.Where(row => row.ProjectId == member.ProjectId && row.EmployeeId == member.EmployeeId)];
            List<CheckInWeek> weeks = Weeks(theirs, today);
            (int onTime, int expected) = Punctuality([.. theirs.Where(row => row.Cadence == cadence)], member, cadence, from, today, rules, localNow, away);
            ProjectCheckIn? latest = theirs.Where(row => row.Status == CheckInStatus.Reviewed).OrderByDescending(row => row.ReviewedAt).FirstOrDefault();
            EmployeeSummary? person = people.GetValueOrDefault(member.EmployeeId);

            rows.Add(new PerformanceRow(
                member.EmployeeId,
                person?.DisplayName ?? "Unknown",
                person?.EmployeeCode,
                roles.GetValueOrDefault(member.RoleId),
                member.AllocationPercent,
                project.Id,
                project.Code,
                cadence,
                onTime,
                expected,
                CheckInSignals.RecentMood(weeks),
                CheckInSignals.RecentRating(weeks),
                CheckInSignals.LatestFit(weeks),
                theirs.OrderByDescending(row => row.PeriodStart).FirstOrDefault(row => row.Workload is not null)?.Workload,
                weeks,
                CheckInSignals.For(weeks, onTime, expected),
                latest?.Feedback,
                latest?.ReviewedByEmployeeId is { } by ? names.GetValueOrDefault(by) : null));
        }

        List<PerformanceProject> summaries = [];
        foreach (ProjectEntityRow project in projects.OrderBy(row => row.Code, StringComparer.OrdinalIgnoreCase))
        {
            List<PerformanceRow> team = [.. rows.Where(row => row.ProjectId == project.Id)];
            if (team.Count == 0)
            {
                continue;
            }

            int onTime = team.Sum(row => row.OnTime);
            int expected = team.Sum(row => row.Expected);
            decimal? rating = CheckInSignals.Average(team.Select(row => row.Rating));
            int fitConcerns = team.Count(row => row.Fit is ProjectFit.NeedsSupport or ProjectFit.NotAFit);
            int flags = team.Sum(row => row.Signals.Count);
            string health = fitConcerns >= 2 || rating < 3 ? "AtRisk" : flags > 0 ? "Watch" : "Healthy";
            summaries.Add(new PerformanceProject(
                project.Id,
                project.Code,
                project.Name,
                project.ClientId is { } client && customers.TryGetValue(client, out ClientSummary? customer) ? customer.Name : null,
                project.BillingType.ToString(),
                team.Select(row => row.EmployeeId).Distinct().Count(),
                expected == 0 ? null : (int)Math.Round(onTime * 100m / expected),
                rating,
                CheckInSignals.Average(team.Select(row => row.Mood)),
                checkIns.Count(row => row.ProjectId == project.Id && row.Status == CheckInStatus.Submitted && (row.NeedsHelp || row.Blockers != null)),
                fitConcerns,
                health));
        }

        return new CheckInPerformance(
            [.. Enumerable.Range(0, TrendWeeks).Select(index => from.AddDays(7 * index))],
            summaries,
            [.. rows.OrderByDescending(row => row.Signals.Count).ThenBy(row => row.EmployeeName, StringComparer.OrdinalIgnoreCase)]);
    }

    // ----- Reminders and escalation (hourly sweep) ----------------------------------------------

    /// <summary>
    /// Reminds people whose check-in is due within the reminder window, flags missed check-ins to the
    /// delivery manager once they reach the setting's count in a row, and tells reviewers each morning
    /// about check-ins waiting longer than allowed. Runs hourly; each part acts in one hour of the day.
    /// </summary>
    public async Task<int> SweepAsync(CancellationToken cancellationToken)
    {
        CheckInRules rules = await RulesAsync(cancellationToken);
        DateTime localNow = await clock.ToLocalAsync(Now, cancellationToken);
        DateOnly today = DateOnly.FromDateTime(localNow);
        List<ProjectEntityRow> projects = [.. await OpenProjectsAsync(null, cancellationToken)];
        if (projects.Count == 0)
        {
            return 0;
        }

        int sent = 0;
        int remindHour = rules.ReminderHoursBefore > 0 ? rules.DueTime.Hour - rules.ReminderHoursBefore : -1;
        int flagHour = rules.DueTime.Hour + 1;
        List<Guid> projectIds = [.. projects.Select(row => row.Id)];
        List<Member> members = await MembersAsync(projectIds, null, cancellationToken);
        DateOnly lookBack = today.AddDays(-7 * (rules.FlagAfterMissed + 2));
        List<ProjectCheckIn> recent = await dbContext.ProjectCheckIns.AsNoTracking()
            .Where(row => projectIds.Contains(row.ProjectId) && row.PeriodStart >= lookBack)
            .ToListAsync(cancellationToken);
        bool Has(Guid projectId, Guid employeeId, CheckInPeriod period) => recent.Any(row => row.ProjectId == projectId && row.EmployeeId == employeeId && row.Cadence == period.Cadence && row.PeriodStart == period.Start);

        if (localNow.Hour == remindHour || localNow.Hour == flagHour)
        {
            // Nobody is reminded or flagged for a day on leave or a holiday.
            Away away = await AwayAsync(members.Select(member => member.EmployeeId), lookBack, today, cancellationToken);
            foreach (ProjectEntityRow project in projects)
            {
                CheckInCadence cadence = CheckInPolicy.CadenceOf(project.Entity, rules);
                CheckInPeriod current = CheckInPeriod.Of(cadence, today);
                foreach (CheckInPeriod period in new[] { current, current.Previous() }.Where(period => CheckInPolicy.DueOn(period, rules) == today && (cadence == CheckInCadence.Weekly || CheckInPolicy.IsWorkingDay(today))))
                {
                    List<Member> owing = [.. members.Where(member => member.ProjectId == project.Id && member.IsOn(period.Start) && !away.Excused(member.EmployeeId, period) && !Has(project.Id, member.EmployeeId, period))];
                    if (localNow.Hour == remindHour && owing.Count > 0)
                    {
                        await notifier.NotifyAsync(
                            new NotificationRequest(
                                NotificationTemplates.ProjectCheckIn,
                                [.. owing.Select(member => new NotificationRecipient(member.EmployeeId))],
                                new Dictionary<string, string>
                                {
                                    ["subject"] = $"{project.Code} check-in due by {DueText(rules)}",
                                    ["message"] = $"your check-in on {project.Code} - {project.Name} for {Describe(period)} is due by {DueText(rules)} today. It takes about two minutes.",
                                },
                                "/me/check-ins"),
                            cancellationToken);
                        sent += owing.Count;
                    }

                    if (localNow.Hour == flagHour)
                    {
                        foreach (Member member in owing)
                        {
                            // Missed in a row: periods away are stepped over, neither counting nor breaking the run.
                            int run = 1;
                            CheckInPeriod back = period.Previous();
                            for (int step = 0; step < 60 && run <= rules.FlagAfterMissed && member.IsOn(back.Start) && !Has(project.Id, member.EmployeeId, back); step++)
                            {
                                if (!away.Excused(member.EmployeeId, back))
                                {
                                    run++;
                                }

                                back = back.Previous();
                            }

                            if (run != rules.FlagAfterMissed || (project.DeliveryManagerId ?? project.ProjectManagerId) is not { } manager)
                            {
                                continue;
                            }

                            EmployeeSummary? person = await employees.GetAsync(member.EmployeeId, cancellationToken);
                            await notifier.NotifyAsync(
                                new NotificationRequest(
                                    NotificationTemplates.ProjectCheckIn,
                                    [new NotificationRecipient(manager)],
                                    new Dictionary<string, string>
                                    {
                                        ["subject"] = $"{person?.DisplayName ?? "Someone"} missed {run} check-ins on {project.Code}",
                                        ["message"] = $"{person?.DisplayName ?? "a team member"} has missed {run} check-ins in a row on {project.Code} - {project.Name}, the latest for {Describe(period)}.",
                                    },
                                    "/projects/check-in-review"),
                                cancellationToken);
                            sent++;
                        }
                    }
                }
            }
        }

        if (localNow.Hour == 9)
        {
            DateTime cutoff = Now.AddDays(-rules.ReviewWithinDays);
            List<ProjectCheckIn> waiting = [.. recent.Where(row => row.Status == CheckInStatus.Submitted && row.SubmittedAt <= cutoff)];
            Dictionary<Guid, EmployeeSummary> people = (await employees.GetManyAsync(waiting.Select(row => row.EmployeeId).Distinct(), cancellationToken)).ToDictionary(person => person.Id);
            foreach (IGrouping<Guid, ProjectCheckIn> group in waiting
                .Select(row => (row, reviewer: ReviewerOf(rules, projects.First(project => project.Id == row.ProjectId), people.GetValueOrDefault(row.EmployeeId)?.ManagerEmployeeId)))
                .Where(pair => pair.reviewer is not null)
                .GroupBy(pair => pair.reviewer!.Value, pair => pair.row))
            {
                int count = group.Count();
                await notifier.NotifyAsync(
                    new NotificationRequest(
                        NotificationTemplates.ProjectCheckIn,
                        [new NotificationRecipient(group.Key)],
                        new Dictionary<string, string>
                        {
                            ["subject"] = count == 1 ? "A check-in is waiting for your review" : $"{count} check-ins are waiting for your review",
                            ["message"] = $"{count} check-in{(count == 1 ? " has" : "s have")} waited more than {rules.ReviewWithinDays} day{(rules.ReviewWithinDays == 1 ? string.Empty : "s")} for your review. Open Check-in Review to rate them.",
                        },
                        "/projects/check-in-review"),
                    cancellationToken);
                sent++;
            }
        }

        await dbContext.SaveChangesAsync(cancellationToken);
        return sent;
    }

    // ----- Helpers ------------------------------------------------------------------------------

    private static CheckInPeriod CurrentPeriod(CheckInCadence cadence, DateOnly today)
    {
        DateOnly day = today;
        while (cadence == CheckInCadence.Daily && !CheckInPolicy.IsWorkingDay(day))
        {
            day = day.AddDays(-1);
        }

        return CheckInPeriod.Of(cadence, day);
    }

    private static IEnumerable<CheckInPeriod> PeriodsBetween(CheckInCadence cadence, DateOnly from, DateOnly to)
    {
        CheckInPeriod period = CheckInPeriod.Of(cadence, from);
        if (period.Start < from)
        {
            period = CheckInPeriod.Of(cadence, period.End.AddDays(1));
        }

        while (period.Start <= to)
        {
            if (cadence == CheckInCadence.Weekly || CheckInPolicy.IsWorkingDay(period.Start))
            {
                yield return period;
            }

            period = CheckInPeriod.Of(cadence, period.End.AddDays(1));
        }
    }

    /// <summary>Periods owed and sent on time; a period away counts only when a check-in was sent anyway.</summary>
    private static (int OnTime, int Expected) Punctuality(IReadOnlyCollection<ProjectCheckIn> checkIns, Member member, CheckInCadence cadence, DateOnly from, DateOnly today, CheckInRules rules, DateTime localNow, Away away)
    {
        int expected = 0;
        int onTime = 0;
        foreach (CheckInPeriod period in PeriodsBetween(cadence, from, today))
        {
            if (!member.IsOn(period.Start) || !CheckInPolicy.IsPastDue(period, rules, localNow))
            {
                continue;
            }

            ProjectCheckIn? sent = checkIns.FirstOrDefault(row => row.PeriodStart == period.Start);
            if (sent is null && away.Excused(member.EmployeeId, period))
            {
                continue;
            }

            expected++;
            if (sent is { SubmittedLate: false })
            {
                onTime++;
            }
        }

        return (onTime, expected);
    }

    /// <summary>Full days of approved leave and public holidays (optional ones are working days), by person.</summary>
    private async Task<Away> AwayAsync(IEnumerable<Guid> employeeIds, DateOnly from, DateOnly to, CancellationToken cancellationToken)
    {
        List<Guid> ids = [.. employeeIds.Distinct()];
        if (ids.Count == 0)
        {
            return new Away([]);
        }

        HashSet<(Guid, DateOnly)> days = [];
        IReadOnlyList<LeaveDay> leaveDays = await leave.GetApprovedLeaveAsync(ids, from, to, cancellationToken);
        foreach (IGrouping<(Guid EmployeeId, DateOnly Date), LeaveDay> day in leaveDays.GroupBy(row => (row.EmployeeId, row.Date)))
        {
            // Two half days make a full one.
            if (day.Any(row => !row.IsHalfDay) || day.Count() >= 2)
            {
                days.Add(day.Key);
            }
        }

        foreach ((Guid employeeId, IReadOnlyList<HolidayEntry> holidays) in await leave.GetHolidaysAsync(ids, from, to, cancellationToken))
        {
            foreach (HolidayEntry holiday in holidays.Where(holiday => !holiday.IsOptional))
            {
                days.Add((employeeId, holiday.Date));
            }
        }

        return new Away(days);
    }

    private sealed class Away(HashSet<(Guid, DateOnly)> days)
    {
        public bool Excused(Guid employeeId, CheckInPeriod period) => CheckInPolicy.IsExcused(period, day => days.Contains((employeeId, day)));
    }

    /// <summary>The trend weeks, oldest first, with the averages of the check-ins that started in each.</summary>
    private static List<CheckInWeek> Weeks(IEnumerable<ProjectCheckIn> checkIns, DateOnly today)
    {
        DateOnly first = CheckInPeriod.Of(CheckInCadence.Weekly, today).Start.AddDays(-7 * (TrendWeeks - 1));
        List<ProjectCheckIn> list = [.. checkIns];
        return [.. Enumerable.Range(0, TrendWeeks).Select(index =>
        {
            DateOnly start = first.AddDays(7 * index);
            List<ProjectCheckIn> inWeek = [.. list.Where(row => row.PeriodStart >= start && row.PeriodStart <= start.AddDays(6))];
            return new CheckInWeek(
                start,
                CheckInSignals.Average(inWeek.Select(row => (decimal?)row.Mood)),
                CheckInSignals.Average(inWeek.Select(row => (decimal?)row.Rating)),
                inWeek.Where(row => row.Fit is not null).OrderByDescending(row => row.ReviewedAt).FirstOrDefault()?.Fit);
        })];
    }

    private static Guid? ReviewerOf(CheckInRules rules, ProjectEntityRow project, Guid? reportingManager) => rules.Reviewer switch
    {
        // A default project is nobody's delivery: the person's own manager reads it, else the head of department who runs it.
        _ when project.IsDefault => reportingManager ?? project.ProjectManagerId,
        CheckInReviewer.DeliveryManager => project.DeliveryManagerId ?? project.ProjectManagerId,
        CheckInReviewer.ReportingManager => reportingManager ?? project.ProjectManagerId,
        _ => project.ProjectManagerId,
    };

    private static string DueText(CheckInRules rules) => rules.DueTime.ToString("h:mm tt", System.Globalization.CultureInfo.InvariantCulture);

    private static string Describe(CheckInPeriod period) => period.Cadence == CheckInCadence.Daily
        ? period.Start.ToString("ddd d MMM", System.Globalization.CultureInfo.InvariantCulture)
        : $"the week of {period.Start.ToString("d MMM", System.Globalization.CultureInfo.InvariantCulture)}";

    private async Task<(ProjectCheckIn CheckIn, ProjectEntityRow Project, CheckInRules Rules, Guid Me)> LoadForReviewAsync(Guid checkInId, CancellationToken cancellationToken)
    {
        Guid me = access.RequireEmployee();
        CheckInRules rules = await RulesAsync(cancellationToken);
        ProjectCheckIn checkIn = await dbContext.ProjectCheckIns.FirstOrDefaultAsync(row => row.Id == checkInId, cancellationToken)
            ?? throw new NotFoundException("Check-in", checkInId);
        Scope scope = await ScopeAsync(rules, cancellationToken);
        EmployeeSummary? person = await employees.GetAsync(checkIn.EmployeeId, cancellationToken);
        ProjectEntityRow project = (await OpenProjectsAsync([checkIn.ProjectId], cancellationToken, includeClosed: true, includeDefaults: true)).FirstOrDefault()
            ?? throw new NotFoundException("Check-in", checkInId);
        if (!scope.Sees(checkIn.ProjectId, person?.ManagerEmployeeId, project.IsDefault))
        {
            throw new NotFoundException("Check-in", checkInId);
        }

        if (checkIn.EmployeeId == me)
        {
            throw new ForbiddenException("CHECKIN_OWN", "You cannot review your own check-in.");
        }

        return (checkIn, project, rules, me);
    }

    private async Task NotifyReviewedAsync(ProjectCheckIn checkIn, ProjectEntityRow project, CheckInRules rules, CancellationToken cancellationToken)
    {
        CheckInPeriod period = new(checkIn.Cadence, checkIn.PeriodStart, checkIn.PeriodEnd);
        string what = rules.FeedbackVisible && checkIn.Rating is { } rating ? $"rated it {rating}/5" : "reviewed it";
        string comment = rules.FeedbackVisible && checkIn.Feedback is { } feedback ? $" \"{feedback}\"" : string.Empty;
        await notifier.NotifyAsync(
            new NotificationRequest(
                NotificationTemplates.ProjectCheckIn,
                [new NotificationRecipient(checkIn.EmployeeId)],
                new Dictionary<string, string>
                {
                    ["subject"] = $"Your {project.Code} check-in was reviewed",
                    ["message"] = $"your check-in on {project.Code} for {Describe(period)} has been reviewed: your manager {what}.{comment}",
                },
                "/me/check-ins"),
            cancellationToken);
    }

    private async Task<CheckInItem> ItemAsync(ProjectCheckIn checkIn, ProjectEntityRow project, CheckInRules rules, CancellationToken cancellationToken)
    {
        EmployeeSummary? person = await employees.GetAsync(checkIn.EmployeeId, cancellationToken);
        List<Member> member = await MembersAsync([checkIn.ProjectId], checkIn.EmployeeId, cancellationToken);
        Dictionary<Guid, string> roles = await RoleNamesAsync(member, cancellationToken);
        Dictionary<Guid, string> names = await NamesAsync(checkIn.ReviewedByEmployeeId is { } by ? [by] : [], cancellationToken);
        return ForReviewer(checkIn, project, person, member.Count > 0 ? roles.GetValueOrDefault(member[0].RoleId) : project.IsDefault ? DefaultRole : null, rules, names, false);
    }

    private static CheckInItem ForReviewer(ProjectCheckIn row, ProjectEntityRow project, EmployeeSummary? person, string? role, CheckInRules rules, Dictionary<Guid, string> names, bool canReview) => new(
        row.Id,
        project.Id,
        project.Code,
        project.Name,
        row.EmployeeId,
        person?.DisplayName ?? "Unknown",
        person?.EmployeeCode,
        role,
        row.Cadence,
        row.PeriodStart,
        row.PeriodEnd,
        row.Status.ToString(),
        row.SubmittedAt,
        row.SubmittedLate,
        row.Done,
        row.Next,
        row.Blockers,
        row.NeedsHelp,
        row.Mood,
        row.Workload,
        CheckInPolicy.RatingRequired(rules.RatingRule, row.Cadence, row.PeriodStart),
        row.ReviewedByEmployeeId is { } by ? names.GetValueOrDefault(by) : null,
        row.ReviewedAt,
        row.Rating,
        row.Delivery,
        row.Quality,
        row.Communication,
        row.Ownership,
        row.Fit,
        row.Feedback,
        row.PrivateNote,
        canReview);

    /// <summary>The person's own view: no private note, and no rating or feedback when the organisation keeps them private.</summary>
    private static CheckInItem ForOwner(ProjectCheckIn row, ProjectEntityRow project, CheckInRules rules, Dictionary<Guid, string> names)
    {
        CheckInItem item = ForReviewer(row, project, null, null, rules, names, false) with { EmployeeName = string.Empty, PrivateNote = null };
        return rules.FeedbackVisible
            ? item
            : item with { Rating = null, Delivery = null, Quality = null, Communication = null, Ownership = null, Fit = null, Feedback = null };
    }

    private static CheckInItem Missed(ProjectEntityRow project, Member member, EmployeeSummary? person, string? role, CheckInPeriod period, CheckInRules rules) => new(
        null, project.Id, project.Code, project.Name, member.EmployeeId, person?.DisplayName ?? "Unknown", person?.EmployeeCode, role,
        period.Cadence, period.Start, period.End, "Missed", null, false, null, null, null, false, null, null,
        CheckInPolicy.RatingRequired(rules.RatingRule, period.Cadence, period.Start), null, null, null, null, null, null, null, null, null, null, false);

    private async Task<Dictionary<Guid, string>> NamesAsync(IEnumerable<Guid> ids, CancellationToken cancellationToken)
    {
        List<Guid> distinct = [.. ids.Distinct()];
        return distinct.Count == 0 ? [] : (await employees.GetManyAsync(distinct, cancellationToken)).ToDictionary(person => person.Id, person => person.DisplayName);
    }

    private async Task<Dictionary<Guid, string>> RoleNamesAsync(IEnumerable<Member> members, CancellationToken cancellationToken)
    {
        List<Guid> roleIds = [.. members.Select(member => member.RoleId).Distinct()];
        return roleIds.Count == 0 ? [] : await dbContext.ProjectRoles.AsNoTracking().Where(role => roleIds.Contains(role.Id)).ToDictionaryAsync(role => role.Id, role => role.Name, cancellationToken);
    }

    /// <summary>Team rows by project and person, folded into one span each (someone may hold two roles).</summary>
    private async Task<List<Member>> MembersAsync(IReadOnlyCollection<Guid>? projectIds, Guid? employeeId, CancellationToken cancellationToken)
    {
        IQueryable<ProjectTeamMember> query = dbContext.ProjectTeamMembers.AsNoTracking();
        if (projectIds is not null)
        {
            query = query.Where(row => projectIds.Contains(row.ProjectId));
        }

        if (employeeId is { } id)
        {
            query = query.Where(row => row.EmployeeId == id);
        }

        List<ProjectTeamMember> rows = await query.ToListAsync(cancellationToken);
        return [.. rows
            .GroupBy(row => (row.ProjectId, row.EmployeeId))
            .Select(group =>
            {
                ProjectTeamMember main = group.OrderByDescending(row => row.AllocationPercent).First();
                return new Member(
                    group.Key.ProjectId,
                    group.Key.EmployeeId,
                    group.Min(row => row.StartDate),
                    group.Any(row => row.EndDate is null) ? null : group.Max(row => row.EndDate),
                    main.ProjectRoleId,
                    Math.Min(100, group.Where(row => row.Status == TeamMemberStatus.Active).Sum(row => row.AllocationPercent)));
            })];
    }

    /// <summary>What someone's place on their department's default project is called, in place of a team role.</summary>
    private const string DefaultRole = "Default project";

    /// <summary>The person's place on their default project once they have joined; it is worked out, so there is no team row to read.</summary>
    private async Task<List<Member>> DefaultPlacesAsync(Guid employeeId, DateOnly today, CancellationToken cancellationToken)
        => [.. (await defaults.MembershipsAsync(employeeId, cancellationToken))
            .Where(place => place.StartDate <= today)
            .Select(place => new Member(place.ProjectId, employeeId, place.StartDate, null, Guid.Empty, 0))];

    /// <summary>Check-ins sent on default projects that the caller reviews, with who sent them.</summary>
    private async Task<List<(ProjectCheckIn CheckIn, ProjectEntityRow Project, EmployeeSummary? Person)>> OnDefaultProjectsAsync(Scope scope, DateOnly from, CancellationToken cancellationToken)
    {
        if (!scope.AllProjects && scope.Me is null)
        {
            return [];
        }

        List<ProjectCheckIn> sent = await dbContext.ProjectCheckIns.AsNoTracking()
            .Where(row => row.PeriodStart >= from && dbContext.Set<Domain.Project>().Any(project => project.Id == row.ProjectId && project.Type == ProjectType.DepartmentDefault))
            .ToListAsync(cancellationToken);
        if (sent.Count == 0)
        {
            return [];
        }

        Dictionary<Guid, ProjectEntityRow> projects = (await OpenProjectsAsync([.. sent.Select(row => row.ProjectId).Distinct()], cancellationToken, includeClosed: true, includeDefaults: true)).ToDictionary(row => row.Id);
        Dictionary<Guid, EmployeeSummary> people = (await employees.GetManyAsync(sent.Select(row => row.EmployeeId).Distinct(), cancellationToken)).ToDictionary(person => person.Id);
        return [.. sent
            .Where(row => scope.Sees(row.ProjectId, people.GetValueOrDefault(row.EmployeeId)?.ManagerEmployeeId, onDefault: true))
            .Select(row => (row, projects[row.ProjectId], people.GetValueOrDefault(row.EmployeeId)))];
    }

    /// <summary>Default projects are left out unless asked for: no one is expected to check in on them, so they are not chased or scored.</summary>
    private async Task<List<ProjectEntityRow>> OpenProjectsAsync(IReadOnlyCollection<Guid>? ids, CancellationToken cancellationToken, bool includeClosed = false, bool includeDefaults = false)
    {
        IQueryable<Domain.Project> query = dbContext.Projects.AsNoTracking();
        if (!includeDefaults)
        {
            query = query.Where(project => project.Type != ProjectType.DepartmentDefault);
        }

        if (!includeClosed)
        {
            query = query.Where(project => project.Status == ProjectStatus.Active || project.Status == ProjectStatus.OnHold);
        }

        if (ids is not null)
        {
            query = query.Where(project => ids.Contains(project.Id));
        }

        return [.. (await query.ToListAsync(cancellationToken)).Select(project => new ProjectEntityRow(project))];
    }

    /// <summary>
    /// Whose check-ins the caller reviews: every project with an organisation-wide grant; otherwise the projects
    /// they manage or deliver, plus their own reports' check-ins when the reporting manager reviews.
    /// </summary>
    private async Task<Scope> ScopeAsync(CheckInRules rules, CancellationToken cancellationToken)
    {
        bool all = await access.IsTenantWideAsync(Permissions.Project.CheckInReview, cancellationToken);
        if (all || access.Me is not { } me || !await access.HasAsync(Permissions.Project.CheckInReview, cancellationToken))
        {
            return new Scope(all, [], null, false);
        }

        HashSet<Guid> managed = [.. await dbContext.Projects.AsNoTracking()
            .Where(project => project.ProjectManagerEmployeeId == me || project.DeliveryManagerEmployeeId == me)
            .Select(project => project.Id)
            .ToListAsync(cancellationToken)];
        bool reports = rules.Reviewer == CheckInReviewer.ReportingManager;
        return new Scope(false, managed, me, reports);
    }

    private sealed record Scope(bool AllProjects, HashSet<Guid> Managed, Guid? Me, bool ReportsToo)
    {
        /// <summary>The projects to load: everything when reports count too, since a report may be on any project.</summary>
        public IReadOnlyCollection<Guid>? ProjectIds => ReportsToo ? null : Managed;

        /// <summary>On a default project the person's own manager reviews, whoever reviews elsewhere.</summary>
        public bool Sees(Guid projectId, Guid? managerOfPerson, bool onDefault = false)
            => AllProjects || Managed.Contains(projectId) || ((ReportsToo || onDefault) && Me is not null && managerOfPerson == Me);
    }

    private sealed record Member(Guid ProjectId, Guid EmployeeId, DateOnly Start, DateOnly? End, Guid RoleId, int AllocationPercent)
    {
        public bool IsOn(DateOnly day) => Start <= day && (End is null || End >= day);
    }
}

/// <summary>A project with the fields check-ins read, and the entity for its tracking override.</summary>
internal sealed record ProjectEntityRow(Domain.Project Entity)
{
    public Guid Id => Entity.Id;

    public string Code => Entity.Code;

    public string Name => Entity.Name;

    public Guid? ClientId => Entity.ClientId;

    public ProjectBillingType BillingType => Entity.BillingType;

    public Guid? ProjectManagerId => Entity.ProjectManagerEmployeeId;

    public Guid? DeliveryManagerId => Entity.DeliveryManagerEmployeeId;

    public bool IsDefault => Entity.Type == ProjectType.DepartmentDefault;
}

public sealed record CheckInSettingsView(CheckInRules Rules, IReadOnlyList<ProjectCheckInRow> Projects);

/// <summary>A project's check-in cadence: its own choice (null follows the organisation) and what applies.</summary>
public sealed record ProjectCheckInRow(
    Guid ProjectId,
    string Code,
    string Name,
    string? CustomerName,
    string BillingType,
    string? ProjectManagerName,
    CheckInCadence? Cadence,
    CheckInCadence EffectiveCadence);

public sealed record ProjectCadenceBody(CheckInCadence? Cadence);

public sealed record CheckInQuestions(bool Next, bool Blockers, bool Mood, bool Workload, bool FeedbackVisible);

public sealed record MyCheckInsView(CheckInQuestions Questions, IReadOnlyList<MyCheckInProject> Projects, IReadOnlyList<CheckInItem> Feedback);

/// <summary>One of the caller's projects: its current period and check-in, the last few periods, and the trend.</summary>
public sealed record MyCheckInProject(
    Guid ProjectId,
    string Code,
    string Name,
    CheckInCadence? Cadence,
    string? ReviewerName,
    DateOnly? PeriodStart,
    DateOnly? PeriodEnd,
    DateTime? DueAt,
    bool PastDue,
    CheckInItem? Current,
    IReadOnlyList<CheckInPeriodState> Periods,
    IReadOnlyList<CheckInWeek> Trend,
    int OnTime,
    int Expected,
    bool Optional = false);

/// <summary><paramref name="State"/>: Sent, Rated, Seen, Missed, Due, Away (on leave or a holiday) or None (not on the project then).</summary>
public sealed record CheckInPeriodState(DateOnly Start, DateOnly End, string State, int? Rating);

/// <summary>A check-in, or a missed one (no id, status Missed).</summary>
public sealed record CheckInItem(
    Guid? Id,
    Guid ProjectId,
    string ProjectCode,
    string ProjectName,
    Guid EmployeeId,
    string EmployeeName,
    string? EmployeeCode,
    string? RoleName,
    CheckInCadence Cadence,
    DateOnly PeriodStart,
    DateOnly PeriodEnd,
    string Status,
    DateTime? SubmittedAt,
    bool Late,
    string? Done,
    string? Next,
    string? Blockers,
    bool NeedsHelp,
    int? Mood,
    CheckInWorkload? Workload,
    bool RatingRequired,
    string? ReviewerName,
    DateTime? ReviewedAt,
    int? Rating,
    int? Delivery,
    int? Quality,
    int? Communication,
    int? Ownership,
    ProjectFit? Fit,
    string? Feedback,
    string? PrivateNote,
    bool CanReview);

public sealed record SubmitCheckInBody(Guid ProjectId, string Done, string? Next, string? Blockers, bool NeedsHelp, int? Mood, CheckInWorkload? Workload);

public sealed record AcknowledgeCheckInBody(string? Feedback, string? PrivateNote);

public sealed record RemindCheckInBody(Guid ProjectId, Guid EmployeeId, DateOnly PeriodStart);

public sealed record CheckInProjectOption(Guid Id, string Code, string Name);

public sealed record CheckInReviewList(
    IReadOnlyList<CheckInItem> Items,
    IReadOnlyList<CheckInProjectOption> Projects,
    CheckInRatingRule RatingRule,
    bool AskFit,
    bool PrivateNotes,
    bool FeedbackVisible,
    int FlagAfterMissed);

public sealed record PerformanceRow(
    Guid EmployeeId,
    string EmployeeName,
    string? EmployeeCode,
    string? RoleName,
    int AllocationPercent,
    Guid ProjectId,
    string ProjectCode,
    CheckInCadence Cadence,
    int OnTime,
    int Expected,
    decimal? Mood,
    decimal? Rating,
    ProjectFit? Fit,
    CheckInWorkload? Workload,
    IReadOnlyList<CheckInWeek> Weeks,
    IReadOnlyList<CheckInSignal> Signals,
    string? LatestFeedback,
    string? LatestReviewer);

/// <summary><paramref name="Health"/>: Healthy, Watch or AtRisk.</summary>
public sealed record PerformanceProject(
    Guid ProjectId,
    string Code,
    string Name,
    string? CustomerName,
    string BillingType,
    int People,
    int? OnTimePercent,
    decimal? Rating,
    decimal? Mood,
    int OpenBlockers,
    int FitConcerns,
    string Health);

public sealed record CheckInPerformance(IReadOnlyList<DateOnly> Weeks, IReadOnlyList<PerformanceProject> Projects, IReadOnlyList<PerformanceRow> People);
