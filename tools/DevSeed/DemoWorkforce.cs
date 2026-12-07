using Gggs.BuildingBlocks.Installation;
using Gggs.BuildingBlocks.Security;
using Gggs.Data;
using Gggs.Modules.Attendance.Application;
using Gggs.Modules.Attendance.Domain;
using Gggs.Modules.Employee.Application;
using Gggs.Modules.Identity.Application.Authentication;
using Gggs.Modules.Identity.Application.Provisioning;
using Gggs.Modules.Identity.Application.Users;
using Gggs.Modules.Identity.Domain.Roles;
using Gggs.Modules.Identity.Domain.Users;
using Gggs.Modules.Organization.Domain;
using Gggs.Modules.Platform.Contracts;
using Gggs.Modules.Platform.Domain.Settings;
using Gggs.Modules.Workflow.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using EmployeeEntity = Gggs.Modules.Employee.Domain.Employee;
using OrgRole = Gggs.Modules.Organization.Domain.Role;
using Role = Gggs.Modules.Identity.Domain.Roles.Role;

namespace Gggs.DevSeed;

/// <summary>
/// The customer demo's people (run only with <c>--demo</c>): two more offices and forty more employees across
/// HR, finance, sales, IT and delivery, so the directory, org chart, payroll and analytics look like a
/// real 50-person company. Hired through <see cref="EmployeeService"/>, as HR would.
/// </summary>
internal static class DemoWorkforce
{
    private sealed record Person(string Code, string First, string Last, char Gender, string Function, string Role, string Level, string Office, string? Manager, DateOnly Joined, string Mode = "OFFICE");

