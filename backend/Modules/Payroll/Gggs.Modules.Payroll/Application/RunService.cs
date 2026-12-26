using System.Globalization;
using System.Text.Json;
using Gggs.BuildingBlocks.Application;
using Gggs.BuildingBlocks.Domain.Exceptions;
using Gggs.BuildingBlocks.Messaging;
using Gggs.BuildingBlocks.Installation;
using Gggs.BuildingBlocks.Security;
using Gggs.Data;
using Gggs.Modules.Attendance.Contracts;
using Gggs.Modules.Benefits.Contracts;
using Gggs.Modules.Compliance.Contracts;
using Gggs.Modules.Employee.Contracts;
using Gggs.Modules.Leave.Contracts;
using Gggs.Modules.Notification.Contracts;
using Gggs.Modules.Organization.Contracts;
using Gggs.Modules.Payroll.Contracts;
using Gggs.Modules.Payroll.Domain;
using Gggs.Modules.Payroll.Infrastructure;
using Gggs.Modules.Workflow.Contracts;
using Microsoft.EntityFrameworkCore;

namespace Gggs.Modules.Payroll.Application;

public sealed record RunItem(
    Guid Id,
    DateOnly Period,
    DateOnly PeriodEnd,
    string Label,
    DateOnly PayDate,
    Guid? CompanyId,
    RunStatus Status,
    string Currency,
    int EmployeeCount,
    decimal Gross,
    decimal Deductions,
    decimal Net,
    decimal EmployerCost,
    int Warnings,
    int Errors,
    DateTime? CalculatedDate,
    DateTime? ApprovedDate,
    DateTime? FinalizedDate,
    DateTime? PaidDate,
    string? PaymentReference,
    string? Notes,
    Guid? WorkflowInstanceId,
    PayrollRunKind Kind = PayrollRunKind.Regular,
    Guid? EmployeeId = null,
    string? EmployeeName = null);

public sealed record ReadinessCheck(string Code, string Level, string Message, int Count);

public sealed record StatutoryTotals(decimal PfEmployee, decimal PfEmployer, decimal EsiEmployee, decimal EsiEmployer, decimal ProfessionalTax, decimal Tds, decimal LabourWelfare);

public sealed record RunDetail(RunItem Run, IReadOnlyList<ReadinessCheck> Readiness, StatutoryTotals Statutory, RunItem? Previous, decimal? NetVariancePercent, int Held);

public sealed record RunItemRow(
    Guid Id,
    Guid EmployeeId,
    string EmployeeCode,
    string EmployeeName,
    string? Designation,
    ItemStatus Status,
    decimal PaidDays,
    decimal LopDays,
    decimal Gross,
    decimal Deductions,
    decimal Net,
    bool OnHold,
    string? HoldReason,
    int IssueCount,
    string? FirstIssue);

public sealed record RunItemDetail(
    Guid Id,
    Guid RunId,
    Guid EmployeeId,
    string EmployeeCode,
    string EmployeeName,
    string? Designation,
    ItemStatus Status,
    decimal PeriodDays,
    decimal PaidDays,
    decimal LopDays,
    decimal AnnualCtc,
    decimal Gross,
    decimal Reimbursements,
    decimal Deductions,
    decimal Net,
    decimal EmployerContributions,
    IReadOnlyList<PayLine> Lines,
    IReadOnlyList<AppliedRule> Rules,
    TaxComputation? Tax,
    ProvidentFundFigures? ProvidentFund,
    IReadOnlyList<string> Issues,
    string? StateCode,
    bool OnHold,
    string? HoldReason);

public sealed record RunItemQuery
{
    public ItemStatus? Status { get; init; }

    public bool? OnHold { get; init; }

    public string? Search { get; init; }

    public int? Page { get; init; }

    public int? PageSize { get; init; }
}

public sealed record CreateRunBody(DateOnly Period, DateOnly? PayDate, Guid? CompanyId, string? Notes);

public sealed record HoldBody(string Reason);

public sealed record PaidBody(DateOnly PaidOn, string? Reference);

public sealed record SubmitRunOutcome(RunStatus Status, Guid? WorkflowInstanceId);

