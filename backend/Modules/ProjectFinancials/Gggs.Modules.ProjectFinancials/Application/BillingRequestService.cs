using System.Globalization;
using System.Net.Mail;
using System.Text;
using Gggs.BuildingBlocks.Application;
using Gggs.BuildingBlocks.Domain.Exceptions;
using Gggs.BuildingBlocks.Installation;
using Gggs.BuildingBlocks.Security;
using Gggs.Data;
using Gggs.Modules.Client.Contracts;
using Gggs.Modules.Contract.Contracts;
using Gggs.Modules.Employee.Contracts;
using Gggs.Modules.Identity.Contracts;
using Gggs.Modules.Notification.Contracts;
using Gggs.Modules.Organization.Contracts;
using Gggs.Modules.Project.Contracts;
using Gggs.Modules.ProjectFinancials.Domain;
using Gggs.Modules.ProjectFinancials.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace Gggs.Modules.ProjectFinancials.Application;

/// <summary>
/// Billing from the project plan: the project manager raises a billing milestone (fixed price) or period (time and
/// material, from the hours the project manager enters), the billing approver approves it, accounts invoice exactly what was
/// approved and email the invoice to the customer.
/// </summary>
internal sealed class BillingRequestService(
    AppDbContext dbContext,
    FinanceService finance,
    IProjectDirectory projects,
    IProjectPermissions projectPermissions,
    IContractDirectory contracts,
    IClientDirectory clients,
    ICustomerBilling customerBilling,
    IOrgStructure orgStructure,
    IEmployeeDirectory employees,
    IUserAccounts accounts,
    INotifier notifier,
    ICurrentUser currentUser,
    IOrganisationClock clock,
    BillingFileService files)
{
    private sealed record ProjectContext(ProjectFinancialFacts Fact, FinanceInput Input, ProjectFinanceProfile? Profile, decimal? Contract);

    // ----- The project manager's side ------------------------------------------------------------

    /// <summary>Billing milestones and periods on the projects the caller raises billing for, or on one project.</summary>
    public async Task<BillingTriggerList> TriggersAsync(Guid? projectId, CancellationToken cancellationToken)
    {
        DateOnly today = await clock.TodayAsync(cancellationToken);
        IReadOnlyCollection<Guid>? ids;
        if (projectId is { } one)
        {
            await EnsureAnyAsync(one, cancellationToken, Permissions.Project.BillingRaise, Permissions.Project.FinancialsView, Permissions.Project.MilestoneView);
            ids = [one];
        }
        else
        {
            ids = await projectPermissions.VisibleIdsAsync(Permissions.Project.BillingRaise, cancellationToken);
            if (ids is { Count: 0 })
            {
                return new BillingTriggerList([], today);
            }
        }

        List<ProjectFinancialFacts> facts = [.. (await projects.FinancialFactsAsync(ids, cancellationToken))
            .Where(fact => fact.Status != "Cancelled" && BillingRules.IsRaised(fact.BillingType))];
        if (facts.Count == 0)
        {
            return new BillingTriggerList([], today);
        }

        List<Guid> projectIds = [.. facts.Select(fact => fact.Id)];
        List<BillingRequest> requests = await dbContext.BillingRequests.AsNoTracking()
            .Where(row => projectIds.Contains(row.ProjectId) && row.Status != BillingRequestStatus.Rejected).ToListAsync(cancellationToken);
        Dictionary<Guid, ProjectInvoice> invoicesByMilestone = await InvoicesByMilestoneAsync(projectIds, cancellationToken);
        IReadOnlyDictionary<Guid, ClientSummary> customers = await clients.GetManyAsync(facts.Select(fact => fact.ClientId).OfType<Guid>().Distinct(), cancellationToken);

        List<BillingTriggerItem> items = [];
        foreach (ProjectFinancialFacts fact in facts)
        {
            ProjectContext context = await ContextAsync(fact, today, BillingRules.IsTimeBased(fact.BillingType), cancellationToken);
            bool canRaise = await projectPermissions.CanAsync(fact.Id, Permissions.Project.BillingRaise, cancellationToken);

            // Someone who only sees the plan sees where billing stands, not the money.
            bool seesMoney = canRaise
                || await projectPermissions.CanAsync(fact.Id, Permissions.Project.FinancialsView, cancellationToken)
                || await projectPermissions.CanAsync(fact.Id, Permissions.Project.BillingApprove, cancellationToken);
            string? customer = fact.ClientId is { } client ? customers.GetValueOrDefault(client)?.Name : null;
            foreach (MilestoneFact milestone in Billable(fact))
            {
                BillingRequest? request = requests.Where(row => row.MilestoneId == milestone.Id).MaxBy(row => row.RaisedOn);
                ProjectInvoice? invoice = InvoiceFor(milestone.Id, request, invoicesByMilestone);
                BillingTriggerItem item = Trigger(context, milestone, request, invoice, customer, today, canRaise);
                items.Add(seesMoney ? item : item with { Amount = null, AmountEstimated = false });
            }
        }

        return new BillingTriggerList([.. items.OrderBy(item => Order(item.State)).ThenByDescending(item => item.DaysLate).ThenBy(item => item.DueDate)], today);
    }

    /// <summary>The raise screen for one billing milestone or period: its amount, or everyone's approved hours by role.</summary>
    public async Task<BillingDraft> DraftAsync(Guid projectId, Guid milestoneId, CancellationToken cancellationToken)
    {
        await EnsureAnyAsync(projectId, cancellationToken, Permissions.Project.BillingRaise, Permissions.Project.FinancialsView, Permissions.Project.BillingApprove);
        DateOnly today = await clock.TodayAsync(cancellationToken);
        ProjectFinancialFacts fact = await FactAsync(projectId, cancellationToken);
        MilestoneFact milestone = MilestoneOf(fact, milestoneId);
        ProjectContext context = await ContextAsync(fact, today, true, cancellationToken);
        (DateOnly from, DateOnly to) = BillingRules.PeriodOf(fact.Milestones, milestone, fact.StartDate);
        bool timeBased = BillingRules.IsTimeBased(fact.BillingType);
        bool ready = BillingRules.IsReady(fact.BillingType, milestone, to, today);

        BillingRequest? request = await dbContext.BillingRequests.AsNoTracking()
            .Where(row => row.MilestoneId == milestoneId && row.Status != BillingRequestStatus.Rejected).OrderByDescending(row => row.RaisedOn).FirstOrDefaultAsync(cancellationToken);
        Dictionary<Guid, ProjectInvoice> invoices = await InvoicesByMilestoneAsync([projectId], cancellationToken);
        ProjectInvoice? invoice = InvoiceFor(milestoneId, request, invoices);
        bool canRaise = await projectPermissions.CanAsync(projectId, Permissions.Project.BillingRaise, cancellationToken);
        string? customer = fact.ClientId is { } client ? (await clients.GetAsync(client, cancellationToken))?.Name : null;
        BillingTriggerItem trigger = Trigger(context, milestone, request, invoice, customer, today, canRaise);

        List<string> warnings = [];
        List<DraftRole> roles = [];
        decimal amount;
        decimal hours = 0;
        decimal? milestoneAmount = context.Input.MilestoneAmounts.TryGetValue(milestoneId, out decimal value) ? value : null;
        if (timeBased)
        {
            IReadOnlyList<PeriodPerson> people = BillingRules.People(context.Input, from, to);
            IReadOnlyDictionary<Guid, string> names = await NamesAsync(people.Select(person => (Guid?)person.EmployeeId), cancellationToken);
            Dictionary<Guid, BillingRequestLine> raisedLines = request is null ? [] : request.Lines.Where(line => line.EmployeeId is not null).GroupBy(line => line.EmployeeId!.Value).ToDictionary(group => group.Key, group => group.First());
            HashSet<Guid> leftOut = request is { Status: BillingRequestStatus.Returned }
                ? [.. people.Select(person => person.EmployeeId).Where(employee => !raisedLines.ContainsKey(employee))]
                : [];
            IReadOnlyDictionary<Guid, decimal> bank = await BankAsync(projectId, request?.Id, cancellationToken);
            roles = [.. people.GroupBy(person => person.Role).OrderBy(group => group.Key, StringComparer.CurrentCulture).Select(group =>
            {
                List<DraftPerson> rows = [.. group.OrderBy(person => names.GetValueOrDefault(person.EmployeeId), StringComparer.CurrentCulture).Select(person =>
                {
                    BillingRequestLine? raised = raisedLines.GetValueOrDefault(person.EmployeeId);
                    decimal? units = person.Unit is null ? null : raised?.Quantity ?? (person.Rate is null ? 0 : 1);
                    decimal quantity = person.Unit is null ? raised?.Quantity ?? 0 : units ?? 0;
                    return new DraftPerson(
                        person.EmployeeId, names.GetValueOrDefault(person.EmployeeId) ?? "Unknown", person.AllocationPercent, person.OnFrom, person.OnTo, person.Rate,
                        person.Unit is null ? quantity : 0, Math.Round(quantity * (person.Rate ?? 0), 2), leftOut.Contains(person.EmployeeId),
                        person.Unit, bank.GetValueOrDefault(person.EmployeeId), raised?.CustomerHours, raised?.BilledHours, raised?.AddedHours, units);
                })];
                List<decimal> rates = [.. rows.Select(row => row.Rate).OfType<decimal>().Distinct()];
                List<DraftPerson> billed = [.. rows.Where(row => !row.LeftOut)];
                return new DraftRole(group.Key, rates.Count == 1 ? rates[0] : null, billed.Sum(row => row.Hours), billed.Sum(row => row.Amount), rows);
            })];
            amount = roles.Sum(role => role.Amount);
            hours = roles.Sum(role => role.Hours);
            warnings.AddRange(TimeWarnings(people, names));
        }
        else
        {
            amount = milestoneAmount ?? 0;
            if (milestoneAmount is null)
            {
                warnings.Add("This milestone has no billing amount. Set it on the project's Financials tab first.");
            }

            if (milestone.Status != "Achieved")
            {
                warnings.Add("The milestone is not marked as achieved yet. Mark it achieved in Phases & milestones when it is delivered.");
            }
            else if (milestone.RequiresAcceptance && milestone.AcceptedOn is null)
            {
                warnings.Add("The customer's acceptance is not recorded yet. Use Customer accepted in Phases & milestones.");
            }
        }

        decimal invoiced = await InvoicedSoFarAsync(projectId, cancellationToken);
        BillingRequestItem? requestItem = request is null ? null : (await ItemsAsync([request], false, cancellationToken))[0];

        List<DraftReference> references = [];
        if (fact.ContractId is { } contractId && (await contracts.GetManyAsync([contractId], cancellationToken)).GetValueOrDefault(contractId) is { } contract)
        {
            references.Add(new DraftReference("Contract", $"{contract.Number} {contract.Title}", "/contracts"));
        }

        int raised = await dbContext.ProjectInvoices.AsNoTracking().CountAsync(row => row.ProjectId == projectId && row.Status != InvoiceStatus.Cancelled, cancellationToken);
        references.Add(new DraftReference("Invoices", $"Invoices raised ({raised})", $"/projects/{projectId}?tab=financials"));
        references.Add(new DraftReference("Plan", "Phases & milestones", $"/projects/{projectId}?tab=plan"));

        return new BillingDraft(
            fact.Id, fact.Code, fact.Name, customer, fact.BillingType, fact.Currency, milestone.Id, milestone.Name, from, to, milestone.PlannedDate,
            milestone.Status, milestone.ActualDate, milestone.RequiresAcceptance, milestone.AcceptedOn, milestone.AcceptedBy, milestone.AcceptanceEvidence,
            context.Contract, milestoneAmount, milestoneAmount is { } share && context.Contract is > 0 ? Math.Round(share * 100 / context.Contract.Value, 1) : null,
            context.Profile?.PoNumber, context.Profile?.PoValue, context.Profile?.NotToExceed, invoiced,
            roles, amount, hours, warnings, ready, trigger.DaysLate, trigger.State, requestItem, references,
            canRaise && trigger.State is BillingTriggerState.Ready or BillingTriggerState.Returned,
            await files.ItemsAsync(milestoneId, cancellationToken), request?.NoDocumentReason, timeBased);
    }

    /// <summary>Raises a milestone or period for billing, or raises it again after it was sent back, and tells the approvers.</summary>
    public async Task<BillingRequestItem> RaiseAsync(RaiseBillingBody body, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(body);
        await EnsureAnyAsync(body.ProjectId, cancellationToken, Permissions.Project.BillingRaise);
        DateOnly today = await clock.TodayAsync(cancellationToken);
        ProjectFinancialFacts fact = await FactAsync(body.ProjectId, cancellationToken);
        if (!BillingRules.IsRaised(fact.BillingType))
        {
            throw new DomainRuleException("BILLING_TYPE", "Only fixed price, milestone and time-and-material projects are raised for billing.");
        }

        MilestoneFact milestone = MilestoneOf(fact, body.MilestoneId);
        (DateOnly from, DateOnly to) = BillingRules.PeriodOf(fact.Milestones, milestone, fact.StartDate);
        bool timeBased = BillingRules.IsTimeBased(fact.BillingType);
        if (!BillingRules.IsReady(fact.BillingType, milestone, to, today))
        {
            throw new DomainRuleException("BILLING_NOT_READY", timeBased
                ? $"This period runs to {to.ToString("d MMM yyyy", CultureInfo.InvariantCulture)}. Raise it from then."
                : milestone.RequiresAcceptance ? "Mark the milestone achieved and record the customer's acceptance first." : "Mark the milestone achieved first.");
        }

        Dictionary<Guid, ProjectInvoice> invoices = await InvoicesByMilestoneAsync([fact.Id], cancellationToken);
        BillingRequest? existing = await dbContext.BillingRequests
            .Where(row => row.MilestoneId == milestone.Id && row.Status != BillingRequestStatus.Rejected).OrderByDescending(row => row.RaisedOn).FirstOrDefaultAsync(cancellationToken);
        if (existing is null && invoices.ContainsKey(milestone.Id))
        {
            throw new DomainRuleException("BILLING_ALREADY_INVOICED", "This milestone is already on an invoice.");
        }

        ProjectContext context = await ContextAsync(fact, today, timeBased, cancellationToken);
        IReadOnlyList<BillingRequestLine> lines;
        IReadOnlyList<BankMove> moves = [];
        if (timeBased)
        {
            IReadOnlyList<PeriodPerson> people = BillingRules.People(context.Input, from, to);
            IReadOnlyDictionary<Guid, string> names = await NamesAsync(people.Select(person => (Guid?)person.EmployeeId), cancellationToken);
            Dictionary<Guid, PersonAdjustment> adjustments = (body.People ?? []).GroupBy(person => person.EmployeeId).ToDictionary(group => group.Key, group => group.Last());
            IReadOnlyDictionary<Guid, decimal> bank = await BankAsync(fact.Id, existing?.Id, cancellationToken);
            HashSet<Guid> leftOut = (body.LeftOut ?? []).ToHashSet();
            TimeBilling bill = BillingRules.Bill(people, adjustments, bank, leftOut, employee => names.GetValueOrDefault(employee) ?? "Unknown");
            lines = bill.Lines;
            moves = bill.Bank;

            bool documented = await dbContext.BillingAttachments.AnyAsync(file => file.MilestoneId == milestone.Id, cancellationToken);
            if (!documented && string.IsNullOrWhiteSpace(body.NoDocumentReason))
            {
                throw new DomainRuleException("BILLING_SUPPORT_DOCUMENT", "Attach the customer-approved timesheet (or a screenshot of the customer's time system), or say why there is none.");
            }
        }
        else
        {
            if (!context.Input.MilestoneAmounts.TryGetValue(milestone.Id, out decimal amount) || amount <= 0)
            {
                throw new DomainRuleException("BILLING_NO_AMOUNT", "This milestone has no billing amount. Set it on the project's Financials tab first.");
            }

            string share = context.Contract is > 0 ? $" ({Math.Round(amount * 100 / context.Contract.Value, 1).ToString("0.#", CultureInfo.InvariantCulture)}% of the contract)" : string.Empty;
            lines = [new BillingRequestLine(InvoiceLineKind.Milestone, $"{milestone.Name}{share}", null, null, 1, amount, amount)];
        }

        BillingRequest request;
        if (existing is null)
        {
            request = BillingRequest.Raise(
                fact.Id, milestone.Id, milestone.Name, fact.BillingType, fact.Currency, timeBased ? from : null, timeBased ? to : null,
                lines, currentUser.EmployeeId, today, body.Note, timeBased ? body.NoDocumentReason : null);
            dbContext.BillingRequests.Add(request);
        }
        else if (existing.Status == BillingRequestStatus.Returned)
        {
            request = existing;
            request.Resubmit(lines, currentUser.EmployeeId, today, body.Note, timeBased ? body.NoDocumentReason : null);
            dbContext.AccumulatedHours.RemoveRange(await dbContext.AccumulatedHours.Where(row => row.BillingRequestId == request.Id).ToListAsync(cancellationToken));
        }
        else
        {
            throw new DomainRuleException("BILLING_ALREADY_RAISED", "This has already been raised for billing.");
        }

        foreach (BankMove move in moves)
        {
            dbContext.AccumulatedHours.Add(AccumulatedHours.Move(fact.Id, move.EmployeeId, request.Id, to, move.Hours,
                move.Hours > 0 ? $"Banked from {milestone.Name}" : $"Billed on {milestone.Name}"));
        }

        await NotifyApproversAsync(request, fact, cancellationToken);
        try
        {
            await dbContext.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException)
        {
            throw new DomainRuleException("BILLING_ALREADY_RAISED", "Someone has just raised this for billing.");
        }

        return (await ItemsAsync([request], true, cancellationToken))[0];
    }

    // ----- The approver's side -------------------------------------------------------------------

    /// <summary>Requests waiting for a decision, decided ones, or the accounts team's queue of approved billing.</summary>
    public async Task<IReadOnlyList<BillingRequestItem>> ListAsync(string? view, CancellationToken cancellationToken)
    {
        string mode = (view ?? "pending").Trim().ToLowerInvariant();
        string permission = mode == "queue" ? Permissions.Project.FinancialsView : Permissions.Project.BillingApprove;
        IReadOnlyCollection<Guid>? visible = await projectPermissions.VisibleIdsAsync(permission, cancellationToken);
        if (visible is { Count: 0 })
        {
            return [];
        }

        IQueryable<BillingRequest> rows = dbContext.BillingRequests.AsNoTracking();
        if (visible is not null)
        {
            rows = rows.Where(row => visible.Contains(row.ProjectId));
        }

        DateOnly since = (await clock.TodayAsync(cancellationToken)).AddDays(-120);
        rows = mode switch
        {
            "queue" => rows.Where(row => row.Status == BillingRequestStatus.Approved || row.Status == BillingRequestStatus.Invoiced),
            "decided" => rows.Where(row => row.Status != BillingRequestStatus.PendingApproval && row.DecidedOn >= since),
            _ => rows.Where(row => row.Status == BillingRequestStatus.PendingApproval),
        };

        List<BillingRequest> found = await rows.OrderByDescending(row => row.DecidedOn ?? row.RaisedOn).ThenByDescending(row => row.RaisedOn).Take(300).ToListAsync(cancellationToken);
        return await ItemsAsync(found, false, cancellationToken);
    }

    /// <summary>One request, with the checks the approver decides on.</summary>
    public async Task<BillingRequestItem> GetAsync(Guid id, CancellationToken cancellationToken)
    {
        BillingRequest request = await dbContext.BillingRequests.AsNoTracking().FirstOrDefaultAsync(row => row.Id == id, cancellationToken)
            ?? throw new NotFoundException(nameof(BillingRequest), id);
        await EnsureAnyAsync(request.ProjectId, cancellationToken, Permissions.Project.BillingApprove, Permissions.Project.BillingRaise, Permissions.Project.FinancialsView);
        return (await ItemsAsync([request], true, cancellationToken))[0];
    }

    public Task<BillingRequestItem> ApproveAsync(Guid id, BillingDecisionBody body, CancellationToken cancellationToken)
        => DecideAsync(id, BillingRequestStatus.Approved, body, cancellationToken);

    public Task<BillingRequestItem> ReturnAsync(Guid id, BillingDecisionBody body, CancellationToken cancellationToken)
        => DecideAsync(id, BillingRequestStatus.Returned, body, cancellationToken);

    public Task<BillingRequestItem> RejectAsync(Guid id, BillingDecisionBody body, CancellationToken cancellationToken)
        => DecideAsync(id, BillingRequestStatus.Rejected, body, cancellationToken);

    private async Task<BillingRequestItem> DecideAsync(Guid id, BillingRequestStatus decision, BillingDecisionBody body, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(body);
        BillingRequest request = await dbContext.BillingRequests.FirstOrDefaultAsync(row => row.Id == id, cancellationToken)
            ?? throw new NotFoundException(nameof(BillingRequest), id);
        await EnsureAnyAsync(request.ProjectId, cancellationToken, Permissions.Project.BillingApprove);
        DateOnly today = await clock.TodayAsync(cancellationToken);
        switch (decision)
        {
            case BillingRequestStatus.Approved:
                request.Approve(currentUser.EmployeeId, today, body.Comment);
                break;
            case BillingRequestStatus.Returned:
                request.Return(currentUser.EmployeeId, today, body.Comment);
                break;
            default:
                request.Reject(currentUser.EmployeeId, today, body.Comment);
                break;
        }

        if (request.Status is BillingRequestStatus.Returned or BillingRequestStatus.Rejected)
        {
            dbContext.AccumulatedHours.RemoveRange(await dbContext.AccumulatedHours.Where(row => row.BillingRequestId == request.Id).ToListAsync(cancellationToken));
        }

        ProjectFinancialFacts fact = await FactAsync(request.ProjectId, cancellationToken);
        await NotifyDecisionAsync(request, fact, cancellationToken);
        await dbContext.SaveChangesAsync(cancellationToken);
        return (await ItemsAsync([request], true, cancellationToken))[0];
    }

    // ----- The accounts team's side --------------------------------------------------------------

    /// <summary>Turns approved billing into a draft invoice: its lines, its hours marked as billed, due on the customer's terms.</summary>
    public async Task<InvoiceItem> CreateInvoiceAsync(Guid id, CreateInvoiceBody body, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(body);
        BillingRequest request = await dbContext.BillingRequests.FirstOrDefaultAsync(row => row.Id == id, cancellationToken)
            ?? throw new NotFoundException(nameof(BillingRequest), id);
        await EnsureAnyAsync(request.ProjectId, cancellationToken, Permissions.Project.FinancialsManage);
        if (body.TaxPercent is < 0 or > 100)
        {
            throw new DomainRuleException("INVOICE_TAX", "Tax is a percentage from 0 to 100.");
        }

        ProjectFinancialFacts fact = await FactAsync(request.ProjectId, cancellationToken);
        CustomerBillingParty? party = fact.ClientId is { } client ? await customerBilling.BillingPartyAsync(client, cancellationToken) : null;
        DateOnly date = body.InvoiceDate ?? await clock.TodayAsync(cancellationToken);
        DateOnly due = body.DueDate ?? date.AddDays(party?.PaymentTermDays is > 0 ? party.PaymentTermDays.Value : 30);
        if (due < date)
        {
            throw new DomainRuleException("INVOICE_DUE", "The due date is before the invoice date.");
        }

        // Unless told otherwise, the tax follows where the customer is.
        InvoiceTaxMode mode = body.TaxPercent is null ? (await TaxAdviceAsync(party, cancellationToken)).Mode : InvoiceTaxMode.None;
        decimal tax = Math.Round(request.Amount * (body.TaxPercent ?? (mode == InvoiceTaxMode.None ? 0 : InvoiceTax.Rate)) / 100, 2);
        string code = fact.ClientId is { } clientId ? (await clients.GetAsync(clientId, cancellationToken))?.Code ?? fact.Code : fact.Code;
        string number = await NextCustomerNumberAsync(code, date, cancellationToken);
        ProjectInvoice invoice = ProjectInvoice.Raise(
            request.ProjectId, number,
            new InvoiceDetails(date, due, request.PeriodFrom, request.PeriodTo, request.Amount, tax, request.MilestoneId, string.IsNullOrWhiteSpace(body.Notes) ? request.Note : body.Notes));
        ProjectFinanceProfile? profile = await dbContext.ProjectFinanceProfiles.AsNoTracking().FirstOrDefaultAsync(row => row.ProjectId == fact.Id, cancellationToken);
        string? payment = await dbContext.ProjectInvoices.AsNoTracking().Where(row => row.PaymentInstructions != null)
            .OrderByDescending(row => row.InvoiceDate).Select(row => row.PaymentInstructions).FirstOrDefaultAsync(cancellationToken);
        invoice.EditDraft(new InvoiceDraft(number, date, due, request.Title, profile?.PoNumber, null, mode, payment, invoice.Notes));
        dbContext.ProjectInvoices.Add(invoice);
        foreach (BillingRequestLine line in request.Lines)
        {
            dbContext.ProjectInvoiceLines.Add(ProjectInvoiceLine.For(invoice.Id, request.ProjectId, new PlannedLine(
                line.Kind, line.Description, line.Quantity, line.Rate, line.Amount, ReferenceId: line.Kind == InvoiceLineKind.Milestone ? request.MilestoneId : null,
                Unit: line.Unit ?? (line.Kind == InvoiceLineKind.Hours ? "Man Hours" : line.Kind == InvoiceLineKind.Milestone ? "Fixed" : null))));
        }

        request.Invoice(invoice.Id);
        try
        {
            await dbContext.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException)
        {
            throw new DomainRuleException("BILLING_ALREADY_BILLED", "Some of these hours are already on another invoice. Ask the billing approver to return the request so it can be raised again.");
        }

        return await finance.InvoiceItemAsync(invoice, cancellationToken);
    }

    /// <summary>Invoices across the projects the caller sees the financials of, newest first.</summary>
    public async Task<IReadOnlyList<InvoiceListItem>> InvoicesAsync(CancellationToken cancellationToken)
    {
        IReadOnlyCollection<Guid>? visible = await projectPermissions.VisibleIdsAsync(Permissions.Project.FinancialsView, cancellationToken);
        if (visible is { Count: 0 })
        {
            return [];
        }

        IQueryable<ProjectInvoice> rows = dbContext.ProjectInvoices.AsNoTracking();
        if (visible is not null)
        {
            rows = rows.Where(row => visible.Contains(row.ProjectId));
        }

        List<ProjectInvoice> invoices = await rows.OrderByDescending(row => row.InvoiceDate).ThenByDescending(row => row.Number).Take(500).ToListAsync(cancellationToken);
        List<Guid> ids = [.. invoices.Select(row => row.Id)];
        Dictionary<Guid, BillingRequest> requests = (await dbContext.BillingRequests.AsNoTracking().Where(row => row.InvoiceId != null && ids.Contains(row.InvoiceId.Value)).ToListAsync(cancellationToken))
            .GroupBy(row => row.InvoiceId!.Value).ToDictionary(group => group.Key, group => group.First());
        Dictionary<Guid, ProjectFinancialFacts> facts = (await projects.FinancialFactsAsync(invoices.Select(row => row.ProjectId).Distinct().ToList(), cancellationToken)).ToDictionary(fact => fact.Id);
        IReadOnlyDictionary<Guid, ClientSummary> customers = await clients.GetManyAsync(facts.Values.Select(fact => fact.ClientId).OfType<Guid>().Distinct(), cancellationToken);
        Dictionary<Guid, CustomerBillingParty?> parties = [];
        foreach (Guid client in facts.Values.Select(fact => fact.ClientId).OfType<Guid>().Distinct())
        {
            parties[client] = await customerBilling.BillingPartyAsync(client, cancellationToken);
        }

        IReadOnlyList<CompanyInfo> companies = await orgStructure.CompaniesAsync(cancellationToken);
        IReadOnlyDictionary<Guid, string> departments = await orgStructure.GetNamesAsync(
            OrgUnitKind.Department, facts.Values.Select(fact => fact.DepartmentId).OfType<Guid>().Distinct(), cancellationToken);
        DateOnly today = await clock.TodayAsync(cancellationToken);

        return [.. invoices.Where(row => facts.ContainsKey(row.ProjectId)).Select(row =>
        {
            ProjectFinancialFacts fact = facts[row.ProjectId];
            BillingRequest? request = requests.GetValueOrDefault(row.Id);
            CustomerBillingParty? party = fact.ClientId is { } owner ? parties.GetValueOrDefault(owner) : null;
            CompanyInfo? company = (party?.BillingCompanyId is { } companyId ? companies.FirstOrDefault(item => item.Id == companyId) : null) ?? (companies.Count == 1 ? companies[0] : null);
            return new InvoiceListItem(
                row.Id, row.Number, row.ProjectId, fact.Code, fact.Name, fact.ClientId is { } client ? customers.GetValueOrDefault(client)?.Name : null, fact.Currency,
                row.InvoiceDate, row.DueDate, row.Amount, row.TaxAmount, row.Status, row.PaidOn, row.IsOverdue(today), row.SentTo, row.SentOn, request?.Id,
                row.Title ?? request?.Title ?? (row.MilestoneId is { } milestone ? fact.Milestones.FirstOrDefault(item => item.Id == milestone)?.Name : null),
                fact.ClientId is { } coded ? customers.GetValueOrDefault(coded)?.Code : null, company?.DisplayName,
                fact.DepartmentId is { } department ? departments.GetValueOrDefault(department) : null, party?.BilledThroughPartner ?? false, row.CreditedAmount, row.IssuedOn,
                row.ReceivedAmount, row.WrittenOffAmount, row.Outstanding, row.IsDisputed);
        })];
    }

    /// <summary>The invoice as it prints and goes to the customer.</summary>
    public async Task<InvoiceDocument> DocumentAsync(Guid invoiceId, CancellationToken cancellationToken)
    {
        ProjectInvoice invoice = await dbContext.ProjectInvoices.AsNoTracking().FirstOrDefaultAsync(row => row.Id == invoiceId, cancellationToken)
            ?? throw new NotFoundException(nameof(ProjectInvoice), invoiceId);
        await EnsureAnyAsync(invoice.ProjectId, cancellationToken, Permissions.Project.FinancialsView);
        ProjectFinancialFacts fact = await FactAsync(invoice.ProjectId, cancellationToken);
        BillingRequest? request = await dbContext.BillingRequests.AsNoTracking().FirstOrDefaultAsync(row => row.InvoiceId == invoiceId, cancellationToken);
        CustomerBillingParty? party = fact.ClientId is { } client ? await customerBilling.BillingPartyAsync(client, cancellationToken) : null;
        ProjectFinanceProfile? profile = await dbContext.ProjectFinanceProfiles.AsNoTracking().FirstOrDefaultAsync(row => row.ProjectId == fact.Id, cancellationToken);
        CompanyInfo? company = await CompanyAsync(party?.BillingCompanyId, cancellationToken);
        InvoiceItem item = await finance.InvoiceItemAsync(invoice, cancellationToken);

        InvoiceParty to = party is null
            ? new InvoiceParty(fact.Name, null, [], null, null, null)
            : new InvoiceParty(party.BillToName, null, AddressLines(party.Address, party.City, party.PostalCode, party.State, party.Country), party.TaxId, null, party.Email);
        InvoiceParty? from = company is null ? null : new InvoiceParty(company.Name, company.LegalName, AddressLines(company.Address), company.Gstin, company.Pan, null);
        string title = invoice.Title ?? request?.Title ?? item.MilestoneName ?? fact.Name;
        InvoiceTaxAdvice advice = InvoiceTax.For(party?.Country, party?.State, party?.TaxId, company?.Gstin);

        return new InvoiceDocument(
            item, fact.Id, fact.Code, fact.Name, fact.BillingType, fact.Currency, title, invoice.PoNumber ?? profile?.PoNumber, from, to, party?.CustomerName, party?.BilledThroughPartner ?? false,
            [.. (party?.Contacts ?? []).Select(contact => new InvoiceContact(contact.Name, contact.Email, contact.Designation, contact.IsPrimary))],
            invoice.SentTo, invoice.SentOn, request?.Id,
            $"Invoice {invoice.Number} - {fact.Name}",
            $"Please find our invoice {invoice.Number} for {title}.",
            await projectPermissions.CanAsync(fact.Id, Permissions.Project.FinancialsManage, cancellationToken),
            invoice.PoDate, invoice.TaxMode, invoice.PaymentInstructions, request?.Amount,
            TaxAdvice: advice);
    }

    /// <summary>The tax an invoice to this customer should carry, from the company that bills them.</summary>
    private async Task<InvoiceTaxAdvice> TaxAdviceAsync(CustomerBillingParty? party, CancellationToken cancellationToken)
        => InvoiceTax.For(party?.Country, party?.State, party?.TaxId, (await CompanyAsync(party?.BillingCompanyId, cancellationToken))?.Gstin);

    /// <summary>
    /// Saves a draft invoice as accounts set it: number, dates, reference, tax, payment details and its lines, before
    /// it is generated. The totals follow the lines.
    /// </summary>
    public async Task<InvoiceDocument> SaveDraftAsync(Guid invoiceId, InvoiceDraftBody body, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(body);
        ProjectInvoice invoice = await dbContext.ProjectInvoices.FirstOrDefaultAsync(row => row.Id == invoiceId, cancellationToken)
            ?? throw new NotFoundException(nameof(ProjectInvoice), invoiceId);
        await EnsureAnyAsync(invoice.ProjectId, cancellationToken, Permissions.Project.FinancialsManage);
        if (invoice.Status != InvoiceStatus.Draft || invoice.IsIssued)
        {
            throw new DomainRuleException("INVOICE_STATE", "Only a draft that is not yet generated can change.");
        }

        IReadOnlyList<InvoiceDraftLine> wanted = body.Lines ?? [];
        if (wanted.Count == 0)
        {
            throw new DomainRuleException("INVOICE_LAST_LINE", "An invoice needs at least one line.");
        }

        List<ProjectInvoiceLine> lines = await dbContext.ProjectInvoiceLines.Where(row => row.InvoiceId == invoiceId).ToListAsync(cancellationToken);
        HashSet<Guid> kept = [.. wanted.Select(line => line.Id).OfType<Guid>()];
        if (kept.FirstOrDefault(id => lines.TrueForAll(line => line.Id != id)) is var unknown && unknown != Guid.Empty)
        {
            throw new NotFoundException(nameof(ProjectInvoiceLine), unknown);
        }

        if (lines.Exists(line => line.IsCredited))
        {
            throw new DomainRuleException("INVOICE_STATE", "An invoice with credited lines cannot change.");
        }

        foreach (ProjectInvoiceLine gone in lines.Where(line => !kept.Contains(line.Id)).ToList())
        {
            dbContext.ProjectInvoiceLines.Remove(gone);
            lines.Remove(gone);
        }

        foreach (InvoiceDraftLine line in wanted)
        {
            if (line.Id is { } id)
            {
                lines.Single(row => row.Id == id).Change(line.Description, line.Quantity, line.Unit, line.Rate);
            }
            else
            {
                ProjectInvoiceLine added = ProjectInvoiceLine.Added(invoice.Id, invoice.ProjectId, line.Description, line.Quantity, line.Unit, line.Rate);
                dbContext.ProjectInvoiceLines.Add(added);
                lines.Add(added);
            }
        }

        decimal amount = lines.Sum(line => line.Amount);
        decimal tax = body.TaxMode == InvoiceTaxMode.None ? 0 : Math.Round(amount * InvoiceTax.Rate / 100, 2);
        DateOnly due = body.DueDate ?? body.InvoiceDate.AddDays(body.PayTermDays is > 0 ? body.PayTermDays.Value : 30);
        invoice.EditDraft(new InvoiceDraft(body.Number, body.InvoiceDate, due, body.Title, body.PoNumber, body.PoDate, body.TaxMode, body.PaymentInstructions, body.Notes));
        invoice.SetTotals(amount, tax);
        try
        {
            await dbContext.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException)
        {
            throw new DomainRuleException("INVOICE_NUMBER_TAKEN", $"Invoice number {body.Number.Trim()} is already used. Choose another.");
        }

        return await DocumentAsync(invoiceId, cancellationToken);
    }

    /// <summary>Generates the invoice: its number and lines become final, ready to send.</summary>
    public async Task<InvoiceDocument> IssueAsync(Guid invoiceId, CancellationToken cancellationToken)
    {
        ProjectInvoice invoice = await dbContext.ProjectInvoices.FirstOrDefaultAsync(row => row.Id == invoiceId, cancellationToken)
            ?? throw new NotFoundException(nameof(ProjectInvoice), invoiceId);
        await EnsureAnyAsync(invoice.ProjectId, cancellationToken, Permissions.Project.FinancialsManage);
        invoice.Issue(await clock.TodayAsync(cancellationToken));
        await dbContext.SaveChangesAsync(cancellationToken);
        return await DocumentAsync(invoiceId, cancellationToken);
    }

    /// <summary>The next number for a customer in a month: CODE/YYMM/0001, the code from the customer's code.</summary>
    private async Task<string> NextCustomerNumberAsync(string code, DateOnly date, CancellationToken cancellationToken)
    {
        string letters = new([.. code.ToUpperInvariant().Where(char.IsLetterOrDigit).Take(3)]);
        string prefix = $"{(letters.Length == 0 ? "INV" : letters)}/{date:yyMM}/";
        List<string> numbers = await dbContext.ProjectInvoices.IgnoreQueryFilters([Gggs.BuildingBlocks.Persistence.QueryFilters.SoftDelete])
            .Where(row => row.Number.StartsWith(prefix)).Select(row => row.Number).ToListAsync(cancellationToken);
        int next = numbers.Select(number => int.TryParse(number[prefix.Length..], NumberStyles.Integer, CultureInfo.InvariantCulture, out int value) ? value : 0).DefaultIfEmpty(0).Max() + 1;
        return $"{prefix}{next:0000}";
    }

    /// <summary>Emails the invoice to the customer's contacts, marks it sent, and tells the project manager and account manager.</summary>
    public async Task<InvoiceItem> SendAsync(Guid invoiceId, SendInvoiceBody body, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(body);
        ProjectInvoice invoice = await dbContext.ProjectInvoices.FirstOrDefaultAsync(row => row.Id == invoiceId, cancellationToken)
            ?? throw new NotFoundException(nameof(ProjectInvoice), invoiceId);
        await EnsureAnyAsync(invoice.ProjectId, cancellationToken, Permissions.Project.FinancialsManage);
        BillingRequest request = await dbContext.BillingRequests.AsNoTracking().FirstOrDefaultAsync(row => row.InvoiceId == invoiceId, cancellationToken)
            ?? throw new DomainRuleException("INVOICE_NOT_FROM_BILLING", "Only invoices made from approved billing are sent from here. Send this one from the project's Financials tab.");
        if (invoice.Status != InvoiceStatus.Draft)
        {
            throw new DomainRuleException("INVOICE_STATE", "Only a draft invoice can be sent.");
        }

        List<string> addresses = [.. (body.To ?? []).Select(address => address?.Trim() ?? string.Empty).Where(address => address.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase)];
        if (addresses.Count == 0)
        {
            throw new DomainRuleException("INVOICE_TO", "Give at least one email address to send the invoice to.");
        }

        if (addresses.FirstOrDefault(address => !MailAddress.TryCreate(address, out _)) is { } wrong)
        {
            throw new DomainRuleException("INVOICE_TO", $"\"{wrong}\" is not an email address.");
        }

        DateOnly today = await clock.TodayAsync(cancellationToken);
        ProjectFinancialFacts fact = await FactAsync(invoice.ProjectId, cancellationToken);
        CustomerBillingParty? party = fact.ClientId is { } client ? await customerBilling.BillingPartyAsync(client, cancellationToken) : null;
        CompanyInfo? company = await CompanyAsync(party?.BillingCompanyId, cancellationToken);
        List<ProjectInvoiceLine> lines = await dbContext.ProjectInvoiceLines.AsNoTracking().Where(row => row.InvoiceId == invoiceId).ToListAsync(cancellationToken);
        string currency = fact.Currency;
        string Money(decimal amount) => $"{currency} {amount.ToString("N2", CultureInfo.InvariantCulture)}";

        var text = new StringBuilder();
        foreach (ProjectInvoiceLine line in lines.OrderBy(row => row.Description, StringComparer.CurrentCulture))
        {
            text.Append("- ").Append(line.Description).Append(": ").AppendLine(Money(line.Amount));
        }

        text.Append("Subtotal: ").AppendLine(Money(invoice.Amount));
        text.Append("Tax: ").Append(Money(invoice.TaxAmount));
        string contactName = party?.Contacts.FirstOrDefault(contact => string.Equals(contact.Email, addresses[0], StringComparison.OrdinalIgnoreCase))?.Name ?? "Sir or Madam";
        string dueDate = (invoice.DueDate ?? invoice.InvoiceDate).ToString("d MMM yyyy", CultureInfo.InvariantCulture);
        string total = Money(invoice.Amount + invoice.TaxAmount);

        invoice.SendTo(string.Join(", ", addresses), today);
        await notifier.NotifyAsync(new NotificationRequest(
            NotificationTemplates.ProjectInvoiceToCustomer,
            [.. addresses.Select(address => new NotificationRecipient(Email: address))],
            new Dictionary<string, string>
            {
                ["recipientName"] = contactName,
                ["subject"] = string.IsNullOrWhiteSpace(body.Subject) ? $"Invoice {invoice.Number} - {fact.Name}" : body.Subject.Trim(),
                ["message"] = string.IsNullOrWhiteSpace(body.Message) ? $"Please find our invoice {invoice.Number} for {request.Title}." : body.Message.Trim(),
                ["invoiceNumber"] = invoice.Number,
                ["invoiceDate"] = invoice.InvoiceDate.ToString("d MMM yyyy", CultureInfo.InvariantCulture),
                ["project"] = fact.Name,
                ["item"] = request.Title,
                ["lines"] = text.ToString(),
                ["total"] = total,
                ["dueDate"] = dueDate,
                ["companyName"] = company?.DisplayName ?? "Accounts team",
            }), cancellationToken);

        List<NotificationRecipient> internalPeople = [.. new[] { fact.ProjectManagerEmployeeId, party?.AccountManagerEmployeeId, request.RaisedByEmployeeId }
            .OfType<Guid>().Distinct().Where(employee => employee != currentUser.EmployeeId).Select(employee => new NotificationRecipient(EmployeeId: employee))];
        if (internalPeople.Count > 0)
        {
            await notifier.NotifyAsync(new NotificationRequest(
                NotificationTemplates.ProjectInvoiceSent,
                internalPeople,
                new Dictionary<string, string>
                {
                    ["invoiceNumber"] = invoice.Number,
                    ["customer"] = party?.BillToName ?? fact.Name,
                    ["item"] = request.Title,
                    ["projectCode"] = fact.Code,
                    ["total"] = total,
                    ["to"] = string.Join(", ", addresses),
                    ["dueDate"] = dueDate,
                },
                $"/invoicing/invoices/{invoice.Id}"), cancellationToken);
        }

        await dbContext.SaveChangesAsync(cancellationToken);
        return await finance.InvoiceItemAsync(invoice, cancellationToken);
    }

    // ----- Building blocks -----------------------------------------------------------------------

    private static IEnumerable<MilestoneFact> Billable(ProjectFinancialFacts fact)
        => fact.Milestones.Where(milestone => milestone.IsBillable && milestone.Status != "Cancelled").OrderBy(milestone => milestone.PlannedDate).ThenBy(milestone => milestone.Id);

    private static MilestoneFact MilestoneOf(ProjectFinancialFacts fact, Guid milestoneId)
        => fact.Milestones.FirstOrDefault(milestone => milestone.Id == milestoneId && milestone.IsBillable && milestone.Status != "Cancelled")
            ?? throw new NotFoundException("Billing milestone", milestoneId);

    private static int Order(BillingTriggerState state) => state switch
    {
        BillingTriggerState.Returned => 0,
        BillingTriggerState.Ready => 1,
        BillingTriggerState.PendingApproval => 2,
        BillingTriggerState.Approved => 3,
        BillingTriggerState.Invoiced => 4,
        BillingTriggerState.NotDue => 5,
        BillingTriggerState.Sent => 6,
        _ => 7,
    };

    private static BillingTriggerItem Trigger(ProjectContext context, MilestoneFact milestone, BillingRequest? request, ProjectInvoice? invoice, string? customer, DateOnly today, bool canRaise)
    {
        ProjectFinancialFacts fact = context.Fact;
        (DateOnly from, DateOnly to) = BillingRules.PeriodOf(fact.Milestones, milestone, fact.StartDate);
        bool timeBased = BillingRules.IsTimeBased(fact.BillingType);
        bool ready = BillingRules.IsReady(fact.BillingType, milestone, to, today);
        BillingTriggerState state = invoice is not null
            ? invoice.Status switch { InvoiceStatus.Paid => BillingTriggerState.Paid, InvoiceStatus.Sent => BillingTriggerState.Sent, _ => BillingTriggerState.Invoiced }
            : request?.Status switch
            {
                BillingRequestStatus.PendingApproval => BillingTriggerState.PendingApproval,
                BillingRequestStatus.Approved => BillingTriggerState.Approved,
                BillingRequestStatus.Returned => BillingTriggerState.Returned,
                BillingRequestStatus.Invoiced => BillingTriggerState.Invoiced,
                _ => ready ? BillingTriggerState.Ready : BillingTriggerState.NotDue,
            };

        // A time-and-material period has no amount until the project manager enters its hours.
        decimal? amount = request?.Amount;
        const bool estimated = false;
        if (amount is null && !timeBased)
        {
            amount = context.Input.MilestoneAmounts.TryGetValue(milestone.Id, out decimal value) ? value : null;
        }

        bool open = state is BillingTriggerState.Ready or BillingTriggerState.NotDue or BillingTriggerState.Returned;
        return new BillingTriggerItem(
            fact.Id, fact.Code, fact.Name, customer, fact.BillingType, fact.Currency, milestone.Id, milestone.Name, from, to, milestone.PlannedDate,
            milestone.Status, milestone.RequiresAcceptance, milestone.AcceptedOn, amount, estimated, state,
            open ? BillingRules.DaysLate(milestone.PlannedDate, today) : 0,
            request?.Id, invoice?.Id, invoice?.Number,
            canRaise && state is BillingTriggerState.Ready or BillingTriggerState.Returned);
    }

    private static ProjectInvoice? InvoiceFor(Guid milestoneId, BillingRequest? request, Dictionary<Guid, ProjectInvoice> byMilestone)
        => request is { Status: BillingRequestStatus.Invoiced } || request is null ? byMilestone.GetValueOrDefault(milestoneId) : null;

    /// <summary>Invoices that are not cancelled, by the milestone they bill: named on the invoice or on a milestone line.</summary>
    private async Task<Dictionary<Guid, ProjectInvoice>> InvoicesByMilestoneAsync(IReadOnlyCollection<Guid> projectIds, CancellationToken cancellationToken)
    {
        List<ProjectInvoice> invoices = await dbContext.ProjectInvoices.AsNoTracking()
            .Where(row => projectIds.Contains(row.ProjectId) && row.Status != InvoiceStatus.Cancelled).ToListAsync(cancellationToken);
        List<Guid> ids = [.. invoices.Select(row => row.Id)];
        var lines = await dbContext.ProjectInvoiceLines.AsNoTracking()
            .Where(row => ids.Contains(row.InvoiceId) && row.Kind == InvoiceLineKind.Milestone && row.ReferenceId != null && row.CreditNoteId == null)
            .Select(row => new { row.InvoiceId, row.ReferenceId }).ToListAsync(cancellationToken);

        var result = new Dictionary<Guid, ProjectInvoice>();
        Dictionary<Guid, ProjectInvoice> byId = invoices.ToDictionary(row => row.Id);
        foreach (ProjectInvoice invoice in invoices.Where(row => row.MilestoneId is not null).OrderBy(row => row.InvoiceDate))
        {
            result[invoice.MilestoneId!.Value] = invoice;
        }

        foreach (var line in lines)
        {
            result.TryAdd(line.ReferenceId!.Value, byId[line.InvoiceId]);
        }

        return result;
    }

    private async Task<ProjectContext> ContextAsync(ProjectFinancialFacts fact, DateOnly today, bool withRates, CancellationToken cancellationToken)
    {
        ProjectFinanceProfile? profile = await dbContext.ProjectFinanceProfiles.AsNoTracking().FirstOrDefaultAsync(row => row.ProjectId == fact.Id, cancellationToken);
        decimal? contract = profile?.ContractValue ?? (fact.ContractId is { } contractId ? (await contracts.GetManyAsync([contractId], cancellationToken)).GetValueOrDefault(contractId)?.Value : null);
        List<ProjectRate> rates = [];
        if (withRates)
        {
            rates = await dbContext.ProjectRates.AsNoTracking().Where(row => row.ProjectId == fact.Id).ToListAsync(cancellationToken);
        }

        var input = new FinanceInput(fact, contract, profile?.RetainerMonthlyFee, profile?.MilestoneAmounts ?? new Dictionary<Guid, decimal>(), [], rates, [], [], [], today)
        {
            Terms = profile?.Terms ?? new CommercialTerms(),
        };
        return new ProjectContext(fact, input, profile, contract);
    }

    private static IEnumerable<string> TimeWarnings(IReadOnlyList<PeriodPerson> people, IReadOnlyDictionary<Guid, string> names)
    {
        foreach (PeriodPerson person in people.Where(person => person.Rate is null))
        {
            yield return $"{names.GetValueOrDefault(person.EmployeeId) ?? "Someone"} has no billing rate. Set the rate on the project's Financials tab or Team before billing their hours.";
        }
    }

    /// <summary>What the approver should know before deciding, worked out from today's facts.</summary>
    private async Task<IReadOnlyList<BillingCheck>> ChecksAsync(BillingRequest request, ProjectContext context, DateOnly today, CancellationToken cancellationToken)
    {
        List<BillingCheck> checks = [];
        ProjectFinancialFacts fact = context.Fact;
        MilestoneFact? milestone = fact.Milestones.FirstOrDefault(row => row.Id == request.MilestoneId);
        string currency = fact.Currency;
        string Money(decimal amount) => $"{currency} {amount.ToString("N2", CultureInfo.InvariantCulture)}";
        if (milestone is null || milestone.Status == "Cancelled")
        {
            checks.Add(new BillingCheck(false, "The milestone is no longer on the project."));
            return checks;
        }

        decimal invoiced = await InvoicedSoFarAsync(fact.Id, cancellationToken, request.InvoiceId);
        if (BillingRules.IsTimeBased(request.BillingType))
        {
            checks.Add(new BillingCheck(true, $"{request.Hours:0.##} h entered by the project manager. Check them against the customer-approved timesheet."));

            DateOnly from = request.PeriodFrom ?? fact.StartDate;
            DateOnly to = request.PeriodTo ?? today;
            IReadOnlyList<PeriodPerson> people = BillingRules.People(context.Input, from, to);
            IReadOnlyDictionary<Guid, string> names = await NamesAsync(people.Select(person => (Guid?)person.EmployeeId), cancellationToken);
            HashSet<Guid> billedPeople = [.. request.Lines.Select(line => line.EmployeeId).OfType<Guid>()];
            List<string> notBilled = [.. people.Where(person => !billedPeople.Contains(person.EmployeeId)).Select(person => names.GetValueOrDefault(person.EmployeeId) ?? "Someone")];
            if (request.Status == BillingRequestStatus.PendingApproval && notBilled.Count > 0)
            {
                checks.Add(new BillingCheck(false, $"Not billed this period: {string.Join(", ", notBilled)}."));
            }

            checks.AddRange(TimeWarnings(people, names).Select(text => new BillingCheck(false, text)));
            int attached = await dbContext.BillingAttachments.AsNoTracking().CountAsync(file => file.MilestoneId == request.MilestoneId, cancellationToken);
            checks.Add(attached > 0
                ? new BillingCheck(true, $"{attached} support document{(attached == 1 ? string.Empty : "s")} attached (customer-approved timesheet).")
                : new BillingCheck(false, $"No support document attached. Reason given: {request.NoDocumentReason ?? "none"}."));
            decimal added = request.Lines.Sum(line => line.AddedHours ?? 0);
            decimal banked = request.Lines.Sum(line => Math.Max(0, (line.CustomerHours ?? 0) - (line.BilledHours ?? 0)));
            if (added > 0 || banked > 0)
            {
                checks.Add(new BillingCheck(true, $"Accumulated hours: {banked:0.##} h banked from this period, {added:0.##} h of earlier banked hours added to the bill."));
            }
            checks.Add(new BillingCheck(true, "Rates come from the project's rate card and each person's billing rate on the team."));
            if (context.Profile?.NotToExceed is { } cap)
            {
                checks.Add(invoiced + request.Amount <= cap
                    ? new BillingCheck(true, $"Within the not-to-exceed limit: {Money(invoiced + request.Amount)} of {Money(cap)} after this.")
                    : new BillingCheck(false, $"Goes over the not-to-exceed limit of {Money(cap)}: {Money(invoiced + request.Amount)} after this."));
            }
        }
        else
        {
            checks.Add(milestone.Status == "Achieved"
                ? new BillingCheck(true, $"Delivered{(milestone.ActualDate is { } on ? $" on {on.ToString("d MMM yyyy", CultureInfo.InvariantCulture)}" : string.Empty)}.")
                : new BillingCheck(false, "The milestone is not marked as achieved."));
            if (milestone.RequiresAcceptance)
            {
                checks.Add(milestone.AcceptedOn is { } accepted
                    ? new BillingCheck(true, $"Accepted by {milestone.AcceptedBy ?? "the customer"} on {accepted.ToString("d MMM yyyy", CultureInfo.InvariantCulture)}{(string.IsNullOrWhiteSpace(milestone.AcceptanceEvidence) ? "." : $": {milestone.AcceptanceEvidence}")}")
                    : new BillingCheck(false, "The customer's acceptance is not recorded."));
            }

            decimal? amount = context.Input.MilestoneAmounts.TryGetValue(milestone.Id, out decimal value) ? value : null;
            checks.Add(amount == request.Amount
                ? new BillingCheck(true, $"The amount matches the milestone's billing amount ({Money(request.Amount)}).")
                : new BillingCheck(false, amount is null ? "The milestone no longer has a billing amount." : $"The milestone's billing amount is now {Money(amount.Value)}."));
        }

        decimal? limit = context.Contract is > 0 ? context.Contract : context.Profile?.PoValue;
        if (limit is { } total)
        {
            checks.Add(invoiced + request.Amount <= total
                ? new BillingCheck(true, $"Within the contract value: {Money(invoiced + request.Amount)} of {Money(total)} invoiced after this.")
                : new BillingCheck(false, $"Goes over the contract value of {Money(total)}: {Money(invoiced + request.Amount)} after this."));
        }

        if (!string.IsNullOrWhiteSpace(context.Profile?.PoNumber))
        {
            checks.Add(new BillingCheck(true, $"PO {context.Profile!.PoNumber} goes on the invoice."));
        }

        return checks;
    }

    private async Task<IReadOnlyList<BillingRequestItem>> ItemsAsync(List<BillingRequest> requests, bool withChecks, CancellationToken cancellationToken)
    {
        if (requests.Count == 0)
        {
            return [];
        }

        DateOnly today = await clock.TodayAsync(cancellationToken);
        Dictionary<Guid, ProjectFinancialFacts> facts = (await projects.FinancialFactsAsync(requests.Select(row => row.ProjectId).Distinct().ToList(), cancellationToken)).ToDictionary(fact => fact.Id);
        IReadOnlyDictionary<Guid, ClientSummary> customers = await clients.GetManyAsync(facts.Values.Select(fact => fact.ClientId).OfType<Guid>().Distinct(), cancellationToken);
        IReadOnlyDictionary<Guid, string> names = await NamesAsync(requests.SelectMany(row => new[] { row.RaisedByEmployeeId, row.DecidedByEmployeeId }), cancellationToken);
        List<Guid> invoiceIds = [.. requests.Select(row => row.InvoiceId).OfType<Guid>()];
        Dictionary<Guid, ProjectInvoice> invoices = invoiceIds.Count == 0 ? [] : await dbContext.ProjectInvoices.AsNoTracking().Where(row => invoiceIds.Contains(row.Id)).ToDictionaryAsync(row => row.Id, cancellationToken);

        List<BillingRequestItem> items = [];
        foreach (BillingRequest request in requests)
        {
            ProjectFinancialFacts? fact = facts.GetValueOrDefault(request.ProjectId);
            ProjectInvoice? invoice = request.InvoiceId is { } invoiceId ? invoices.GetValueOrDefault(invoiceId) : null;
            IReadOnlyList<BillingCheck> checks = withChecks && fact is not null
                ? await ChecksAsync(request, await ContextAsync(fact, today, BillingRules.IsTimeBased(request.BillingType), cancellationToken), today, cancellationToken)
                : [];
            items.Add(new BillingRequestItem(
                request.Id, request.ProjectId, fact?.Code ?? string.Empty, fact?.Name ?? "Project", fact?.ClientId is { } client ? customers.GetValueOrDefault(client)?.Name : null,
                request.BillingType, request.Currency, request.MilestoneId, request.Title, request.PeriodFrom, request.PeriodTo, request.Amount, request.Hours, request.Status,
                request.RaisedByEmployeeId, request.RaisedByEmployeeId is { } raiser ? names.GetValueOrDefault(raiser) : null, request.RaisedOn, request.Note,
                request.DecidedByEmployeeId, request.DecidedByEmployeeId is { } decider ? names.GetValueOrDefault(decider) : null, request.DecidedOn, request.DecisionComment,
                invoice?.Id, invoice?.Number, invoice?.Status, invoice?.DueDate, invoice?.IsOverdue(today) ?? false,
                [.. request.Lines.Select(line => new BillingLineItem(line.Kind, line.Description, line.Role, line.EmployeeId, line.Quantity, line.Rate, line.Amount, line.CustomerHours, line.BilledHours, line.AddedHours, line.Unit))],
                checks,
                request.NoDocumentReason,
                withChecks ? await files.ItemsAsync(request.MilestoneId, cancellationToken) : null));
        }

        return items;
    }

    /// <summary>Banked hours per person on the project, leaving out what one request (being raised again) moved.</summary>
    private async Task<IReadOnlyDictionary<Guid, decimal>> BankAsync(Guid projectId, Guid? exceptRequest, CancellationToken cancellationToken)
        => await dbContext.AccumulatedHours.AsNoTracking()
            .Where(row => row.ProjectId == projectId && row.BillingRequestId != exceptRequest)
            .GroupBy(row => row.EmployeeId)
            .Select(group => new { group.Key, Hours = group.Sum(row => row.Hours) })
            .ToDictionaryAsync(row => row.Key, row => Math.Max(0, row.Hours), cancellationToken);

    private async Task<decimal> InvoicedSoFarAsync(Guid projectId, CancellationToken cancellationToken, Guid? except = null)
    {
        List<ProjectInvoice> invoices = await dbContext.ProjectInvoices.AsNoTracking()
            .Where(row => row.ProjectId == projectId && row.Status != InvoiceStatus.Cancelled && row.Id != except).ToListAsync(cancellationToken);
        return invoices.Sum(row => row.OpenAmount);
    }

    private async Task<CompanyInfo?> CompanyAsync(Guid? companyId, CancellationToken cancellationToken)
    {
        IReadOnlyList<CompanyInfo> companies = await orgStructure.CompaniesAsync(cancellationToken);
        return (companyId is { } id ? companies.FirstOrDefault(company => company.Id == id) : null) ?? (companies.Count == 1 ? companies[0] : null);
    }

    private static List<string> AddressLines(params string?[] parts)
        => [.. parts.Where(part => !string.IsNullOrWhiteSpace(part)).SelectMany(part => part!.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))];

    private async Task<IReadOnlyDictionary<Guid, string>> NamesAsync(IEnumerable<Guid?> ids, CancellationToken cancellationToken)
    {
        List<Guid> wanted = [.. ids.OfType<Guid>().Distinct()];
        return wanted.Count == 0 ? new Dictionary<Guid, string>() : (await employees.GetManyAsync(wanted, cancellationToken)).ToDictionary(person => person.Id, person => person.DisplayName);
    }

    private async Task<ProjectFinancialFacts> FactAsync(Guid projectId, CancellationToken cancellationToken)
        => await projects.FinancialFactsAsync([projectId], cancellationToken) is [var found, ..] ? found : throw new NotFoundException("Project", projectId);

    private async Task EnsureAnyAsync(Guid projectId, CancellationToken cancellationToken, params string[] permissions)
    {
        foreach (string permission in permissions)
        {
            if (await projectPermissions.CanAsync(projectId, permission, cancellationToken))
            {
                return;
            }
        }

        throw new NotFoundException("Project", projectId);
    }

    private async Task NotifyApproversAsync(BillingRequest request, ProjectFinancialFacts fact, CancellationToken cancellationToken)
    {
        IReadOnlyList<Guid> approvers = await accounts.UserIdsWithPermissionAsync(Permissions.Project.BillingApprove, cancellationToken);
        List<NotificationRecipient> recipients = [.. approvers.Where(user => user != currentUser.UserId).Select(user => new NotificationRecipient(UserId: user))];
        if (recipients.Count == 0)
        {
            return;
        }

        string raisedBy = request.RaisedByEmployeeId is { } raiser ? (await NamesAsync([raiser], cancellationToken)).GetValueOrDefault(raiser) ?? "The project manager" : "The project manager";
        await notifier.NotifyAsync(new NotificationRequest(
            NotificationTemplates.ProjectBillingRaised,
            recipients,
            Values(request, fact, ("raisedBy", raisedBy)),
            $"/invoicing/approvals?request={request.Id}"), cancellationToken);
    }

    private async Task NotifyDecisionAsync(BillingRequest request, ProjectFinancialFacts fact, CancellationToken cancellationToken)
    {
        string approver = currentUser.EmployeeId is { } me ? (await NamesAsync([me], cancellationToken)).GetValueOrDefault(me) ?? "the billing approver" : "the billing approver";
        string decision = request.Status switch
        {
            BillingRequestStatus.Approved => "approved for billing",
            BillingRequestStatus.Returned => "returned to you",
            _ => "rejected",
        };

        if (request.RaisedByEmployeeId is { } raiser && raiser != currentUser.EmployeeId)
        {
            await notifier.NotifyAsync(new NotificationRequest(
                NotificationTemplates.ProjectBillingDecided,
                [new NotificationRecipient(EmployeeId: raiser)],
                Values(request, fact, ("decision", decision), ("approverName", approver), ("comment", request.DecisionComment is { } comment ? $"Comment: {comment}" : string.Empty)),
                $"/projects/{fact.Id}/billing/{request.MilestoneId}"), cancellationToken);
        }

        if (request.Status == BillingRequestStatus.Approved)
        {
            IReadOnlyList<Guid> team = await accounts.UserIdsWithPermissionAsync(Permissions.Project.FinancialsManage, cancellationToken);
            List<NotificationRecipient> recipients = [.. team.Where(user => user != currentUser.UserId).Select(user => new NotificationRecipient(UserId: user))];
            if (recipients.Count > 0)
            {
                await notifier.NotifyAsync(new NotificationRequest(NotificationTemplates.ProjectBillingToInvoice, recipients, Values(request, fact), "/invoicing/queue"), cancellationToken);
            }
        }
    }

    private static Dictionary<string, string> Values(BillingRequest request, ProjectFinancialFacts fact, params (string Key, string Value)[] extra)
    {
        var values = new Dictionary<string, string>
        {
            ["projectCode"] = fact.Code,
            ["project"] = fact.Name,
            ["item"] = request.Title,
            ["amount"] = $"{request.Currency} {request.Amount.ToString("N2", CultureInfo.InvariantCulture)}",
        };
        foreach ((string key, string value) in extra)
        {
            values[key] = value;
        }

        return values;
    }
}