    private static readonly Person[] People =
    [
        // HR, under Priya Menon (EMP00007)
        new("EMP00101", "Kavya", "Reddy", 'F', "GH", "HR-PP", "L3", "BLR", "EMP00007", new(2022, 4, 11)),
        new("EMP00102", "Sneha", "Kapoor", 'F', "TA", "HR-TP", "L2", "BLR", "EMP00101", new(2023, 1, 9)),
        new("EMP00103", "Arvind", "Pillai", 'M', "PNB", "HR-PBP", "L2", "BLR", "EMP00101", new(2022, 8, 1)),
        new("EMP00104", "Nisha", "Agarwal", 'F', "TA", "HR-TP", "L1", "HYD", "EMP00102", new(2024, 6, 3)),
        new("EMP00105", "Farhan", "Qureshi", 'M', "GH", "HR-WP", "L1", "NCR", "EMP00101", new(2025, 2, 17)),

        // Finance
        new("EMP00110", "Kavita", "Sharma", 'F', "FIN", "FIN-HEAD", "L3", "BLR", "EMP00001", new(2021, 7, 5)),
        new("EMP00111", "Manoj", "Kulkarni", 'M', "BR", "FIN-BCA", "L2", "PNQ", "EMP00110", new(2022, 11, 14)),
        new("EMP00112", "Pooja", "Bhatia", 'F', "AR", "FIN-ACC", "L2", "BLR", "EMP00110", new(2023, 3, 20)),
        new("EMP00113", "Siddharth", "Rao", 'M', "BR", "FIN-BCA", "L1", "HYD", "EMP00111", new(2025, 1, 6)),

        // Sales and marketing
        new("EMP00120", "Rahul", "Verma", 'M', "SAL", "SNM-ROM", "L3", "NCR", "EMP00001", new(2021, 10, 4)),
        new("EMP00121", "Ananya", "Iyer", 'F', "SAL", "SNM-PSP", "L2", "BLR", "EMP00120", new(2023, 5, 15)),
        new("EMP00122", "Karthik", "Menon", 'M', "SOL", "SNM-SOL", "L2", "BLR", "EMP00120", new(2022, 12, 5)),
        new("EMP00123", "Ritu", "Malhotra", 'F', "MKT", "SNM-CMP", "L1", "NCR", "EMP00120", new(2024, 9, 2), "HYBRID"),
        new("EMP00124", "Varun", "Chopra", 'M', "SAL", "SNM-CSP", "L1", "HYD", "EMP00121", new(2025, 4, 7)),

        // IT and administration
        new("EMP00130", "Deepak", "Joshi", 'M', "TOPS", "OP-TOA", "L3", "BLR", "EMP00001", new(2021, 2, 15)),
        new("EMP00131", "Lakshmi", "Narayanan", 'F', "SYS", "OP-SE", "L2", "BLR", "EMP00130", new(2023, 7, 10)),
        new("EMP00132", "Imtiaz", "Ahmed", 'M', "ADMIN", "ADM-WA", "L1", "PNQ", "EMP00130", new(2024, 1, 22)),

        // Technology services, under Vikram Shah (EMP00002)
        new("EMP00140", "Aditya", "Kumar", 'M', "ENG", "TS-AIE", "L3", "BLR", "EMP00002", new(2021, 9, 13)),
        new("EMP00141", "Divya", "Natarajan", 'F', "ENG", "TS-AIE", "L2", "BLR", "EMP00140", new(2022, 6, 20)),
        new("EMP00142", "Harsh", "Vardhan", 'M', "ENG", "TS-AIE", "L2", "HYD", "EMP00140", new(2023, 2, 13)),
        new("EMP00143", "Ishita", "Banerjee", 'F', "ENG", "TS-AIE", "L1", "PNQ", "EMP00140", new(2024, 7, 1)),
        new("EMP00144", "Mohit", "Saxena", 'M', "ENG", "TS-AIE", "L1", "REMOTE", "EMP00140", new(2025, 3, 10), "REMOTE"),
        new("EMP00145", "Shreya", "Ghosh", 'F', "ENG", "TS-AIE", "L1", "BLR", "EMP00003", new(2025, 6, 16), "HYBRID"),
        new("EMP00146", "Naveen", "Reddy", 'M', "CNI", "TS-CIE", "L2", "HYD", "EMP00002", new(2022, 10, 3)),
        new("EMP00147", "Tanvi", "Desai", 'F', "CNI", "TS-CIE", "L1", "PNQ", "EMP00146", new(2024, 11, 18)),
        new("EMP00148", "Gaurav", "Mishra", 'M', "QA", "TS-QAH", "L3", "PNQ", "EMP00002", new(2021, 12, 6)),
        new("EMP00149", "Swati", "Jain", 'F', "QA", "TS-QAE", "L2", "PNQ", "EMP00148", new(2023, 8, 21)),
        new("EMP00150", "Abhishek", "Yadav", 'M', "QA", "TS-QAE", "L1", "NCR", "EMP00148", new(2025, 5, 5)),
        new("EMP00151", "Meghna", "Sen", 'F', "UX", "TS-UXH", "L3", "BLR", "EMP00002", new(2022, 2, 7)),
        new("EMP00152", "Rohit", "Bansal", 'M', "UX", "TS-UXE", "L1", "BLR", "EMP00151", new(2024, 4, 15), "HYBRID"),
        new("EMP00153", "Priyanka", "Chauhan", 'F', "BA", "TS-BA", "L2", "NCR", "EMP00002", new(2023, 4, 3)),
        new("EMP00154", "Vivek", "Tiwari", 'M', "BA", "TS-BA", "L1", "HYD", "EMP00153", new(2025, 7, 14)),
        new("EMP00155", "Sanjana", "Hegde", 'F', "ES", "TS-ES", "L2", "BLR", "EMP00002", new(2022, 9, 26)),
        new("EMP00156", "Amit", "Patel", 'M', "ENG", "TS-AIE", "L2", "REMOTE", "EMP00140", new(2023, 11, 6), "REMOTE"),
        new("EMP00157", "Neelam", "Thakur", 'F', "ENG", "TS-AIE", "L1", "NCR", "EMP00142", new(2025, 8, 18)),
        new("EMP00158", "Rajesh", "Gupta", 'M', "CNI", "TS-CIE", "L3", "BLR", "EMP00002", new(2020, 11, 2)),
        new("EMP00159", "Zoya", "Siddiqui", 'F', "DSN", "BC-DES", "L2", "BLR", "EMP00151", new(2024, 2, 12), "HYBRID"),

        // Recent joiners, still on probation
        new("EMP00160", "Kunal", "Arora", 'M', "ENG", "TS-AIE", "L1", "BLR", "EMP00141", new(2026, 9, 1)),
        new("EMP00161", "Bhavna", "Rathi", 'F', "QA", "TS-QAE", "L1", "HYD", "EMP00149", new(2026, 11, 10)),
        new("EMP00162", "Yash", "Shetty", 'M', "ENG", "TS-AIE", "L1", "PNQ", "EMP00143", new(2026, 10, 6), "HYBRID"),
    ];