/// <summary>
/// Monthly payroll runs (spec §21): readiness, calculation, holds, approval through the workflow,
/// finalization - which publishes payslips and settles inputs - and payment.
/// </summary>
internal sealed class RunService(
    AppDbContext dbContext,
    PayrollCatalog catalog,
    IEmployeeDirectory employees,
    IEmployeePayrollDetails payrollDetails,
    IOrgStructure organization,
    ILeaveCalendar leave,
    IAttendanceLedger attendance,
    IBenefitCharges benefits,
    IWorkflowStarter workflow,
    IWorkflowTasks approvals,
    IPermissionProvider permissions,
    INotifier notifier,
    IIntegrationEventPublisher publisher,
    ICurrentUser currentUser,
    TimeProvider timeProvider)
{
    public const string SubjectType = "payroll.run";

    public static WorkflowSubject Subject { get; } = new(
        SubjectType,
        "Approve a payroll run",
        "payroll",
        [
            new WorkflowSubjectField("netPay", "Net pay", WorkflowFieldType.Number),
            new WorkflowSubjectField("employees", "Employees paid", WorkflowFieldType.Number),
            new WorkflowSubjectField("variancePercent", "Change in net pay from last month (%)", WorkflowFieldType.Number),
        ]);

    private DateTime Now => timeProvider.GetUtcNow().UtcDateTime;

    // ----- Runs ---------------------------------------------------------------------------------

    public async Task<IReadOnlyList<RunItem>> ListAsync(int? year, CancellationToken cancellationToken)
    {
        IQueryable<PayrollRun> runs = dbContext.PayrollRuns.AsNoTracking();
        if (year is { } fy)
        {
            DateOnly start = FinancialYear.Start(fy);
            DateOnly end = FinancialYear.End(fy);
            runs = runs.Where(run => run.Period >= start && run.Period <= end);
        }

        List<PayrollRun> rows = await runs.OrderByDescending(run => run.Period).ThenByDescending(run => run.CreatedDate).Take(60).ToListAsync(cancellationToken);
        Dictionary<Guid, string> leavers = (await employees.GetManyAsync(rows.Where(run => run.EmployeeId != null).Select(run => run.EmployeeId!.Value).Distinct(), cancellationToken))
            .ToDictionary(person => person.Id, person => person.DisplayName);
        return [.. rows.Select(run => Item(run) with { EmployeeName = run.EmployeeId is { } leaver ? leavers.GetValueOrDefault(leaver) : null })];
    }

    /// <summary>A run for whoever may see payroll runs, or was asked to approve this one.</summary>
    public async Task<RunDetail> ReadAsync(Guid id, CancellationToken cancellationToken)
        => (await permissions.GetCurrentAsync(cancellationToken)).Has(Permissions.Payroll.RunView) || await approvals.IsMyApprovalAsync(SubjectType, id, cancellationToken)
            ? await GetAsync(id, cancellationToken)
            : throw new NotFoundException(nameof(PayrollRun), id);

    public async Task<RunDetail> GetAsync(Guid id, CancellationToken cancellationToken)
    {
        PayrollRun run = await RunAsync(id, tracked: false, cancellationToken);
        List<PayrollRunItem> items = await dbContext.PayrollRunItems.AsNoTracking().Where(item => item.RunId == id).ToListAsync(cancellationToken);
        PayrollRun? previous = await dbContext.PayrollRuns.AsNoTracking()
            .Where(other => other.Kind == PayrollRunKind.Regular && other.Period < run.Period && other.CompanyId == run.CompanyId && (other.Status == RunStatus.Finalized || other.Status == RunStatus.Paid))
            .OrderByDescending(other => other.Period)
            .FirstOrDefaultAsync(cancellationToken);

        IReadOnlyList<ReadinessCheck> readiness = run.IsLocked || run.Status == RunStatus.Cancelled ? [] : await ReadinessAsync(run, items, cancellationToken);
        List<PayrollRunItem> payable = [.. items.Where(item => item.IsPayable)];
        decimal Total(params string[] codes) => payable.SelectMany(item => item.Lines).Where(line => codes.Contains(line.Code)).Sum(line => line.Amount);
        var statutory = new StatutoryTotals(
            Total(StatutoryKeys.ProvidentFundEmployee), Total(StatutoryKeys.ProvidentFundEmployer), Total(StatutoryKeys.StateInsuranceEmployee),
            Total(StatutoryKeys.StateInsuranceEmployer), Total(StatutoryKeys.ProfessionalTax), Total(StatutoryKeys.IncomeTax),
            Total(StatutoryKeys.LabourWelfareEmployee, StatutoryKeys.LabourWelfareEmployer));
        decimal? variance = previous is { Net: > 0 } && run.Net > 0 ? Math.Round((run.Net - previous.Net) * 100 / previous.Net, 1) : null;
        return new RunDetail(Item(run), readiness, statutory, previous is null ? null : Item(previous), variance, items.Count(item => item.OnHold));
    }

    public async Task<RunItem> CreateAsync(CreateRunBody body, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(body);
        DateOnly period = new(body.Period.Year, body.Period.Month, 1);
        // A run for everyone and one for a company would both pay that company's people.
        if (await dbContext.PayrollRuns.AnyAsync(run => run.Kind == PayrollRunKind.Regular && run.Period == period && run.Status != RunStatus.Cancelled
            && (run.CompanyId == body.CompanyId || run.CompanyId == null || body.CompanyId == null), cancellationToken))
        {
            throw new DomainRuleException("RUN_EXISTS", $"There is already a payroll run for {period:MMMM yyyy}.");
        }

        PayrollSettings settings = await catalog.SettingsAsync(cancellationToken);
        DateOnly end = period.AddMonths(1).AddDays(-1);
        DateOnly payDate = body.PayDate ?? new DateOnly(end.Year, end.Month, Math.Min(settings.PayDay, end.Day));
        var run = PayrollRun.Open(period, payDate, body.CompanyId, settings.DefaultCurrency, body.Notes);
        dbContext.PayrollRuns.Add(run);
        await dbContext.SaveChangesAsync(cancellationToken);
        return Item(run);
    }

    /// <summary>Calculates (or recalculates) everyone in the run. Holds survive a recalculation.</summary>
    public async Task<RunDetail> CalculateAsync(Guid id, CancellationToken cancellationToken)
    {
        PayrollRun run = await RunAsync(id, tracked: true, cancellationToken);
        run.EnsureCalculable();
        PayrollSettings settings = await catalog.SettingsAsync(cancellationToken);

        List<EmployeeSummary> people = await PeopleAsync(run, cancellationToken);
        List<Guid> ids = [.. people.Select(person => person.Id)];

        List<EmployeeSalary> salaries = run.SalaryExcluded ? [] : await dbContext.EmployeeSalaries.AsNoTracking()
            .Where(salary => ids.Contains(salary.EmployeeId) && salary.EffectiveFrom <= run.PeriodEnd && (salary.EffectiveTo == null || salary.EffectiveTo >= run.Period))
            .ToListAsync(cancellationToken);
        IReadOnlyDictionary<Guid, ResolvedStructure> structures = await catalog.StructuresAsync(salaries.Select(salary => salary.StructureId), cancellationToken);
        Dictionary<Guid, SalaryComponent> components = (await catalog.ComponentsAsync(cancellationToken)).ToDictionary(component => component.Id);
        IReadOnlyDictionary<Guid, PayrollIdentity> identities = await payrollDetails.GetAsync(ids, reveal: false, cancellationToken);
        IReadOnlyList<StatutoryRuleVersion> rulesInForce = await catalog.RulesInForceAsync(run.PeriodEnd, cancellationToken);

        Dictionary<Guid, decimal> lop = (await leave.GetApprovedLeaveAsync(ids, run.Period, run.PeriodEnd, cancellationToken))
            .Where(day => !day.IsPaid)
            .GroupBy(day => day.EmployeeId)
            .ToDictionary(group => group.Key, group => group.Sum(day => day.IsHalfDay ? 0.5m : 1m));
        if (settings.LopFromAttendance)
        {
            foreach ((Guid employeeId, decimal absent) in await attendance.AbsenceDaysAsync(ids, run.Period, run.PeriodEnd, cancellationToken))
            {
                lop[employeeId] = lop.GetValueOrDefault(employeeId) + absent;
            }
        }

        // A leaver's settlement also pays anything still waiting for them in later months (a claim, a bonus),
        // and what waits in the month's own run when they were held there: it pays that month instead.
        bool settlement = run.Kind == PayrollRunKind.FullAndFinal;
        List<Guid> heldIn = settlement && !run.SalaryExcluded ? await HeldRunsAsync(run.EmployeeId!.Value, run.Period, cancellationToken) : [];
        List<PayrollInput> monthInputs = await dbContext.PayrollInputs
            .Where(input => (input.Period == run.Period || settlement) && ids.Contains(input.EmployeeId)
                && (input.Status == InputStatus.Pending || (input.Status == InputStatus.Included && (input.RunId == run.Id || heldIn.Contains(input.RunId!.Value)))))
            .ToListAsync(cancellationToken);
        HashSet<Guid> insured = await InsuredThisPeriodAsync(ids, run.Period, cancellationToken);
        ILookup<Guid, BenefitCharge> charges = (await benefits.ForPeriodAsync(ids, run.Period, run.PeriodEnd, cancellationToken)).ToLookup(charge => charge.EmployeeId);
        int fy = FinancialYear.Of(run.Period);
        Dictionary<Guid, TaxDeclaration> declarations = await dbContext.TaxDeclarations.AsNoTracking()
            .Where(declaration => ids.Contains(declaration.EmployeeId) && declaration.FinancialYear == fy)
            .ToDictionaryAsync(declaration => declaration.EmployeeId, cancellationToken);
        IReadOnlyDictionary<Guid, YearToDate> ytd = await YearToDateAsync(ids, run.Period, cancellationToken);

        List<PayrollRunItem> previous = await dbContext.PayrollRunItems.Where(item => item.RunId == run.Id).ToListAsync(cancellationToken);
        Dictionary<Guid, string?> holds = previous.Where(item => item.OnHold).ToDictionary(item => item.EmployeeId, item => item.HoldReason);
        dbContext.PayrollRunItems.RemoveRange(previous);

        var items = new List<PayrollRunItem>();
        foreach (EmployeeSummary person in people)
        {
            PayrollIdentity? identity = identities.GetValueOrDefault(person.Id);
            string? state = identity?.ProfessionalTaxStateCode ?? settings.DefaultStateCode;
            List<SalarySegment> segments = [.. salaries
                .Where(salary => salary.EmployeeId == person.Id && structures.ContainsKey(salary.StructureId))
                .Select(salary => new SalarySegment(salary.Id, salary.AnnualCtc, structures[salary.StructureId].Rules, salary.PfEnabled, salary.EffectiveFrom, salary.EffectiveTo))];
            List<InputLine> lines = [.. monthInputs
                .Where(input => input.EmployeeId == person.Id && components.ContainsKey(input.ComponentId))
                .Select(input => new InputLine(ComponentRule.From(components[input.ComponentId]), input.Amount, input.Description))];

            PayResult result = PayCalculator.Calculate(new PayContext(
                person.Id, person.EmployeeCode, person.DisplayName, person.DepartmentId, person.Designation, run.Period, run.PeriodEnd, settings.ProrationBasis,
                person.JoiningDate, person.ExitDate ?? run.LastWorkingDay, segments, lop.GetValueOrDefault(person.Id), lines, [.. charges[person.Id]],
                PayrollCatalog.RulesFor(rulesInForce, state), Age(identity?.DateOfBirth, run.PeriodEnd), state,
                declarations.TryGetValue(person.Id, out TaxDeclaration? declaration) ? DeclarationService.Facts(declaration) : null,
                settings.DefaultRegime, ytd.GetValueOrDefault(person.Id) ?? YearToDate.None,
                identity?.BankAccountNumber is not null, identity?.Pan is not null, identity?.Uan is not null, InputsOnly: settlement,
                AgeInYear: AgeInTaxYear(identity?.DateOfBirth, run.Period), StateInsuranceCovered: insured.Contains(person.Id)));

            var item = PayrollRunItem.For(run.Id, result);
            if (holds.TryGetValue(person.Id, out string? reason))
            {
                item.Hold(reason ?? "Held");
            }

            items.Add(item);
        }

        dbContext.PayrollRunItems.AddRange(items);
        foreach (PayrollInput input in monthInputs.Where(input => input.RunId != run.Id))
        {
            input.IncludeIn(run.Id);
        }

        (int count, decimal gross, decimal deductions, decimal net, decimal employer) = Totals(items);
        run.Calculated(count, gross, deductions, net, employer, items.Count(item => item.Status == ItemStatus.Warning), items.Count(item => item.Status == ItemStatus.Error && !item.OnHold), Now);
        await dbContext.SaveChangesAsync(cancellationToken);
        return await GetAsync(run.Id, cancellationToken);
    }

    public async Task<PagedResult<RunItemRow>> ItemsAsync(Guid runId, RunItemQuery query, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        await RunAsync(runId, tracked: false, cancellationToken);
        var page = new PageRequest { Page = query.Page ?? 1, PageSize = query.PageSize ?? 50 };
        IReadOnlyCollection<Guid>? scope = await employees.InScopeIdsAsync(Permissions.Payroll.RunView, cancellationToken);
        IQueryable<PayrollRunItem> items = dbContext.PayrollRunItems.AsNoTracking().Where(item => item.RunId == runId);
        if (scope is not null)
        {
            items = items.Where(item => scope.Contains(item.EmployeeId));
        }

        if (query.Status is { } status)
        {
            items = items.Where(item => item.Status == status);
        }

        if (query.OnHold is { } held)
        {
            items = items.Where(item => item.OnHold == held);
        }

        if (!string.IsNullOrWhiteSpace(query.Search))
        {
            string term = query.Search.Trim();
            items = items.Where(item => item.EmployeeName.Contains(term) || item.EmployeeCode.Contains(term));
        }

        PagedResult<PayrollRunItem> result = await items.OrderByDescending(item => item.Status).ThenBy(item => item.EmployeeName).ToPagedResultAsync(page, item => item, cancellationToken);
        return PagedResult.From<RunItemRow>(
            [.. result.Items.Select(item =>
            {
                IReadOnlyList<string> issues = item.Issues;
                return new RunItemRow(
                    item.Id, item.EmployeeId, item.EmployeeCode, item.EmployeeName, item.Designation, item.Status, item.PaidDays, item.LopDays, item.Gross,
                    item.Deductions, item.Net, item.OnHold, item.HoldReason, issues.Count, issues.Count > 0 ? issues[0] : null);
            })],
            page,
            result.TotalCount);
    }

    public async Task<RunItemDetail> ItemAsync(Guid runId, Guid itemId, CancellationToken cancellationToken)
    {
        PayrollRunItem item = await dbContext.PayrollRunItems.AsNoTracking().FirstOrDefaultAsync(row => row.Id == itemId && row.RunId == runId, cancellationToken)
            ?? throw new NotFoundException(nameof(PayrollRunItem), itemId);
        return await employees.IsInScopeAsync(item.EmployeeId, Permissions.Payroll.RunView, cancellationToken) ? Detail(item) : throw new NotFoundException(nameof(PayrollRunItem), itemId);
    }

    public async Task<RunItemDetail> HoldAsync(Guid runId, Guid itemId, string? reason, CancellationToken cancellationToken)
    {
        PayrollRun run = await RunAsync(runId, tracked: true, cancellationToken);
        run.EnsureCalculable();
        PayrollRunItem item = await dbContext.PayrollRunItems.FirstOrDefaultAsync(row => row.Id == itemId && row.RunId == runId, cancellationToken)
            ?? throw new NotFoundException(nameof(PayrollRunItem), itemId);
        if (reason is null)
        {
            item.Release();
        }
        else
        {
            item.Hold(reason);
        }

        await dbContext.SaveChangesAsync(cancellationToken);
        List<PayrollRunItem> items = await dbContext.PayrollRunItems.AsNoTracking().Where(row => row.RunId == runId).ToListAsync(cancellationToken);
        (int count, decimal gross, decimal deductions, decimal net, decimal employer) = Totals(items);
        run.Totals(count, gross, deductions, net, employer, items.Count(row => row.Status == ItemStatus.Warning), items.Count(row => row.Status == ItemStatus.Error && !row.OnHold));
        await dbContext.SaveChangesAsync(cancellationToken);
        return Detail(item);
    }

    /// <summary>
    /// Releases someone who was held when the run was finalized and pays them for that month: their payslip is
    /// published, their inputs are settled and the run's totals count them. Refused when another run pays the
    /// month, or when their one-off amounts have moved on since; those are paid as arrears.
    /// </summary>
    public async Task<RunItemDetail> ReleaseAndPayAsync(Guid runId, Guid itemId, CancellationToken cancellationToken)
    {
        PayrollRun run = await RunAsync(runId, tracked: true, cancellationToken);
        if (!run.IsLocked)
        {
            throw new DomainRuleException("RUN_NOT_FINAL", "This run is not finalized yet, so nobody in it has been paid. Release the person in the run instead.");
        }

        PayrollRunItem? item = await dbContext.PayrollRunItems.FirstOrDefaultAsync(row => row.Id == itemId && row.RunId == runId, cancellationToken);
        if (item is null || !await employees.IsInScopeAsync(item.EmployeeId, Permissions.Payroll.RunFinalize, cancellationToken))
        {
            throw new NotFoundException(nameof(PayrollRunItem), itemId);
        }

        if (!item.OnHold)
        {
            throw new DomainRuleException("ITEM_NOT_HELD", $"{item.EmployeeName} is not on hold in this run.");
        }

        if (item.Status == ItemStatus.Error)
        {
            throw new DomainRuleException("ITEM_ERRORS", $"{item.EmployeeName}'s result has errors, so it cannot be paid. Pay {Label(run.Period)} as arrears in the next payroll.");
        }

        if ((await PaidElsewhereAsync(run, item.Id, cancellationToken)).Count > 0)
        {
            throw new DomainRuleException("RUN_ALREADY_PAID", $"Another run pays {item.EmployeeName} for {Label(run.Period)}.");
        }

        List<PayrollInput> inputs = await dbContext.PayrollInputs
            .Where(input => input.RunId == run.Id && input.EmployeeId == item.EmployeeId && input.Status == InputStatus.Included).ToListAsync(cancellationToken);
        if (!InputsMatch(item, inputs, await ComponentsAsync(cancellationToken)))
        {
            throw new DomainRuleException(
                "ITEM_INPUTS_MOVED",
                $"One-off amounts in {item.EmployeeName}'s result have since moved to another payroll. Pay {Label(run.Period)} as arrears in the next payroll.");
        }

        item.Release();
        foreach (PayrollInput input in inputs)
        {
            input.MarkPaid();
        }

        await PublishAsync(run, [item], inputs, late: true, Now, cancellationToken);
        List<PayrollRunItem> others = await dbContext.PayrollRunItems.AsNoTracking().Where(row => row.RunId == run.Id && row.Id != item.Id).ToListAsync(cancellationToken);
        List<PayrollRunItem> all = [.. others, item];
        (int count, decimal gross, decimal deductions, decimal net, decimal employer) = Totals(all);
        run.Totals(count, gross, deductions, net, employer, all.Count(row => row.Status == ItemStatus.Warning), all.Count(row => row.Status == ItemStatus.Error && !row.OnHold));
        await dbContext.SaveChangesAsync(cancellationToken);
        return Detail(item);
    }

    public async Task<SubmitRunOutcome> SubmitAsync(Guid id, CancellationToken cancellationToken)
    {
        PayrollRun run = await RunAsync(id, tracked: true, cancellationToken);
        run.Submit();
        await EnsureNobodyPaidTwiceAsync(run, cancellationToken);
        List<PayrollRunItem> calculated = await dbContext.PayrollRunItems.AsNoTracking().Where(item => item.RunId == run.Id).ToListAsync(cancellationToken);
        List<string> changed = await ChangedSinceCalculationAsync(run, calculated, cancellationToken);
        if (changed.Count > 0)
        {
            throw new DomainRuleException(
                "RUN_OUT_OF_DATE",
                $"One-off amounts for {string.Join(", ", changed.Take(5))}{(changed.Count > 5 ? $" and {changed.Count - 5} more" : string.Empty)} changed after this run was calculated. Calculate it again before sending it for approval.");
        }

        PayrollRun? previous = await dbContext.PayrollRuns.AsNoTracking()
            .Where(other => other.Period < run.Period && (other.Status == RunStatus.Finalized || other.Status == RunStatus.Paid))
            .OrderByDescending(other => other.Period)
            .FirstOrDefaultAsync(cancellationToken);
        decimal variance = previous is { Net: > 0 } ? Math.Round((run.Net - previous.Net) * 100 / previous.Net, 1) : 0;

        await workflow.WithdrawAsync(SubjectType, run.Id, cancellationToken);
        await dbContext.SaveChangesAsync(cancellationToken);
        WorkflowStartResult started = await workflow.StartAsync(
            new WorkflowStartRequest
            {
                SubjectType = SubjectType,
                SubjectId = run.Id,
                Title = $"Payroll for {Label(run.Period)}: {run.EmployeeCount} people, net {run.Net.ToString("N0", CultureInfo.InvariantCulture)} {run.Currency}",
                RequesterEmployeeId = currentUser.EmployeeId,
                Link = $"/payroll/runs/{run.Id}",
                Fields = new Dictionary<string, string>
                {
                    ["netPay"] = run.Net.ToString(CultureInfo.InvariantCulture),
                    ["employees"] = run.EmployeeCount.ToString(CultureInfo.InvariantCulture),
                    ["variancePercent"] = variance.ToString(CultureInfo.InvariantCulture),
                },
            },
            cancellationToken);

        if (started.Outcome == WorkflowStartOutcome.Pending)
        {
            run.AwaitApproval(started.InstanceId!.Value);
        }
        else
        {
            run.Approve(Now);
        }

        await dbContext.SaveChangesAsync(cancellationToken);
        return new SubmitRunOutcome(run.Status, started.InstanceId);
    }

    /// <summary>The approval workflow's outcome: approved, or back for rework.</summary>
    public async Task ApplyDecisionAsync(Guid runId, bool approved, CancellationToken cancellationToken)
    {
        PayrollRun? run = await dbContext.PayrollRuns.FirstOrDefaultAsync(row => row.Id == runId, cancellationToken);
        if (run?.Status != RunStatus.PendingApproval)
        {
            return;
        }

        if (approved)
        {
            run.Approve(Now);
        }
        else
        {
            run.ReturnForRework();
        }

        await dbContext.SaveChangesAsync(cancellationToken);
    }

    /// <summary>
    /// Finalizes an approved run: payslips are published to everyone paid, their inputs settled, and the
    /// numbers are fixed for good. A held person's inputs wait with the run until they are released and paid.
    /// </summary>
    public async Task<RunDetail> FinalizeAsync(Guid id, CancellationToken cancellationToken)
    {
        PayrollRun run = await RunAsync(id, tracked: true, cancellationToken);
        run.Finalize(currentUser.EmployeeId, Now);
        await EnsureNobodyPaidTwiceAsync(run, cancellationToken);

        List<PayrollRunItem> items = await dbContext.PayrollRunItems.AsNoTracking().Where(item => item.RunId == run.Id).ToListAsync(cancellationToken);
        List<PayrollRunItem> paid = [.. items.Where(item => item.IsPayable)];
        HashSet<Guid> paidIds = [.. paid.Select(item => item.EmployeeId)];

        // Whoever a settlement pays for this month will not be released here, so their inputs move on to it.
        HashSet<Guid> settled = run.Kind != PayrollRunKind.Regular ? [] : [.. await dbContext.PayrollRuns.AsNoTracking()
            .Where(other => other.Kind == PayrollRunKind.FullAndFinal && other.Period == run.Period && other.Status != RunStatus.Cancelled && !other.SalaryExcluded && other.EmployeeId != null)
            .Select(other => other.EmployeeId!.Value)
            .ToListAsync(cancellationToken)];
        HashSet<Guid> held = [.. items.Where(item => item.OnHold && item.Status != ItemStatus.Error && !settled.Contains(item.EmployeeId)).Select(item => item.EmployeeId)];
        List<PayrollInput> included = await dbContext.PayrollInputs.Where(input => input.RunId == run.Id && input.Status == InputStatus.Included).ToListAsync(cancellationToken);
        foreach (PayrollInput input in included)
        {
            if (paidIds.Contains(input.EmployeeId))
            {
                input.MarkPaid();
            }
            else if (!held.Contains(input.EmployeeId))
            {
                input.Defer(run.Period.AddMonths(1));
            }
        }

        await DeferLateInputsAsync(run, items, cancellationToken);
        await PublishAsync(run, paid, included, late: false, Now, cancellationToken);
        await dbContext.SaveChangesAsync(cancellationToken);
        return await GetAsync(run.Id, cancellationToken);
    }

    /// <summary>
    /// Publishes the payslips of the people paid, tells them, and tells the modules whose inputs were paid.
    /// The caller saves, so it all happens together with the change that pays them.
    /// </summary>
    private async Task PublishAsync(PayrollRun run, List<PayrollRunItem> paid, List<PayrollInput> inputs, bool late, DateTime now, CancellationToken cancellationToken)
    {
        HashSet<Guid> paidIds = [.. paid.Select(item => item.EmployeeId)];
        PayrollSettings settings = await catalog.SettingsAsync(cancellationToken);
        IReadOnlyDictionary<Guid, PayrollIdentity> identities = await payrollDetails.GetAsync(paidIds, reveal: false, cancellationToken);
        Dictionary<Guid, EmployeeSummary> people = (await employees.GetManyAsync(paidIds, cancellationToken)).ToDictionary(person => person.Id);
        IReadOnlyDictionary<Guid, string> departments = await organization.GetNamesAsync(OrgUnitKind.Department, paid.Select(item => item.DepartmentId).OfType<Guid>(), cancellationToken);
        IReadOnlyList<CompanyInfo> companies = await organization.CompaniesAsync(cancellationToken);
        IReadOnlyDictionary<Guid, YearToDate> ytd = await YearToDateAsync(paidIds, run.Period, cancellationToken);
        Dictionary<Guid, (decimal Gross, decimal Deductions, decimal Net)> ytdTotals = await YearToDateTotalsAsync(paidIds, run.Period, cancellationToken);

        foreach (PayrollRunItem item in paid)
        {
            PayslipDocument document = PayslipDocuments.Build(
                run, item, Employer.For(settings, companies, people.GetValueOrDefault(item.EmployeeId)?.CompanyId), identities.GetValueOrDefault(item.EmployeeId), people.GetValueOrDefault(item.EmployeeId),
                item.DepartmentId is { } department ? departments.GetValueOrDefault(department) : null,
                ytd.GetValueOrDefault(item.EmployeeId) ?? YearToDate.None, ytdTotals.GetValueOrDefault(item.EmployeeId));
            dbContext.Payslips.Add(Payslip.Publish(run, item, JsonSerializer.Serialize(document, PayslipDocuments.Json), now));
        }

        publisher.Publish(new PayrollRunFinalizedIntegrationEvent(
            run.Id, run.Period, paid.Count, late ? paid.Sum(item => item.Net) : run.Net,
            [.. inputs.Where(input => input.Status == InputStatus.Paid && input.SourceId is not null && input.Source is not (InputService.ManualSource or InputService.TimesheetSource or FinalSettlementPayroll.Source))
                .Select(input => new PaidInput(input.Source, input.SourceId!.Value, input.EmployeeId, input.Amount))],
            run.Kind,
            run.SourceId,
            late));

        string period = Label(run.Period);
        foreach (PayrollRunItem item in paid)
        {
            await notifier.NotifyAsync(
                new NotificationRequest(
                    NotificationTemplates.PayslipPublished,
                    [new NotificationRecipient(item.EmployeeId)],
                    new Dictionary<string, string> { ["period"] = period, ["netPay"] = $"{item.Net.ToString("N0", CultureInfo.InvariantCulture)} {run.Currency}" },
                    "/me/payslips"),
                cancellationToken);
        }
    }

    public async Task<RunItem> MarkPaidAsync(Guid id, PaidBody body, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(body);
        PayrollRun run = await RunAsync(id, tracked: true, cancellationToken);
        run.MarkPaid(body.PaidOn.ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc), body.Reference);
        publisher.Publish(new PayrollRunPaidIntegrationEvent(run.Id, run.Kind, run.SourceId, body.PaidOn, run.PaymentReference));
        await dbContext.SaveChangesAsync(cancellationToken);
        return Item(run);
    }

    public async Task<RunItem> CancelAsync(Guid id, CancellationToken cancellationToken)
    {
        PayrollRun run = await RunAsync(id, tracked: true, cancellationToken);
        run.Cancel();
        await workflow.WithdrawAsync(SubjectType, run.Id, cancellationToken);
        foreach (PayrollInput input in await dbContext.PayrollInputs.Where(row => row.RunId == run.Id && row.Status == InputStatus.Included).ToListAsync(cancellationToken))
        {
            // A settlement's own lines go with its run; anything else waits for the next payroll.
            if (input.Source == FinalSettlementPayroll.Source)
            {
                input.Cancel();
            }
            else
            {
                input.Release();
                await ReturnAsync(input, cancellationToken);
            }
        }

        await dbContext.SaveChangesAsync(cancellationToken);
        return Item(run);
    }

    /// <summary>
    /// An input a cancelled run gave back, when its month is already finalized: to the run that holds the
    /// person, if one does, else to the next month still open. Left where it was, nothing would ever pay it.
    /// </summary>
    private async Task ReturnAsync(PayrollInput input, CancellationToken cancellationToken)
    {
        List<Guid> heldIn = await HeldRunsAsync(input.EmployeeId, input.Period, cancellationToken);
        if (heldIn.Count > 0)
        {
            input.IncludeIn(heldIn[0]);
            return;
        }

        DateOnly month = input.Period;
        for (int i = 0; i < 12 && await dbContext.PayrollRuns.AnyAsync(
            run => run.Kind == PayrollRunKind.Regular && run.Period == month && (run.Status == RunStatus.Finalized || run.Status == RunStatus.Paid), cancellationToken); i++)
        {
            month = month.AddMonths(1);
        }

        if (month != input.Period)
        {
            input.Defer(month);
        }
    }

    // ----- Internals ----------------------------------------------------------------------------

    internal static string Label(DateOnly period) => period.ToString("MMMM yyyy", CultureInfo.InvariantCulture);

    private async Task<PayrollRun> RunAsync(Guid id, bool tracked, CancellationToken cancellationToken)
    {
        IQueryable<PayrollRun> runs = tracked ? dbContext.PayrollRuns : dbContext.PayrollRuns.AsNoTracking();
        return await runs.FirstOrDefaultAsync(run => run.Id == id, cancellationToken) ?? throw new NotFoundException(nameof(PayrollRun), id);
    }

    /// <summary>
    /// Refuses a month's run that would pay someone whose salary for the month another run already pays: a
    /// leaver whose settlement was approved after this run was calculated, or someone in another company's run.
    /// </summary>
    private async Task EnsureNobodyPaidTwiceAsync(PayrollRun run, CancellationToken cancellationToken)
    {
        List<string> twice = await PaidElsewhereAsync(run, null, cancellationToken);
        if (twice.Count > 0)
        {
            throw new DomainRuleException(
                "RUN_ALREADY_PAID",
                $"Another run pays {string.Join(", ", twice)} for {Label(run.Period)}. Calculate this run again (cancel it first if it is already approved).");
        }
    }

    /// <summary>
    /// Up to five of the people this run pays - or the one held person asked about - whose salary for the
    /// month another run already pays.
    /// </summary>
    private async Task<List<string>> PaidElsewhereAsync(PayrollRun run, Guid? itemId, CancellationToken cancellationToken)
    {
        if (run.Kind != PayrollRunKind.Regular)
        {
            return [];
        }

        IQueryable<PayrollRun> others = dbContext.PayrollRuns.Where(other => other.Id != run.Id && other.Period == run.Period && other.Status != RunStatus.Cancelled);
        IQueryable<Guid?> settled = others.Where(other => other.Kind == PayrollRunKind.FullAndFinal && !other.SalaryExcluded).Select(other => other.EmployeeId);
        IQueryable<Guid> finalized = others
            .Where(other => other.Kind == PayrollRunKind.Regular && (other.Status == RunStatus.Finalized || other.Status == RunStatus.Paid)).Select(other => other.Id);
        IQueryable<Guid> paid = dbContext.PayrollRunItems
            .Where(item => finalized.Contains(item.RunId) && !item.OnHold && item.Status != ItemStatus.Error).Select(item => item.EmployeeId);
        return await dbContext.PayrollRunItems
            .Where(item => item.RunId == run.Id && (itemId == null ? !item.OnHold && item.Status != ItemStatus.Error : item.Id == itemId) && (settled.Contains(item.EmployeeId) || paid.Contains(item.EmployeeId)))
            .OrderBy(item => item.EmployeeName)
            .Select(item => item.EmployeeName)
            .Take(5)
            .ToListAsync(cancellationToken);
    }

    /// <summary>The finalized monthly runs of a month in which this person is on hold and could still be released.</summary>
    private async Task<List<Guid>> HeldRunsAsync(Guid employeeId, DateOnly period, CancellationToken cancellationToken)
        => await (
                from item in dbContext.PayrollRunItems
                join run in dbContext.PayrollRuns on item.RunId equals run.Id
                where item.EmployeeId == employeeId && item.OnHold && item.Status != ItemStatus.Error
                    && run.Kind == PayrollRunKind.Regular && run.Period == period && (run.Status == RunStatus.Finalized || run.Status == RunStatus.Paid)
                select run.Id)
            .ToListAsync(cancellationToken);

    /// <summary>Who already paid ESI in a finalized month of the contribution period <paramref name="period"/> is in.</summary>
    private async Task<HashSet<Guid>> InsuredThisPeriodAsync(List<Guid> ids, DateOnly period, CancellationToken cancellationToken)
    {
        DateOnly start = StateInsurancePeriod.Start(period);
        if (start == period)
        {
            return [];
        }

        string line = $"\"Code\":\"{StatutoryKeys.StateInsuranceEmployee}\"";
        return [.. await (
                from item in dbContext.PayrollRunItems
                join run in dbContext.PayrollRuns on item.RunId equals run.Id
                where ids.Contains(item.EmployeeId) && run.Period >= start && run.Period < period
                    && (run.Status == RunStatus.Finalized || run.Status == RunStatus.Paid) && item.LinesJson.Contains(line)
                select item.EmployeeId)
            .Distinct()
            .ToListAsync(cancellationToken)];
    }

    private async Task<Dictionary<Guid, SalaryComponent>> ComponentsAsync(CancellationToken cancellationToken)
        => (await catalog.ComponentsAsync(cancellationToken)).ToDictionary(component => component.Id);

    /// <summary>Whose one-off amounts were changed or cancelled since the run was calculated.</summary>
    private async Task<List<string>> ChangedSinceCalculationAsync(PayrollRun run, List<PayrollRunItem> items, CancellationToken cancellationToken)
    {
        Dictionary<Guid, SalaryComponent> components = await ComponentsAsync(cancellationToken);
        ILookup<Guid, PayrollInput> included = (await dbContext.PayrollInputs.AsNoTracking()
            .Where(input => input.RunId == run.Id && input.Status == InputStatus.Included).ToListAsync(cancellationToken)).ToLookup(input => input.EmployeeId);
        return [.. items.Where(item => item.Status != ItemStatus.Error && !InputsMatch(item, included[item.EmployeeId], components)).Select(item => item.EmployeeName).Order(StringComparer.CurrentCulture)];
    }

    /// <summary>Whether a result still pays exactly the one-off amounts attached to its run.</summary>
    internal static bool InputsMatch(PayrollRunItem item, IEnumerable<PayrollInput> inputs, IReadOnlyDictionary<Guid, SalaryComponent> components)
    {
        HashSet<string> codes = components.Values.Where(component => component.CalculationType == CalculationType.Input).Select(component => component.Code).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var paid = item.Lines.Where(line => codes.Contains(line.Code) && line.Amount != 0)
            .GroupBy(line => line.Code, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(group => group.Key, group => group.Sum(line => line.Amount), StringComparer.OrdinalIgnoreCase);
        var due = inputs.Where(input => components.ContainsKey(input.ComponentId))
            .GroupBy(input => components[input.ComponentId].Code, StringComparer.OrdinalIgnoreCase)
            .Select(group => (Code: group.Key, Amount: Money.Rupees(group.Sum(input => input.Amount))))
            .Where(line => line.Amount != 0)
            .ToList();
        return paid.Count == due.Count && due.TrueForAll(line => paid.GetValueOrDefault(line.Code) == line.Amount);
    }

    /// <summary>
    /// Inputs that arrived after the run was calculated: the month is closed now, so they wait for the next
    /// one instead of never being paid.
    /// </summary>
    private async Task DeferLateInputsAsync(PayrollRun run, List<PayrollRunItem> items, CancellationToken cancellationToken)
    {
        if (run.Kind != PayrollRunKind.Regular)
        {
            return;
        }

        List<Guid> inRun = [.. items.Select(item => item.EmployeeId)];
        List<PayrollInput> late = await dbContext.PayrollInputs
            .Where(input => input.Period == run.Period && input.Status == InputStatus.Pending && (run.CompanyId == null || inRun.Contains(input.EmployeeId)))
            .ToListAsync(cancellationToken);
        foreach (PayrollInput input in late)
        {
            input.Defer(run.Period.AddMonths(1));
        }
    }

    /// <summary>
    /// Everyone with a salary during the month, employed during it, within the caller's reach and the
    /// run's company - less anyone whose full and final run pays that month. A full and final run
    /// pays its leaver alone.
    /// </summary>
    private async Task<List<EmployeeSummary>> PeopleAsync(PayrollRun run, CancellationToken cancellationToken)
    {
        if (run.Kind == PayrollRunKind.FullAndFinal)
        {
            return [.. await employees.GetManyAsync([run.EmployeeId!.Value], cancellationToken)];
        }

        HashSet<Guid> settled = [.. await dbContext.PayrollRuns.AsNoTracking()
            .Where(other => other.Kind == PayrollRunKind.FullAndFinal && other.Period == run.Period && other.Status != RunStatus.Cancelled && other.EmployeeId != null)
            .Select(other => other.EmployeeId!.Value)
            .ToListAsync(cancellationToken)];
        List<Guid> withSalary = await dbContext.EmployeeSalaries.AsNoTracking()
            .Where(salary => salary.EffectiveFrom <= run.PeriodEnd && (salary.EffectiveTo == null || salary.EffectiveTo >= run.Period))
            .Select(salary => salary.EmployeeId)
            .Distinct()
            .ToListAsync(cancellationToken);
        IReadOnlyCollection<Guid>? scope = await employees.InScopeIdsAsync(Permissions.Payroll.RunProcess, cancellationToken);
        return [.. (await employees.GetManyAsync(withSalary.Where(id => (scope is null || scope.Contains(id)) && !settled.Contains(id)), cancellationToken))
            .Where(person => (person.JoiningDate is null || person.JoiningDate <= run.PeriodEnd) && (person.ExitDate is null || person.ExitDate >= run.Period))
            .Where(person => run.CompanyId is null || person.CompanyId == run.CompanyId)
            .OrderBy(person => person.DisplayName, StringComparer.CurrentCulture)];
    }

    private async Task<IReadOnlyList<ReadinessCheck>> ReadinessAsync(PayrollRun run, List<PayrollRunItem> items, CancellationToken cancellationToken)
    {
        var checks = new List<ReadinessCheck>();
        IReadOnlyCollection<Guid>? scope = await employees.InScopeIdsAsync(Permissions.Payroll.RunProcess, cancellationToken);
        List<Guid> active = [.. (await employees.ListActiveIdsAsync(null, null, cancellationToken)).Where(id => scope is null || scope.Contains(id))];
        HashSet<Guid> withSalary = [.. await dbContext.EmployeeSalaries.AsNoTracking()
            .Where(salary => active.Contains(salary.EmployeeId) && salary.EffectiveFrom <= run.PeriodEnd && (salary.EffectiveTo == null || salary.EffectiveTo >= run.Period))
            .Select(salary => salary.EmployeeId)
            .ToListAsync(cancellationToken)];
        int without = active.Count(id => !withSalary.Contains(id));
        if (without > 0)
        {
            checks.Add(new ReadinessCheck("NO_SALARY", "Warning", $"{without} active employee(s) have no salary for this month and will not be paid.", without));
        }

        int pending = await dbContext.PayrollInputs.CountAsync(input => input.Period == run.Period && input.Status == InputStatus.Pending, cancellationToken);
        if (pending > 0 && run.Status == RunStatus.Calculated)
        {
            checks.Add(new ReadinessCheck("PENDING_INPUTS", "Warning", $"{pending} input(s) were added after the last calculation; recalculate to include them.", pending));
        }

        int changed = run.Status == RunStatus.Calculated ? (await ChangedSinceCalculationAsync(run, items, cancellationToken)).Count : 0;
        if (changed > 0)
        {
            checks.Add(new ReadinessCheck("CHANGED_INPUTS", "Warning", $"One-off amounts for {changed} employee(s) changed after the last calculation; recalculate before sending the run for approval.", changed));
        }

        int open = await dbContext.PayrollRuns.CountAsync(other => other.Period < run.Period && other.Status != RunStatus.Cancelled && other.Status != RunStatus.Finalized && other.Status != RunStatus.Paid, cancellationToken);
        if (open > 0)
        {
            checks.Add(new ReadinessCheck("OPEN_PREVIOUS", "Warning", "An earlier month's payroll is not finalized; year-to-date tax will not include it.", open));
        }

        int fy = FinancialYear.Of(run.Period);
        int declarations = await dbContext.TaxDeclarations.CountAsync(declaration => declaration.FinancialYear == fy && declaration.Status == DeclarationStatus.Submitted, cancellationToken);
        if (declarations > 0)
        {
            checks.Add(new ReadinessCheck("DECLARATIONS", "Info", $"{declarations} tax declaration(s) are waiting for verification; TDS uses the declared amounts until then.", declarations));
        }

        if (run.Status == RunStatus.Draft)
        {
            checks.Add(new ReadinessCheck("NOT_CALCULATED", "Info", "Lock attendance and leave for the month, enter variable inputs, then calculate.", 0));
        }

        return checks;
    }

    /// <summary>Year-to-date tax figures from this financial year's finalized payroll, before <paramref name="period"/>.</summary>
    private async Task<IReadOnlyDictionary<Guid, YearToDate>> YearToDateAsync(IEnumerable<Guid> employeeIds, DateOnly period, CancellationToken cancellationToken)
    {
        List<PayrollRunItem> items = await PaidItemsBeforeAsync(employeeIds, period, cancellationToken);
        return items.GroupBy(item => item.EmployeeId).ToDictionary(group => group.Key, group =>
        {
            List<PayLine> lines = [.. group.SelectMany(item => item.Lines)];
            decimal Line(string code) => lines.Where(line => line.Code == code).Sum(line => line.Amount);
            return new YearToDate(
                group.Sum(item => item.TaxableEarnings), Line(StatutoryKeys.IncomeTax), Line(StatutoryKeys.ProfessionalTax), Line(StatutoryKeys.ProvidentFundEmployee),
                Line("BASIC"), Line("HRA"), group.Count());
        });
    }

    private async Task<Dictionary<Guid, (decimal Gross, decimal Deductions, decimal Net)>> YearToDateTotalsAsync(IEnumerable<Guid> employeeIds, DateOnly period, CancellationToken cancellationToken)
        => (await PaidItemsBeforeAsync(employeeIds, period, cancellationToken))
            .GroupBy(item => item.EmployeeId)
            .ToDictionary(group => group.Key, group => (group.Sum(item => item.Gross), group.Sum(item => item.Deductions), group.Sum(item => item.Net)));

    private async Task<List<PayrollRunItem>> PaidItemsBeforeAsync(IEnumerable<Guid> employeeIds, DateOnly period, CancellationToken cancellationToken)
    {
        List<Guid> ids = [.. employeeIds.Distinct()];
        DateOnly start = FinancialYear.Start(FinancialYear.Of(period));
        return await dbContext.Payslips.AsNoTracking()
            .Where(payslip => ids.Contains(payslip.EmployeeId) && payslip.Period >= start && payslip.Period < period)
            .Join(dbContext.PayrollRunItems.AsNoTracking(), payslip => payslip.RunItemId, item => item.Id, (payslip, item) => item)
            .ToListAsync(cancellationToken);
    }

    private static (int Count, decimal Gross, decimal Deductions, decimal Net, decimal Employer) Totals(IEnumerable<PayrollRunItem> items)
    {
        List<PayrollRunItem> payable = [.. items.Where(item => item.IsPayable)];
        return (payable.Count, payable.Sum(item => item.Gross + item.Reimbursements), payable.Sum(item => item.Deductions), payable.Sum(item => item.Net),
            payable.Sum(item => item.Gross + item.Reimbursements + item.EmployerContributions));
    }

    private static int? Age(DateOnly? birth, DateOnly on)
        => birth is { } born ? on.Year - born.Year - (on < born.AddYears(on.Year - born.Year) ? 1 : 0) : null;

    /// <summary>
    /// The age someone reaches by the end of the financial year. A birthday on 1 April counts for the year
    /// just ended: an age is reached the day before the birthday.
    /// </summary>
    internal static int? AgeInTaxYear(DateOnly? birth, DateOnly on) => Age(birth, FinancialYear.Start(FinancialYear.Of(on) + 1));

    internal static RunItem Item(PayrollRun run) => new(
        run.Id, run.Period, run.PeriodEnd, Label(run.Period), run.PayDate, run.CompanyId, run.Status, run.Currency, run.EmployeeCount, run.Gross,
        run.Deductions, run.Net, run.EmployerCost, run.Warnings, run.Errors, run.CalculatedDate, run.ApprovedDate, run.FinalizedDate, run.PaidDate,
        run.PaymentReference, run.Notes, run.WorkflowInstanceId, run.Kind, run.EmployeeId);

    private static RunItemDetail Detail(PayrollRunItem item) => new(
        item.Id, item.RunId, item.EmployeeId, item.EmployeeCode, item.EmployeeName, item.Designation, item.Status, item.PeriodDays, item.PaidDays, item.LopDays,
        item.AnnualCtc, item.Gross, item.Reimbursements, item.Deductions, item.Net, item.EmployerContributions, item.Lines, item.Rules, item.Tax,
        item.ProvidentFund, item.Issues, item.StateCode, item.OnHold, item.HoldReason);
}
