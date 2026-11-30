using Gggs.Data;
using Gggs.Modules.Client.Domain;
using Gggs.Modules.Employee.Contracts;
using Gggs.Modules.Project.Domain;
using Gggs.Modules.ProjectFinancials.Application;
using Gggs.Modules.ProjectFinancials.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using ClientEntity = Gggs.Modules.Client.Domain.Client;
using ProjectEntity = Gggs.Modules.Project.Domain.Project;

namespace Gggs.DevSeed;

/// <summary>
/// Development-only billing data: three customers, two time-and-material and two fixed-price projects with
/// teams, billing milestones with the hours entered, and billing in every state - paid, sent and
/// overdue, waiting for an invoice, waiting for approval, returned, and ready to raise - so Billing triggers,
/// Billing approvals, Billing queue, Invoices and the project plan all have something real to show.
/// Raising, approving and invoicing go through the billing service itself, so the data follows its rules.
/// </summary>
internal static class BillingDemo
{
    private static readonly DateOnly Start = new(2026, 8, 1);

    public static async Task SeedAsync(IServiceProvider scope)
    {
        AppDbContext db = scope.GetRequiredService<AppDbContext>();
        if (await db.Set<ClientEntity>().AnyAsync(client => client.Code == "ASTER"))
        {
            Console.WriteLine("Billing demo already present.");
            return;
        }

        IReadOnlyDictionary<string, Guid> people = await scope.GetRequiredService<IEmployeeDirectory>()
            .ResolveCodesAsync(["EMP00001", "EMP00002", "EMP00003", "EMP00004", "EMP00005", "EMP00006", "EMP00007"]);
        if (people.Count < 7)
        {
            Console.WriteLine("Demo employees missing; skipping the billing demo.");
            return;
        }

        Guid anita = people["EMP00001"], vikram = people["EMP00002"], meera = people["EMP00003"], arjun = people["EMP00004"];
        Guid sara = people["EMP00005"], rohan = people["EMP00006"], priya = people["EMP00007"];
        Dictionary<string, Guid> roles = await db.Set<ProjectRole>().ToDictionaryAsync(role => role.Code, role => role.Id);

        // ----- Customers, with the contacts invoices go to -----
        ClientEntity aster = Customer(db, "ASTER", "Aster Retail Inc.", "US", "Austin", "220 Market Street", "78701", "accounts@aster-retail.example", "USD", 30, anita,
            ("Jordan Lee", "Accounts payable", "invoices@aster-retail.example", true), ("Maya Chen", "Chief technology officer", "maya.chen@aster-retail.example", false));
        ClientEntity halcyon = Customer(db, "HALCYON", "Halcyon Logistics Ltd.", "GB", "Leeds", "14 Harbour Road", "LS1 4AB", "ap@halcyon-logistics.example", "USD", 45, anita,
            ("Jordan Carter", "Finance manager", "ap@halcyon-logistics.example", true));
        ClientEntity brightwave = Customer(db, "BRIGHTWAVE", "Brightwave Insurance", "IN", "Pune", "Baner Road", "411045", "finance@brightwave.example", "INR", 30, anita,
            ("Neha Kulkarni", "Head of finance", "finance@brightwave.example", true));

        // ----- Projects, teams and billing milestones -----
        ProjectEntity dps = Project(db, "AST_DPS", "Data platform support", ProjectType.ManagedService, ProjectBillingType.TimeAndMaterial, aster.Id, vikram, anita, "USD", 240_000m, Start, new DateOnly(2027, 1, 31));
        Member(db, roles, dps, meera, "TL", 100, 55, 25);
        Member(db, roles, dps, arjun, "DEV", 100, 42, 20);
        Member(db, roles, dps, sara, "DEV", 100, 42, 20);
        Member(db, roles, dps, rohan, "QA", 75, 30, 15);
        Member(db, roles, dps, vikram, "PM", 25, 30, 22);
        List<ProjectMilestone> dpsMonths = Monthly(db, dps, vikram, new DateOnly(2026, 8, 31), 6);

        ProjectEntity loyalty = Project(db, "AST_LOY", "Loyalty app maintenance", ProjectType.TimeAndMaterial, ProjectBillingType.TimeAndMaterial, aster.Id, vikram, anita, "USD", 60_000m, Start, new DateOnly(2027, 1, 31));
        Member(db, roles, loyalty, priya, "DEV", 50, 38, 18);
        Member(db, roles, loyalty, anita, "PM", 10, 30, 22);
        List<ProjectMilestone> loyaltyMonths = Monthly(db, loyalty, vikram, new DateOnly(2026, 8, 31), 6);

        ProjectEntity fleet = Project(db, "HAL_FPR", "Fleet portal rebuild", ProjectType.FixedPrice, ProjectBillingType.FixedPrice, halcyon.Id, meera, anita, "USD", 120_000m, new DateOnly(2026, 7, 15), new DateOnly(2027, 1, 31));
        Member(db, roles, fleet, meera, "PM", 20, 0, 22);
        ProjectMilestone design = Milestone(db, fleet, "Discovery & design sign-off", new DateOnly(2026, 8, 14), meera, acceptance: true);
        design.Accept(new DateOnly(2026, 8, 14), "Jordan Carter", "Signed design sign-off form");
        ProjectMilestone build = Milestone(db, fleet, "Build phase 1", new DateOnly(2026, 10, 31), meera, acceptance: true);
        build.Achieve(new DateOnly(2026, 10, 28));
        build.Accept(new DateOnly(2026, 10, 30), "Jordan Carter", "Build-phase-1-signoff.pdf");
        ProjectMilestone uat = Milestone(db, fleet, "UAT sign-off", new DateOnly(2026, 12, 15), meera, acceptance: true, status: MilestoneStatus.InProgress, percent: 45);
        ProjectMilestone golive = Milestone(db, fleet, "Go-live & hypercare", new DateOnly(2027, 1, 29), meera);

        ProjectEntity claims = Project(db, "BRT_CLM", "Claims automation", ProjectType.FixedPrice, ProjectBillingType.FixedPrice, brightwave.Id, vikram, anita, "INR", 4_500_000m, new DateOnly(2026, 8, 1), new DateOnly(2026, 12, 31));
        Member(db, roles, claims, vikram, "PM", 15, 0, 2200);
        ProjectMilestone requirements = Milestone(db, claims, "Requirements & solution design", new DateOnly(2026, 9, 15), vikram);
        requirements.Achieve(new DateOnly(2026, 9, 12));
        ProjectMilestone integration = Milestone(db, claims, "Core system integration", new DateOnly(2026, 11, 10), vikram, acceptance: true);
        integration.Accept(new DateOnly(2026, 11, 12), "Neha Kulkarni", "UAT report - integration");
        ProjectMilestone claimsGoLive = Milestone(db, claims, "Go-live", new DateOnly(2026, 12, 20), vikram);

        // ----- Commercials: contract values, milestone amounts, PO -----
        Profile(db, dps.Id, 240_000m, new Dictionary<Guid, decimal>(), new CommercialTerms(NotToExceed: 240_000m, PoNumber: "PO-AR-4410"));
        Profile(db, loyalty.Id, 60_000m, new Dictionary<Guid, decimal>(), new CommercialTerms(PoNumber: "PO-AR-4471"));
        Profile(db, fleet.Id, 120_000m, new Dictionary<Guid, decimal> { [design.Id] = 24_000m, [build.Id] = 36_000m, [uat.Id] = 36_000m, [golive.Id] = 24_000m }, new CommercialTerms(PoNumber: "PO-HL-88213"));
        Profile(db, claims.Id, 4_500_000m, new Dictionary<Guid, decimal> { [requirements.Id] = 1_125_000m, [integration.Id] = 1_800_000m, [claimsGoLive.Id] = 1_575_000m }, new CommercialTerms(PoNumber: "BW/IT/2026/118"));

        // ----- Hours: there are no timesheets, so the project manager enters each person's hours when raising -----
        var plan = new (Guid Employee, Guid Project, decimal Hours)[]
        {
            (meera, dps.Id, 8), (arjun, dps.Id, 8), (sara, dps.Id, 8), (rohan, dps.Id, 6), (vikram, dps.Id, 2),
            (priya, loyalty.Id, 4), (anita, loyalty.Id, 1),
        };

        // Each person's daily hours on every weekday of the milestone's month (from the start of August).
        IReadOnlyList<PersonAdjustment>? HoursFor(ProjectEntity project, ProjectMilestone milestone)
        {
            if (project.BillingType != ProjectBillingType.TimeAndMaterial)
            {
                return null;
            }

            DateOnly to = milestone.PlannedDate;
            DateOnly from = new(to.Year, to.Month, 1);
            from = from < Start ? Start : from;
            int weekdays = Enumerable.Range(0, to.DayNumber - from.DayNumber + 1).Select(offset => from.AddDays(offset)).Count(day => day.DayOfWeek is not (DayOfWeek.Saturday or DayOfWeek.Sunday));
            return [.. plan.Where(row => row.Project == project.Id).Select(row => new PersonAdjustment(row.Employee, row.Hours * weekdays, null, null, null))];
        }

        // The billing service reads projects, teams and milestones from the database, so they must be saved first.
        await db.SaveChangesAsync();

        // ----- Billing in every state, through the billing service -----
        BillingRequestService billing = scope.GetRequiredService<BillingRequestService>();
        FinanceService finance = scope.GetRequiredService<FinanceService>();
        CancellationToken none = CancellationToken.None;

        async Task<Guid> RaiseAsync(ProjectEntity project, ProjectMilestone milestone, string? note = null)
            => (await billing.RaiseAsync(new RaiseBillingBody(project.Id, milestone.Id, null, note, HoursFor(project, milestone), "The customer approves timesheets in its own portal; a screenshot follows."), none)).Id;
        async Task<Guid> ApprovedAsync(ProjectEntity project, ProjectMilestone milestone, string? note = null)
        {
            Guid id = await RaiseAsync(project, milestone, note);
            await billing.ApproveAsync(id, new BillingDecisionBody(null), none);
            return id;
        }

        async Task<Guid> InvoicedAsync(ProjectEntity project, ProjectMilestone milestone, DateOnly invoiceDate, decimal tax, string to, DateOnly? paidOn)
        {
            Guid request = await ApprovedAsync(project, milestone);
            InvoiceItem invoice = await billing.CreateInvoiceAsync(request, new CreateInvoiceBody(invoiceDate, null, tax, null), none);
            await billing.SendAsync(invoice.Id, new SendInvoiceBody([to], null, null), none);
            if (paidOn is { } paid)
            {
                await finance.InvoicePaidAsync(project.Id, invoice.Id, paid, none);
            }

            return invoice.Id;
        }

        // Data platform support: August paid, September sent and now overdue, October ready to raise.
        await InvoicedAsync(dps, dpsMonths[0], new DateOnly(2026, 9, 3), 0, "invoices@aster-retail.example", new DateOnly(2026, 9, 29));
        await InvoicedAsync(dps, dpsMonths[1], new DateOnly(2026, 10, 5), 0, "invoices@aster-retail.example", null);

        // Loyalty app: August and September approved and invoiced; October raised and sent back.
        await InvoicedAsync(loyalty, loyaltyMonths[0], new DateOnly(2026, 9, 4), 0, "invoices@aster-retail.example", new DateOnly(2026, 10, 1));
        await ApprovedAsync(loyalty, loyaltyMonths[1], "Bill to cost centre RTL-22.");
        Guid october = await RaiseAsync(loyalty, loyaltyMonths[2]);
        await billing.ReturnAsync(october, new BillingDecisionBody("Priya's 26-30 Oct hours do not match the customer's timesheet. Check them and raise again."), none);

        // Fleet portal: design sign-off paid; build phase 1 waiting for the billing approver.
        await InvoicedAsync(fleet, design, new DateOnly(2026, 8, 20), 0, "ap@halcyon-logistics.example", new DateOnly(2026, 9, 25));
        await RaiseAsync(fleet, build, "Customer asked us to quote PO-HL-88213 and the milestone name.");

        // Claims automation: requirements approved and waiting for an invoice; integration ready to raise.
        await ApprovedAsync(claims, requirements, "GST 18% applies.");

        Console.WriteLine($"Billing demo: 3 customers, 4 projects, billing paid, sent, overdue, to invoice, waiting for approval, returned and ready to raise.");
    }