    /// <summary>A believable annual CTC for a demo hire, by level, varied a little per person; null for anyone else.</summary>
    public static decimal? CtcFor(string employeeCode)
    {
        Person? person = People.FirstOrDefault(row => row.Code == employeeCode);
        if (person is null)
        {
            return null;
        }

        int seed = int.Parse(person.Code[3..], System.Globalization.CultureInfo.InvariantCulture);
        decimal baseCtc = person.Level switch { "L3" => 2_800_000m, "L2" => 1_500_000m, _ => 750_000m };
        return baseCtc + (seed % 7 * 60_000m);
    }

    public static async Task SeedAsync(IServiceProvider scope)
    {
        AppDbContext db = scope.GetRequiredService<AppDbContext>();
        if (await db.Set<EmployeeEntity>().AnyAsync(employee => employee.EmployeeCode == "EMP00101"))
        {
            Console.WriteLine("Demo workforce already present.");
            return;
        }

        Company company = await db.Set<Company>().FirstAsync();
        if (!await db.Set<Location>().AnyAsync(location => location.Code == "HYD"))
        {
            db.Add(Location.Create("HYD", "Hyderabad", company.Id, new PostalAddress("HITEC City", "Madhapur", "Hyderabad", "IN-TG", "IN", "500081"), "Asia/Kolkata"));
            db.Add(Location.Create("NCR", "Gurugram", company.Id, new PostalAddress("Cyber City", "DLF Phase 2", "Gurugram", "IN-HR", "IN", "122002"), "Asia/Kolkata"));
            await db.SaveChangesAsync();
        }

        Dictionary<string, Location> offices = await db.Set<Location>().ToDictionaryAsync(location => location.Code);
        Dictionary<string, Department> departments = await db.Set<Department>().ToDictionaryAsync(department => department.Code);
        Dictionary<string, OrgRole> roles = await db.Set<OrgRole>().ToDictionaryAsync(role => role.Code);
        List<Designation> titles = await db.Set<Designation>().ToListAsync();
        Dictionary<string, Guid> ids = await db.Set<EmployeeEntity>().ToDictionaryAsync(employee => employee.EmployeeCode, employee => employee.Id);

        EmployeeService employees = scope.GetRequiredService<EmployeeService>();
        int hired = 0;
        foreach (Person person in People)
        {
            Department department = departments[person.Function];
            OrgRole role = roles[person.Role];
            Designation title = titles.FirstOrDefault(row => row.Code == $"{person.Role}-{person.Level}")
                ?? titles.First(row => row.Code.StartsWith(person.Role + "-", StringComparison.Ordinal));
            int seed = int.Parse(person.Code[3..], System.Globalization.CultureInfo.InvariantCulture);
            DateOnly born = new(1984 + (seed * 7 % 17), 1 + (seed % 12), 1 + (seed * 3 % 27));
            string local = $"{person.First}.{person.Last}".ToLowerInvariant();
            string mobile = $"+91 98{seed % 1000:000} {seed * 37 % 100000:00000}";

            var result = await employees.HireAsync(new HireEmployeeRequest(
                person.Code, person.First, null, person.Last, null, person.Gender == 'F' ? "FEMALE" : "MALE", born,
                $"{local}.personal@mail.example", DemoProfile.Current.Email(local), mobile,
                person.Joined, person.Joined.AddMonths(6),
                new AssignmentInput(department.Id, role.Id, title.LevelId, title.Id, null, offices[person.Office].Id, company.Id, department.BusinessUnitId,
                    person.Manager is null ? null : ids[person.Manager], null, "FULL_TIME", person.Mode, null)));
            ids[person.Code] = result.Id;
            hired++;
        }

        Console.WriteLine($"Demo workforce: 2 offices and {hired} employees added.");
    }