    /// <summary>
    /// The plan's activities on the billing demo's time-and-material projects (who worked each month, planned hours and
    /// tasks), and a team member billed per environment, so the plan and the trigger show both kinds of rate.
    /// </summary>
    public static async Task SeedPlanAsync(IServiceProvider scope)
    {
        AppDbContext db = scope.GetRequiredService<AppDbContext>();
        ProjectEntity? dps = await db.Set<ProjectEntity>().FirstOrDefaultAsync(project => project.Code == "AST_DPS");
        ProjectEntity? loyalty = await db.Set<ProjectEntity>().FirstOrDefaultAsync(project => project.Code == "AST_LOY");
        if (dps is null || loyalty is null)
        {
            Console.WriteLine("Billing demo projects missing; skipping the plan activities.");
            return;
        }

        if (await db.Set<MilestoneActivity>().AnyAsync(activity => activity.ProjectId == dps.Id))
        {
            Console.WriteLine("Plan activities already present.");
            return;
        }

        IReadOnlyDictionary<string, Guid> people = await scope.GetRequiredService<IEmployeeDirectory>()
            .ResolveCodesAsync(["EMP00001", "EMP00002", "EMP00003", "EMP00004", "EMP00005", "EMP00006", "EMP00007"]);
        Dictionary<string, Guid> roles = await db.Set<ProjectRole>().ToDictionaryAsync(role => role.Code, role => role.Id);
        DateOnly today = DateOnly.FromDateTime(DateTime.UtcNow);

        // Cloud hosting billed per environment on Data platform support.
        db.Add(ProjectTeamMember.Add(dps.Id, people["EMP00007"], new TeamAssignment(roles["DEV"], dps.StartDate, dps.EndDate, 10, true, 450m, 120m, "Cloud hosting: two environments", null, "Per environment")));

        var dpsPlan = new (string Code, decimal Hours, string[] Tasks)[]
        {
            ("EMP00003", 168, ["Coding", "Code review", "Customer meetings"]),
            ("EMP00004", 168, ["Coding", "Bug fixing", "Unit testing"]),
            ("EMP00005", 168, ["Coding", "Setup & configuration", "Team meetings"]),
            ("EMP00006", 126, ["Test cases", "Regression"]),
            ("EMP00002", 42, ["Planning", "Status reporting", "Customer meetings"]),
            ("EMP00007", 0, ["AWS consumption", "Azure consumption"]),
        };
        var loyaltyPlan = new (string Code, decimal Hours, string[] Tasks)[]
        {
            ("EMP00007", 84, ["Bug fixing", "Incident handling"]),
            ("EMP00001", 21, ["Planning", "Customer meetings"]),
        };

        int added = 0;
        foreach ((ProjectEntity project, (string Code, decimal Hours, string[] Tasks)[] plan) in new[] { (dps, dpsPlan), (loyalty, loyaltyPlan) })
        {
            List<ProjectMilestone> months = await db.Set<ProjectMilestone>().Where(milestone => milestone.ProjectId == project.Id && milestone.IsBillable).OrderBy(milestone => milestone.PlannedDate).ToListAsync();
            foreach (ProjectMilestone month in months.Where(milestone => milestone.PlannedDate.AddMonths(-1) < today.AddMonths(1)))
            {
                var start = new DateOnly(month.PlannedDate.Year, month.PlannedDate.Month, 1);
                ActivityStatus status = month.PlannedDate < today ? ActivityStatus.Closed : start <= today ? ActivityStatus.InProgress : ActivityStatus.New;
                foreach ((string code, decimal hours, string[] tasks) in plan)
                {
                    db.Add(MilestoneActivity.Plan(project.Id, month.Id, people[code], hours, start, month.PlannedDate, status, tasks));
                    added++;
                }
            }
        }

        await db.SaveChangesAsync();
        Console.WriteLine($"Plan activities: {added} added, and a team member billed per environment.");
    }

    private static ClientEntity Customer(AppDbContext db, string code, string name, string country, string city, string address, string postal, string email, string currency, int terms, Guid accountManager,
        params (string Name, string Title, string Email, bool Primary)[] contacts)
    {
        var client = ClientEntity.Create(code, new ClientProfile(name, name, "RETAIL", country, null, city, address, postal, null, email, null, null, accountManager, null), ClientStatus.Active);
        client.SetCommercial(new ClientCommercial(null, null, null, null, new DateOnly(2026, 6, 1), false, CustomerBilling.Direct, null, null, currency, terms));
        db.Add(client);
        foreach ((string contactName, string title, string contactEmail, bool primary) in contacts)
        {
            var contact = ClientContact.Create(client.Id, new ContactProfile(contactName, title, contactEmail, null, "Finance", null));
            if (primary)
            {
                contact.MakePrimary();
            }

            db.Add(contact);
        }

        return client;
    }

    private static ProjectEntity Project(AppDbContext db, string code, string name, ProjectType type, ProjectBillingType billing, Guid clientId, Guid manager, Guid delivery, string currency, decimal value, DateOnly start, DateOnly end)
    {
        var project = ProjectEntity.Create(code, new ProjectProfile(
            name, type, "Customer delivery", clientId, null, null, null, manager, delivery, delivery, start, end, null, WorkPriority.High, billing, currency,
            value, value, Math.Round(value * 0.65m, 0), $"{name} for the customer, billed from the plan.", null, "HYBRID", Confidentiality.Confidential, DeliveryMethodology.Agile), ProjectStage.Execution);
        db.Add(project);
        int order = 0;
        foreach ((string column, ColumnCategory category) in BoardColumn.Defaults)
        {
            db.Add(BoardColumn.Create(project.Id, column, category, order++, null));
        }

        return project;
    }