    /// <summary>
    /// Thirty days of punches for everyone, with a few late arrivals and absences, then the days judged by
    /// the attendance service itself - so attendance, the time dashboard and team views have data.
    /// </summary>
    public static async Task SeedAttendanceAsync(IServiceProvider scope)
    {
        AppDbContext db = scope.GetRequiredService<AppDbContext>();
        if (await db.Set<AttendancePunch>().CountAsync() > 20)
        {
            Console.WriteLine("Demo attendance already present.");
            return;
        }

        IOrganisationClock clock = scope.GetRequiredService<IOrganisationClock>();
        DateOnly today = await clock.TodayAsync();
        var people = await db.Set<EmployeeEntity>()
            .Where(employee => employee.ExitDate == null)
            .Select(employee => new { employee.Id, employee.JoiningDate })
            .ToListAsync();

        var random = new Random(20261128);
        int punches = 0;
        for (DateOnly day = today.AddDays(-30); day <= today; day = day.AddDays(1))
        {
            if (day.DayOfWeek is DayOfWeek.Saturday or DayOfWeek.Sunday)
            {
                continue;
            }

            foreach (var person in people)
            {
                double roll = random.NextDouble();
                if (day < person.JoiningDate || roll < 0.05)
                {
                    continue; // not yet joined, or absent
                }

                // Most arrive a little before ten; about one in ten comes in late.
                int inMinutes = roll < 0.15 ? (10 * 60) + 25 + random.Next(40) : (9 * 60) + 35 + random.Next(30);
                int outMinutes = (19 * 60) + random.Next(50);
                db.Add(AttendancePunch.Record(person.Id, await clock.ToUtcAsync(day, new TimeOnly(inMinutes / 60, inMinutes % 60)), PunchSource.Web));
                punches++;
                if (day < today)
                {
                    db.Add(AttendancePunch.Record(person.Id, await clock.ToUtcAsync(day, new TimeOnly(outMinutes / 60, outMinutes % 60)), PunchSource.Web));
                    punches++;
                }
            }
        }

        await db.SaveChangesAsync();
        int days = await scope.GetRequiredService<AttendanceService>().PersistAsync([.. people.Select(person => person.Id)], today.AddDays(-30), today.AddDays(-1), CancellationToken.None);
        Console.WriteLine($"Demo attendance: {punches} punches over 30 days, {days} days judged.");
    }

    /// <summary>
    /// Approval workflows, as an administrator would set them up under Studio > Workflows: leave, attendance
    /// corrections and travel go to the reporting manager; expense claims to the manager and then finance.
    /// A subject that already has a definition is left alone.
    /// </summary>
    public static async Task SeedApprovalWorkflowsAsync(IServiceProvider scope)
    {
        AppDbContext db = scope.GetRequiredService<AppDbContext>();
        Guid? finance = await db.Set<EmployeeEntity>().Where(employee => employee.EmployeeCode == "EMP00110").Select(employee => (Guid?)employee.Id).FirstOrDefaultAsync();
        HashSet<string> existing = [.. await db.Set<WorkflowDefinition>()
            .IgnoreQueryFilters([Gggs.BuildingBlocks.Persistence.QueryFilters.SoftDelete])
            .Select(definition => definition.SubjectType)
            .ToListAsync()];

        var manager = new WorkflowStage("Reporting manager", StageMode.Any, [new ApproverRule(ApproverKind.ReportingManager)], SlaHours: 48);
        (string Code, string Name, string Subject, WorkflowStage[] Stages)[] definitions =
        [
            ("LEAVE_MANAGER", "Leave approval", "leave.request", [manager]),
            ("REGULARIZATION_MANAGER", "Attendance correction", "attendance.regularization", [manager]),
            ("TRAVEL_MANAGER", "Travel approval", "expense.travel", [manager]),
            ("EXPENSE_MANAGER_FINANCE", "Expense claim approval", "expense.claim",
                finance is { } kavita ? [manager, new WorkflowStage("Finance", StageMode.Any, [new ApproverRule(ApproverKind.Employee, kavita)], SlaHours: 72)] : [manager]),
        ];

        int added = 0;
        foreach (var (code, name, subject, stages) in definitions.Where(definition => !existing.Contains(definition.Subject)))
        {
            WorkflowDefinition definition = WorkflowDefinition.Create(code, name, "Demo set-up: change it under Studio > Workflows.", subject, stages, null);
            definition.Activate();
            db.Add(definition);
            added++;
        }

        await db.SaveChangesAsync();
        Console.WriteLine($"Demo workflows: {added} approval workflow(s) added.");
    }

    /// <summary>The banner and logo of the demo organisation (platform settings; see OrganisationPresentationKeys).</summary>
    public static async Task SeedPresentationAsync(IServiceProvider scope)
    {
        AppDbContext db = scope.GetRequiredService<AppDbContext>();
        await UpsertAsync(db, OrganisationPresentationKeys.Demo,
            """{"enabled":true,"label":"DEMO ENVIRONMENT","message":"Sample company and data for demonstration only. Changes are reset regularly."}""");
        await UpsertAsync(db, OrganisationPresentationKeys.Branding, """{"logoUrl":"/demo/demo-technologies-logo.svg"}""");
        await db.SaveChangesAsync();
        Console.WriteLine("Demo presentation: banner and logo set.");
    }

    private static async Task UpsertAsync(AppDbContext db, string key, string json)
    {
        OrganisationSetting? setting = await db.Set<OrganisationSetting>().FirstOrDefaultAsync(row => row.Module == OrganisationPresentationKeys.Module && row.Key == key);
        if (setting is null)
        {
            db.Set<OrganisationSetting>().Add(OrganisationSetting.Create(OrganisationPresentationKeys.Module, key, json));
        }
        else
        {
            setting.SetValue(json);
        }
    }

    /// <summary>
    /// The demo sign-ins: one account per persona, each linked to the employee it acts as and given the
    /// organisation's own roles. Passwords come from the operator's credentials file. Accounts are created
    /// already active (no invitation email), as the seed does for the first administrator.
    /// </summary>
    public static async Task SeedPersonasAsync(IServiceProvider scope, DemoCredentials credentials)
    {
        AppDbContext db = scope.GetRequiredService<AppDbContext>();
        IUserRepository users = scope.GetRequiredService<IUserRepository>();
        IRoleRepository roleRepository = scope.GetRequiredService<IRoleRepository>();
        IPasswordHasher hasher = scope.GetRequiredService<IPasswordHasher>();
        IReadOnlyDictionary<string, Role> templates = await roleRepository.GetTemplateRolesAsync();
        Dictionary<string, Guid> employees = await db.Set<EmployeeEntity>().ToDictionaryAsync(employee => employee.EmployeeCode, employee => employee.Id);
        DateOnly today = DateOnly.FromDateTime(DateTime.UtcNow);

        Dictionary<string, Role> custom = [];
        foreach (DemoPersonas.CustomRole definition in DemoPersonas.CustomRoles)
        {
            Role? role = await db.Set<Role>().FirstOrDefaultAsync(row => row.Name == definition.Name);
            if (role is null)
            {
                role = Role.Create(definition.Name, definition.Description);
                roleRepository.Add(role);
            }

            foreach (PermissionAssignment permission in definition.Permissions())
            {
                role.Grant(permission.PermissionCode, permission.Scope);
            }

            custom[definition.Name] = role;
        }

        await db.SaveChangesAsync();

        int created = 0;
        foreach (DemoPersonas.Definition persona in DemoPersonas.All)
        {
            DemoAccount account = credentials.Persona(persona.Key);
            User? user = await users.FindByEmailAsync(User.NormalizeEmailForLookup(account.Email));
            HashSet<Guid> held = [];
            if (user is null)
            {
                user = User.Invite(account.Email, persona.DisplayName, UserType.TenantUser, employees[persona.EmployeeCode], DateTime.UtcNow);
                user.CompleteInvitation(hasher.Hash(account.Password), DateTime.UtcNow);
                users.Add(user);
                created++;
            }
            else
            {
                held = [.. (await roleRepository.GetGrantsForUserAsync(user.Id)).Select(grant => grant.RoleId)];
            }

            // Roles the persona should hold and does not yet (a later version of this list may add some).
            IEnumerable<Role> wanted = persona.Templates.Select(code => templates[code]).Concat(persona.CustomRoles.Select(name => custom[name]));
            bool changed = false;
            foreach (Role role in wanted.DistinctBy(role => role.Id).Where(role => !held.Contains(role.Id)))
            {
                roleRepository.AddGrant(UserRole.Grant(user.Id, role.Id, today));
                changed = true;
            }

            if (changed && held.Count > 0)
            {
                user.BumpPermissionVersion();
            }
        }

        await db.SaveChangesAsync();
        Console.WriteLine($"Demo personas: {created} account(s) created ({DemoPersonas.All.Count} in total).");
    }
}

/// <summary>The people a demo is given as: who they are, what they act as, and the roles that decide what they see.</summary>
internal static class DemoPersonas
{
    public sealed record Definition(string Key, string Label, string LocalPart, string DisplayName, string EmployeeCode, string[] Templates, string[] CustomRoles);

    public sealed record CustomRole(string Name, string Description, Func<IEnumerable<PermissionAssignment>> Permissions);