    private static void Member(AppDbContext db, Dictionary<string, Guid> roles, ProjectEntity project, Guid employee, string role, int allocation, decimal rate, decimal cost)
        => db.Add(ProjectTeamMember.Add(project.Id, employee, new TeamAssignment(roles[role], project.StartDate, project.EndDate, allocation, rate > 0, rate > 0 ? rate : null, cost, null)));

    private static ProjectMilestone Milestone(AppDbContext db, ProjectEntity project, string name, DateOnly date, Guid owner, bool acceptance = false, MilestoneStatus status = MilestoneStatus.Planned, int percent = 0)
    {
        ProjectMilestone milestone = ProjectMilestone.Create(project.Id, new MilestonePlan(name, null, date, owner, null, status, percent, true, acceptance));
        db.Add(milestone);
        return milestone;
    }

    /// <summary>Monthly billing milestones ("Managed services · Aug 2026"), each on the month's last day.</summary>
    private static List<ProjectMilestone> Monthly(AppDbContext db, ProjectEntity project, Guid owner, DateOnly firstMonthEnd, int months)
    {
        List<ProjectMilestone> list = [];
        for (int index = 0; index < months; index++)
        {
            DateOnly monthStart = new DateOnly(firstMonthEnd.Year, firstMonthEnd.Month, 1).AddMonths(index);
            DateOnly monthEnd = monthStart.AddMonths(1).AddDays(-1);
            list.Add(Milestone(db, project, $"Billing · {monthStart:MMM yyyy}", monthEnd, owner));
        }

        return list;
    }

    private static void Profile(AppDbContext db, Guid projectId, decimal contract, IReadOnlyDictionary<Guid, decimal> amounts, CommercialTerms terms)
    {
        ProjectFinanceProfile profile = ProjectFinanceProfile.For(projectId);
        profile.Update(contract, null, amounts, terms);
        db.Add(profile);
    }
}