    public const string DemoAdministrator = "Demo Administrator";

    public const string SalesManager = "Sales Manager";

    public const string BillingApprover = "Billing Approver";

    /// <summary>
    /// What the customer-facing administrator may not do, so a demo audience cannot change who can sign in,
    /// what roles mean, the organisation's settings and security, or its outside connections.
    /// </summary>
    private static readonly HashSet<string> WithheldFromDemoAdministrator = new(StringComparer.Ordinal)
    {
        Permissions.Admin.UserManage,
        Permissions.Admin.UserInvite,
        Permissions.Admin.UserLock,
        Permissions.Admin.RoleManage,
        Permissions.Admin.SettingManage,
        Permissions.Admin.CustomFieldManage,
        Permissions.Admin.IdentityProviderManage,
        Permissions.DataHub.IntegrationManage,
        Permissions.Audit.LogExport,
        Permissions.Audit.PrivacyRequestManage,
    };

    public static IReadOnlyList<CustomRole> CustomRoles { get; } =
    [
        new(DemoAdministrator, "Demonstration administrator: sees every screen, but cannot change access, settings, security or integrations.",
            () => RoleTemplates.For(RoleTemplates.TenantAdministratorTemplateCode).Where(permission => !WithheldFromDemoAdministrator.Contains(permission.PermissionCode))),
        new(SalesManager, "Wins and books deals and follows them into delivery: CRM leads, pipeline, proposals and marketing campaigns, sales bookings, customers, contracts and the delivery portfolio.",
            () => RoleTemplates.For("DELIVERY_MANAGER")
                .Concat(
                [
                    new PermissionAssignment(Permissions.Sales.BookingCreate, DataScope.Tenant),
                    new PermissionAssignment(Permissions.Sales.BookingViewAll, DataScope.Tenant),
                ])

                // Every CRM and Marketing permission the administrator template has, except changing the CRM's set-up.
                .Concat(RoleTemplates.For(RoleTemplates.TenantAdministratorTemplateCode)
                    .Where(permission => permission.PermissionCode.StartsWith("crm.", StringComparison.Ordinal) && permission.PermissionCode != Permissions.Crm.SettingsManage))),
        new(BillingApprover, "Approves billing raised by project managers before accounts invoice it, and approves sales bookings.",
            () =>
            [
                new PermissionAssignment(Permissions.Project.BillingApprove, DataScope.Tenant),
                new PermissionAssignment(Permissions.Project.FinancialsView, DataScope.Tenant),
                new PermissionAssignment(Permissions.Sales.BookingViewAll, DataScope.Tenant),
                new PermissionAssignment(Permissions.Sales.BookingApprove, DataScope.Tenant),
            ]),
    ];

    public static IReadOnlyList<Definition> All { get; } =
    [
        new("admin", "Demo Administrator", "priya.menon", "Priya Menon", "EMP00007", ["EMPLOYEE", "PAYROLL_ADMIN"], [DemoAdministrator]),
        new("hr", "HR Manager", "kavya.reddy", "Kavya Reddy", "EMP00101", ["EMPLOYEE", "HR_ADMIN"], []),
        new("finance", "Finance Manager", "kavita.sharma", "Kavita Sharma", "EMP00110", ["EMPLOYEE", "FINANCE_USER", "PAYROLL_ADMIN"], [BillingApprover]),
        new("sales", "Sales Manager", "rahul.verma", "Rahul Verma", "EMP00120", ["EMPLOYEE"], [SalesManager]),
        new("delivery", "Delivery & Project Manager", "vikram.shah", "Vikram Shah", "EMP00002", ["EMPLOYEE", "DELIVERY_MANAGER", "PROJECT_MANAGER", "RESOURCE_MANAGER"], []),
        new("recruiter", "Recruiter", "sneha.kapoor", "Sneha Kapoor", "EMP00102", ["EMPLOYEE", "RECRUITER"], []),
        new("it", "IT & Asset Administrator", "deepak.joshi", "Deepak Joshi", "EMP00130", ["EMPLOYEE", "IT_ADMIN", "ASSET_ADMIN"], []),
        new("executive", "Executive (read-only)", "anita.rao", "Anita Rao", "EMP00001", ["EMPLOYEE", "EXECUTIVE"], []),
        new("employee", "Employee", "meera.iyer", "Meera Iyer", "EMP00003", ["EMPLOYEE"], []),
    ];
}
