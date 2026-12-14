using Gggs.BuildingBlocks.Security;
using Gggs.Modules.Identity.Domain.Roles;

namespace Gggs.Modules.Identity.Application.Provisioning;

/// <summary>
/// What each seeded role can actually do.
/// <para>
/// Which roles an organisation starts with, and what they mean.
/// The split matters: permission codes are only meaningful next to the endpoints that check them,
/// and those live here. Platform naming permissions it cannot see the catalog for is how a role
/// ends up granting something no endpoint enforces.
/// </para>
/// <para>
/// Two rules shape every list below. First, least privilege at the point of creation: a role gets
/// what its job needs on day one and nothing held in reserve. Second, and the reason several
/// obvious-looking permissions are missing: <b>bank details, identity documents and bulk export go
/// to nobody, not even the Tenant Admin</b>. §8.5 of the architecture lists sensitive
/// employee access against HR Admin, and this deliberately withholds it at seeding - a customer
/// should reach those by deciding to, which is one edit away for anyone holding
/// <c>admin.role.manage</c>, rather than discovering after a breach that every HR user could read
/// bank accounts because we shipped it that way.
/// </para>
/// <para>
/// An organisation starts with eight roles: Tenant Admin, HR Head, Accounts Head, Project Manager,
/// Employee, Consultant, Client Partner and Sales Head. Payroll's sensitive permissions (salaries,
/// runs, declarations, reports) and finance go to the Accounts Head. Line management rides on the
/// Project Manager: whoever holds it sees and approves for the people reporting to them. A
/// Consultant is contract staff - projects, leave, attendance and tickets, but no pay or benefits.
/// </para>
/// </summary>
public static class RoleTemplates
{
    /// <summary>The role every new employee account is given, so self-service works immediately.</summary>
    public const string EmployeeTemplateCode = "EMPLOYEE";

    /// <summary>The role the first administrator is given, and the only one that can grant the rest.</summary>
    public const string TenantAdministratorTemplateCode = "TENANT_ADMIN";

    public const string HrHeadTemplateCode = "HR_HEAD";

    public const string AccountsHeadTemplateCode = "ACCOUNTS_HEAD";

    public const string ProjectManagerTemplateCode = "PROJECT_MANAGER";

    public const string ConsultantTemplateCode = "CONSULTANT";

    public const string ClientPartnerTemplateCode = "CLIENT_PARTNER";

    public const string SalesHeadTemplateCode = "SALES_HEAD";

    /// <summary>The people and structure a delivery role plans with.</summary>
    private static IReadOnlyList<PermissionAssignment> DeliveryBaseline(DataScope peopleScope) =>
    [
        new(Permissions.Organization.View, DataScope.Tenant),
        new(Permissions.Employee.View, peopleScope),
        new(Permissions.Leave.RequestView, peopleScope),
        new(Permissions.Workflow.TaskView, DataScope.Own),
        new(Permissions.Workflow.TaskAct, DataScope.Own),
        new(Permissions.Report.View, peopleScope),

        // Project documents follow the project's own access; these let the endpoints through.
        new(Permissions.Document.View, DataScope.Own),
        new(Permissions.Document.Upload, DataScope.Own),

        .. SelfService(),
    ];

    /// <summary>
    /// Working on the projects one is on (spec §41-52): every employee's share of delivery. Own
    /// scope means "projects I am on", so this reaches nothing until someone is added to a team.
    /// </summary>
    private static PermissionAssignment[] ProjectMember() =>
    [
        new(Permissions.Project.View, DataScope.Own),
        new(Permissions.Project.TaskView, DataScope.Own),
        new(Permissions.Project.TaskManage, DataScope.Own),
        new(Permissions.Project.MilestoneView, DataScope.Own),
        new(Permissions.Project.SprintView, DataScope.Own),
        new(Permissions.Project.ChangeRequestView, DataScope.Own),
        new(Permissions.Project.RaidView, DataScope.Own),
        new(Permissions.Project.RaidManage, DataScope.Own),
    ];

    /// <summary>Running projects, at the given reach: Own for a project manager's own projects, Tenant for a portfolio.</summary>
    private static PermissionAssignment[] ProjectLead(DataScope scope) =>
    [
        new(Permissions.Client.View, DataScope.Tenant),
        new(Permissions.Contract.View, DataScope.Tenant),
        new(Permissions.Project.View, scope),
        new(Permissions.Project.Create, DataScope.Tenant),
        new(Permissions.Project.Manage, scope),
        new(Permissions.Project.TaskView, scope),
        new(Permissions.Project.TaskManage, scope),
        new(Permissions.Project.MilestoneView, scope),
        new(Permissions.Project.MilestoneManage, scope),
        new(Permissions.Project.BillingRaise, scope),
        new(Permissions.Project.CheckInReview, scope),
        new(Permissions.Project.SprintView, scope),
        new(Permissions.Project.SprintManage, scope),
        new(Permissions.Project.ChangeRequestView, scope),
        new(Permissions.Project.ChangeRequestManage, scope),
        new(Permissions.Project.RaidView, scope),
        new(Permissions.Project.RaidManage, scope),
    ];



    /// <summary>Running resourcing (spec section 57-69): profiles and rates, requests, allocation, transfers.</summary>
    private static PermissionAssignment[] ResourceManagement() =>
    [
        new(Permissions.Skill.View, DataScope.Tenant),
        new(Permissions.Skill.Manage, DataScope.Tenant),
        new(Permissions.Skill.EmployeeSkillView, DataScope.Tenant),
        new(Permissions.Skill.EmployeeSkillManage, DataScope.Tenant),
        new(Permissions.Resource.ProfileView, DataScope.Tenant),
        new(Permissions.Resource.ProfileManage, DataScope.Tenant),
        new(Permissions.Resource.RequestView, DataScope.Tenant),
        new(Permissions.Resource.RequestManage, DataScope.Tenant),
        new(Permissions.Resource.AllocationView, DataScope.Tenant),
        new(Permissions.Resource.AllocationManage, DataScope.Tenant),
        new(Permissions.Resource.UtilizationView, DataScope.Tenant),
    ];

    private static readonly Dictionary<string, IReadOnlyList<PermissionAssignment>> Templates =
        new(StringComparer.OrdinalIgnoreCase)
        {
            [TenantAdministratorTemplateCode] =
            [
                // Administration: the one role that can hand out the others.
                new(Permissions.Admin.UserView, DataScope.Tenant),
                new(Permissions.Admin.UserManage, DataScope.Tenant),
                new(Permissions.Admin.UserInvite, DataScope.Tenant),
                new(Permissions.Admin.UserLock, DataScope.Tenant),
                new(Permissions.Admin.RoleView, DataScope.Tenant),
                new(Permissions.Admin.RoleManage, DataScope.Tenant),
                new(Permissions.Admin.SettingView, DataScope.Tenant),
                new(Permissions.Admin.SettingManage, DataScope.Tenant),
                new(Permissions.Admin.CustomFieldManage, DataScope.Tenant),
                new(Permissions.Sales.BookingCreate, DataScope.Tenant),
                new(Permissions.Sales.BookingViewAll, DataScope.Tenant),
                new(Permissions.Sales.BookingApprove, DataScope.Tenant),
                new(Permissions.Sales.BookingDelete, DataScope.Tenant),
                new(Permissions.Crm.ProspectView, DataScope.Tenant),
                new(Permissions.Crm.ProspectManage, DataScope.Tenant),
                new(Permissions.Crm.LeadView, DataScope.Tenant),
                new(Permissions.Crm.LeadManage, DataScope.Tenant),
                new(Permissions.Crm.LeadAssign, DataScope.Tenant),
                new(Permissions.Crm.DealView, DataScope.Tenant),
                new(Permissions.Crm.DealManage, DataScope.Tenant),
                new(Permissions.Crm.PresalesView, DataScope.Tenant),
                new(Permissions.Crm.PresalesManage, DataScope.Tenant),
                new(Permissions.Crm.ProposalView, DataScope.Tenant),
                new(Permissions.Crm.ProposalManage, DataScope.Tenant),
                new(Permissions.Crm.CampaignView, DataScope.Tenant),
                new(Permissions.Crm.CampaignManage, DataScope.Tenant),
                new(Permissions.Crm.SettingsManage, DataScope.Tenant),
                new(Permissions.Project.BillingApprove, DataScope.Tenant),
                new(Permissions.Admin.IdentityProviderManage, DataScope.Tenant),

                new(Permissions.Organization.View, DataScope.Tenant),
                new(Permissions.Organization.Manage, DataScope.Tenant),
                new(Permissions.Organization.CompanyManage, DataScope.Tenant),
                new(Permissions.Organization.DepartmentManage, DataScope.Tenant),
                new(Permissions.MasterData.Manage, DataScope.Tenant),

                // Employee records but not the sensitive sub-resources, and no delete: employment
                // ends through the exit process, which keeps the history a soft delete would hide.
                new(Permissions.Employee.View, DataScope.Tenant),
                new(Permissions.Employee.Create, DataScope.Tenant),
                new(Permissions.Employee.Edit, DataScope.Tenant),
                new(Permissions.Employee.EmploymentManage, DataScope.Tenant),
                new(Permissions.Employee.HistoryView, DataScope.Tenant),
                new(Permissions.Employee.ExitManage, DataScope.Tenant),

                new(Permissions.Leave.TypeManage, DataScope.Tenant),
                new(Permissions.Leave.PolicyManage, DataScope.Tenant),
                new(Permissions.Leave.BalanceView, DataScope.Tenant),
                new(Permissions.Leave.BalanceAdjust, DataScope.Tenant),
                new(Permissions.Leave.RequestView, DataScope.Tenant),
                new(Permissions.Leave.RequestCreateOnBehalf, DataScope.Tenant),
                new(Permissions.Leave.RequestCancel, DataScope.Tenant),
                new(Permissions.Leave.HolidayManage, DataScope.Tenant),

                new(Permissions.Attendance.View, DataScope.Tenant),
                new(Permissions.Attendance.Manage, DataScope.Tenant),
                new(Permissions.Attendance.RegularizationView, DataScope.Tenant),
                new(Permissions.Attendance.ShiftManage, DataScope.Tenant),
                new(Permissions.Attendance.RosterManage, DataScope.Tenant),
                new(Permissions.Attendance.PolicyManage, DataScope.Tenant),
                new(Permissions.Attendance.DeviceManage, DataScope.Tenant),

                new(Permissions.Workflow.TaskView, DataScope.Own),
                new(Permissions.Workflow.TaskAct, DataScope.Own),
                new(Permissions.Workflow.TaskReassign, DataScope.Tenant),
                new(Permissions.Workflow.DefinitionView, DataScope.Tenant),
                new(Permissions.Workflow.DefinitionManage, DataScope.Tenant),
                new(Permissions.Workflow.DelegationManage, DataScope.Tenant),
                new(Permissions.Workflow.InstanceViewAll, DataScope.Tenant),

                new(Permissions.Document.View, DataScope.Tenant),
                new(Permissions.Document.Upload, DataScope.Tenant),
                new(Permissions.Document.Delete, DataScope.Tenant),
                new(Permissions.Document.TypeManage, DataScope.Tenant),
                new(Permissions.Document.TemplateManage, DataScope.Tenant),

                new(Permissions.Policy.View, DataScope.Tenant),
                new(Permissions.Policy.Manage, DataScope.Tenant),
                new(Permissions.Policy.AcknowledgementView, DataScope.Tenant),

                new(Permissions.Client.Manage, DataScope.Tenant),
                new(Permissions.Client.ContactManage, DataScope.Tenant),
                new(Permissions.Contract.Manage, DataScope.Tenant),
                .. ProjectLead(DataScope.Tenant),
                new(Permissions.Project.SettingsManage, DataScope.Tenant),
                .. ResourceManagement(),
                new(Permissions.Project.FinancialsView, DataScope.Tenant),
                new(Permissions.Project.FinancialsManage, DataScope.Tenant),

                // Money set-up, but none of the sensitive grants: no salaries, runs or declarations.
                .. PayrollSetup(),
                .. ComplianceManagement(),
                .. BenefitManagement(),
                new(Permissions.Compensation.BandView, DataScope.Tenant),
                new(Permissions.Compensation.BandManage, DataScope.Tenant),
                .. HiringManagement(),
                .. TalentManagement(),
                .. ExperienceManagement(),
                .. LoanManagement(),

                new(Permissions.Notification.TemplateView, DataScope.Tenant),
                new(Permissions.Notification.TemplateManage, DataScope.Tenant),

                new(Permissions.Audit.LogView, DataScope.Tenant),
                new(Permissions.Report.View, DataScope.Tenant),
                new(Permissions.Report.ScheduleManage, DataScope.Tenant),
                new(Permissions.Report.ExecutiveView, DataScope.Tenant),
                new(Permissions.DataHub.ImportRun, DataScope.Tenant),
                new(Permissions.DataHub.IntegrationView, DataScope.Tenant),
                new(Permissions.DataHub.IntegrationManage, DataScope.Tenant),
                new(Permissions.Ai.UsageView, DataScope.Tenant),

                .. SelfService(),
            ],

            // Runs HR end to end: people, structure, time, hiring, appraisals, learning, rewards,
            // helpdesk, assets, exits, policies and compliance. Pay belongs to the Accounts Head,
            // but the HR Head sees salaries and decides revisions. Account roles stay with the Tenant Admin.
            [HrHeadTemplateCode] =
            [
                new(Permissions.Report.View, DataScope.Tenant),
                new(Permissions.Report.ScheduleManage, DataScope.Tenant),
                new(Permissions.Report.ExecutiveView, DataScope.Tenant),
                new(Permissions.DataHub.ImportRun, DataScope.Tenant),
                new(Permissions.Audit.LogView, DataScope.Tenant),

                // Creates accounts for new hires and can lock one out, but cannot decide what an
                // account may do - roles stay with the Tenant Admin.
                new(Permissions.Admin.UserView, DataScope.Tenant),
                new(Permissions.Admin.UserInvite, DataScope.Tenant),
                new(Permissions.Admin.UserLock, DataScope.Tenant),

                new(Permissions.Organization.View, DataScope.Tenant),
                new(Permissions.Organization.Manage, DataScope.Tenant),
                new(Permissions.Organization.DepartmentManage, DataScope.Tenant),
                new(Permissions.MasterData.Manage, DataScope.Tenant),

                new(Permissions.Employee.View, DataScope.Tenant),
                new(Permissions.Employee.Create, DataScope.Tenant),
                new(Permissions.Employee.Edit, DataScope.Tenant),
                new(Permissions.Employee.EmploymentManage, DataScope.Tenant),
                new(Permissions.Employee.HistoryView, DataScope.Tenant),
                new(Permissions.Employee.ExitManage, DataScope.Tenant),

                new(Permissions.Leave.TypeManage, DataScope.Tenant),
                new(Permissions.Leave.PolicyManage, DataScope.Tenant),
                new(Permissions.Leave.BalanceView, DataScope.Tenant),
                new(Permissions.Leave.BalanceAdjust, DataScope.Tenant),
                new(Permissions.Leave.RequestView, DataScope.Tenant),
                new(Permissions.Leave.RequestCreateOnBehalf, DataScope.Tenant),
                new(Permissions.Leave.RequestCancel, DataScope.Tenant),
                new(Permissions.Leave.HolidayManage, DataScope.Tenant),

                new(Permissions.Attendance.View, DataScope.Tenant),
                new(Permissions.Attendance.Manage, DataScope.Tenant),
                new(Permissions.Attendance.RegularizationView, DataScope.Tenant),
                new(Permissions.Attendance.ShiftManage, DataScope.Tenant),
                new(Permissions.Attendance.RosterManage, DataScope.Tenant),
                new(Permissions.Attendance.PolicyManage, DataScope.Tenant),
                new(Permissions.Attendance.DeviceManage, DataScope.Tenant),

                new(Permissions.Workflow.TaskView, DataScope.Own),
                new(Permissions.Workflow.TaskAct, DataScope.Own),
                new(Permissions.Workflow.TaskReassign, DataScope.Tenant),
                new(Permissions.Workflow.DelegationManage, DataScope.Tenant),
                new(Permissions.Workflow.DefinitionView, DataScope.Tenant),
                new(Permissions.Workflow.InstanceViewAll, DataScope.Tenant),

                new(Permissions.Document.View, DataScope.Tenant),
                new(Permissions.Document.Upload, DataScope.Tenant),
                new(Permissions.Document.TypeManage, DataScope.Tenant),
                new(Permissions.Document.TemplateManage, DataScope.Tenant),

                new(Permissions.Policy.View, DataScope.Tenant),
                new(Permissions.Policy.Manage, DataScope.Tenant),
                new(Permissions.Policy.AcknowledgementView, DataScope.Tenant),
                .. ComplianceManagement(),

                new(Permissions.Skill.View, DataScope.Tenant),
                new(Permissions.Skill.Manage, DataScope.Tenant),
                new(Permissions.Skill.EmployeeSkillView, DataScope.Tenant),
                new(Permissions.Skill.EmployeeSkillManage, DataScope.Tenant),

                .. BenefitManagement(),
                new(Permissions.Payroll.EmployeeSalaryView, DataScope.Tenant),
                new(Permissions.Compensation.BandView, DataScope.Tenant),
                new(Permissions.Compensation.BandManage, DataScope.Tenant),
                new(Permissions.Compensation.RevisionView, DataScope.Tenant),
                new(Permissions.Compensation.RevisionManage, DataScope.Tenant),
                new(Permissions.Compensation.VariablePayView, DataScope.Tenant),
                new(Permissions.Compensation.VariablePayManage, DataScope.Tenant),
                new(Permissions.Compensation.EquityView, DataScope.Tenant),
                new(Permissions.Compensation.EquityManage, DataScope.Tenant),
                .. HiringManagement(),
                .. TalentManagement(),
                .. ExperienceManagement(),

                new(Permissions.Notification.TemplateView, DataScope.Tenant),

                .. SelfService(),
            ],

            // The money side: payroll from set-up to finalising runs, salaries and tax declarations,
            // loans, expense and travel payouts, exit settlements, project financials and approving
            // the billing project managers raise. Reads bookings, customers and projects to follow revenue.
            [AccountsHeadTemplateCode] =
            [
                new(Permissions.DataHub.ImportRun, DataScope.Tenant),
                new(Permissions.DataHub.IntegrationView, DataScope.Tenant),
                new(Permissions.DataHub.IntegrationManage, DataScope.Tenant),
                new(Permissions.Organization.View, DataScope.Tenant),
                new(Permissions.Employee.View, DataScope.Tenant),
                new(Permissions.Employee.HistoryView, DataScope.Tenant),
                new(Permissions.Leave.BalanceView, DataScope.Tenant),
                new(Permissions.Attendance.View, DataScope.Tenant),
                new(Permissions.Workflow.TaskView, DataScope.Own),
                new(Permissions.Workflow.TaskAct, DataScope.Own),
                new(Permissions.Report.View, DataScope.Tenant),
                new(Permissions.Report.ScheduleManage, DataScope.Tenant),

                .. PayrollSetup(),
                new(Permissions.Payroll.EmployeeSalaryView, DataScope.Tenant),
                new(Permissions.Payroll.EmployeeSalaryManage, DataScope.Tenant),
                new(Permissions.Payroll.InputManage, DataScope.Tenant),
                new(Permissions.Payroll.TaxDeclarationView, DataScope.Tenant),
                new(Permissions.Payroll.TaxDeclarationVerify, DataScope.Tenant),
                new(Permissions.Payroll.RunView, DataScope.Tenant),
                new(Permissions.Payroll.RunProcess, DataScope.Tenant),
                new(Permissions.Payroll.RunFinalize, DataScope.Tenant),
                new(Permissions.Payroll.ReportView, DataScope.Tenant),
                new(Permissions.Compliance.RuleView, DataScope.Tenant),
                new(Permissions.Compliance.FilingView, DataScope.Tenant),
                new(Permissions.Compliance.FilingManage, DataScope.Tenant),
                new(Permissions.Benefit.PlanView, DataScope.Tenant),
                new(Permissions.Benefit.EnrollmentView, DataScope.Tenant),
                new(Permissions.Compensation.BandView, DataScope.Tenant),
                new(Permissions.Compensation.RevisionView, DataScope.Tenant),
                new(Permissions.Compensation.RevisionManage, DataScope.Tenant),
                new(Permissions.Compensation.VariablePayView, DataScope.Tenant),
                .. LoanManagement(),

                new(Permissions.Spend.ClaimView, DataScope.Tenant),
                new(Permissions.Spend.TravelView, DataScope.Tenant),
                new(Permissions.Spend.TravelAdvanceManage, DataScope.Tenant),
                new(Permissions.Spend.ClaimPay, DataScope.Tenant),
                new(Permissions.Spend.CategoryManage, DataScope.Tenant),
                new(Permissions.Separation.CaseView, DataScope.Tenant),
                new(Permissions.Separation.ClearanceManage, DataScope.Tenant),
                new(Permissions.Separation.SettlementManage, DataScope.Tenant),

                new(Permissions.Client.View, DataScope.Tenant),
                new(Permissions.Contract.View, DataScope.Tenant),
                new(Permissions.Project.View, DataScope.Tenant),
                new(Permissions.Project.FinancialsView, DataScope.Tenant),
                new(Permissions.Project.FinancialsManage, DataScope.Tenant),
                new(Permissions.Project.BillingApprove, DataScope.Tenant),
                new(Permissions.Sales.BookingViewAll, DataScope.Tenant),
                new(Permissions.Resource.ProfileView, DataScope.Tenant),
                new(Permissions.Resource.UtilizationView, DataScope.Tenant),

                .. SelfService(),
            ],

            [EmployeeTemplateCode] =
            [
                // Everything an employee does is Own. The org structure is the one exception:
                // people need to find a department or a colleague's manager to get anything done.
                new(Permissions.Organization.View, DataScope.Tenant),

                new(Permissions.Leave.RequestCreate, DataScope.Own),
                new(Permissions.Leave.RequestCancel, DataScope.Own),
                new(Permissions.Attendance.RegularizationCreate, DataScope.Own),

                // Their own approval tasks: someone with no reports has none, but a delegate
                // standing in for a manager on leave does.
                new(Permissions.Workflow.TaskView, DataScope.Own),
                new(Permissions.Workflow.TaskAct, DataScope.Own),

                new(Permissions.Document.View, DataScope.Own),
                new(Permissions.Document.Upload, DataScope.Own),

                .. ProjectMember(),

                .. SelfService(),
            ],

            // Runs their own projects (team, tasks, milestones, billing, risks) and finds people for
            // them. Also the line-management role: whoever holds it sees and looks after the people
            // reporting to them - their leave, attendance, appraisals, learning and promotions.
            [ProjectManagerTemplateCode] =
            [
                .. DeliveryBaseline(DataScope.Department),
                .. ProjectLead(DataScope.Own),

                // Finding people for their projects: who has which skills, who is free, and asking for them.
                new(Permissions.Skill.View, DataScope.Tenant),
                new(Permissions.Skill.EmployeeSkillView, DataScope.Tenant),
                new(Permissions.Skill.EmployeeSkillManage, DataScope.AllReports),
                new(Permissions.Resource.ProfileView, DataScope.Tenant),
                new(Permissions.Resource.AllocationView, DataScope.Tenant),
                new(Permissions.Resource.RequestView, DataScope.Own),
                new(Permissions.Resource.RequestManage, DataScope.Own),
                new(Permissions.Project.FinancialsView, DataScope.Own),

                // Their reporting line.
                new(Permissions.Leave.BalanceView, DataScope.AllReports),
                new(Permissions.Attendance.View, DataScope.AllReports),
                new(Permissions.Attendance.RegularizationView, DataScope.AllReports),
                new(Permissions.Onboarding.CaseView, DataScope.AllReports),
                new(Permissions.Workforce.RequestView, DataScope.Own),
                new(Permissions.Workforce.RequestManage, DataScope.Own),
                new(Permissions.Workflow.DelegationManage, DataScope.Own),
                .. TalentLeadership(DataScope.AllReports),
            ],

            // Contract staff billed on client projects: their projects and tasks, their leave,
            // attendance, documents and tickets. No payslips, tax, loans, benefits or rewards.
            [ConsultantTemplateCode] =
            [
                new(Permissions.Organization.View, DataScope.Tenant),
                new(Permissions.MasterData.View, DataScope.Tenant),

                new(Permissions.Self.ProfileView, DataScope.Own),
                new(Permissions.Self.ProfileEdit, DataScope.Own),
                new(Permissions.Self.AttendanceView, DataScope.Own),
                new(Permissions.Self.AttendancePunch, DataScope.Own),
                new(Permissions.Self.LeaveView, DataScope.Own),
                new(Permissions.Self.LeaveApply, DataScope.Own),
                new(Permissions.Self.DocumentView, DataScope.Own),
                new(Permissions.Self.PolicyView, DataScope.Own),
                new(Permissions.Self.ShiftSwapRequest, DataScope.Own),
                new(Permissions.Self.CheckInSubmit, DataScope.Own),
                new(Permissions.Self.SkillManage, DataScope.Own),
                new(Permissions.Self.OnboardingView, DataScope.Own),
                new(Permissions.Self.TicketCreate, DataScope.Own),
                new(Permissions.Self.AssetView, DataScope.Own),
                new(Permissions.Self.ExpenseClaimCreate, DataScope.Own),
                new(Permissions.Self.TravelRequestCreate, DataScope.Own),
                new(Permissions.Ai.AssistantUse, DataScope.Own),
                new(Permissions.Notification.InboxView, DataScope.Own),
                new(Permissions.Notification.InboxManage, DataScope.Own),

                new(Permissions.Leave.RequestCreate, DataScope.Own),
                new(Permissions.Leave.RequestCancel, DataScope.Own),
                new(Permissions.Attendance.RegularizationCreate, DataScope.Own),
                new(Permissions.Workflow.TaskView, DataScope.Own),
                new(Permissions.Workflow.TaskAct, DataScope.Own),
                new(Permissions.Document.View, DataScope.Own),
                new(Permissions.Document.Upload, DataScope.Own),

                .. ProjectMember(),
            ],

            // Owns client accounts: their leads, deals and proposals, bookings for their customers,
            // and the customers, contracts and projects (with their numbers) to follow the account.
            [ClientPartnerTemplateCode] =
            [
                new(Permissions.Organization.View, DataScope.Tenant),

                new(Permissions.Crm.ProspectView, DataScope.Tenant),
                new(Permissions.Crm.ProspectManage, DataScope.Own),
                new(Permissions.Crm.LeadView, DataScope.Own),
                new(Permissions.Crm.LeadManage, DataScope.Own),
                new(Permissions.Crm.DealView, DataScope.Own),
                new(Permissions.Crm.DealManage, DataScope.Own),
                new(Permissions.Crm.PresalesView, DataScope.Own),
                new(Permissions.Crm.ProposalView, DataScope.Own),
                new(Permissions.Crm.ProposalManage, DataScope.Own),
                new(Permissions.Sales.BookingCreate, DataScope.Own),

                new(Permissions.Client.View, DataScope.Tenant),
                new(Permissions.Client.ContactManage, DataScope.Tenant),
                new(Permissions.Contract.View, DataScope.Tenant),
                new(Permissions.Project.View, DataScope.Tenant),
                new(Permissions.Project.FinancialsView, DataScope.Tenant),

                new(Permissions.Workflow.TaskView, DataScope.Own),
                new(Permissions.Workflow.TaskAct, DataScope.Own),
                new(Permissions.Document.View, DataScope.Own),
                new(Permissions.Document.Upload, DataScope.Own),

                .. SelfService(),
            ],

            // Runs sales: the whole CRM and its set-up, every booking including approving them,
            // customers and contracts, and the delivery portfolio with its numbers.
            [SalesHeadTemplateCode] =
            [
                new(Permissions.Organization.View, DataScope.Tenant),
                new(Permissions.Employee.View, DataScope.Department),

                new(Permissions.Crm.ProspectView, DataScope.Tenant),
                new(Permissions.Crm.ProspectManage, DataScope.Tenant),
                new(Permissions.Crm.LeadView, DataScope.Tenant),
                new(Permissions.Crm.LeadManage, DataScope.Tenant),
                new(Permissions.Crm.LeadAssign, DataScope.Tenant),
                new(Permissions.Crm.DealView, DataScope.Tenant),
                new(Permissions.Crm.DealManage, DataScope.Tenant),
                new(Permissions.Crm.PresalesView, DataScope.Tenant),
                new(Permissions.Crm.PresalesManage, DataScope.Tenant),
                new(Permissions.Crm.ProposalView, DataScope.Tenant),
                new(Permissions.Crm.ProposalManage, DataScope.Tenant),
                new(Permissions.Crm.CampaignView, DataScope.Tenant),
                new(Permissions.Crm.CampaignManage, DataScope.Tenant),
                new(Permissions.Crm.SettingsManage, DataScope.Tenant),
                new(Permissions.Sales.BookingCreate, DataScope.Tenant),
                new(Permissions.Sales.BookingViewAll, DataScope.Tenant),
                new(Permissions.Sales.BookingApprove, DataScope.Tenant),
                new(Permissions.Sales.BookingDelete, DataScope.Tenant),

                new(Permissions.Client.View, DataScope.Tenant),
                new(Permissions.Client.Manage, DataScope.Tenant),
                new(Permissions.Client.ContactManage, DataScope.Tenant),
                new(Permissions.Contract.View, DataScope.Tenant),
                new(Permissions.Contract.Manage, DataScope.Tenant),
                new(Permissions.Project.View, DataScope.Tenant),
                new(Permissions.Project.FinancialsView, DataScope.Tenant),

                new(Permissions.Workflow.TaskView, DataScope.Own),
                new(Permissions.Workflow.TaskAct, DataScope.Own),
                new(Permissions.Workflow.DelegationManage, DataScope.Own),
                new(Permissions.Document.View, DataScope.Own),
                new(Permissions.Document.Upload, DataScope.Own),

                .. SelfService(),
            ],
        };

    /// <summary>
    /// The roles a new installation is set up with, in the order they are presented.
    /// <para>
    /// Names and descriptions live here rather than in the Platform service even though Platform
    /// drives provisioning: roles are Identity's data, and a list of role names in a service that
    /// cannot see the permission catalog is a list nobody can check.
    /// </para>
    /// <para>
    /// Seeded as editable copies, not links to a shared definition, so our changing a template
    /// later never silently widens access inside a live customer.
    /// </para>
    /// </summary>
    public static IReadOnlyList<RoleTemplate> Definitions { get; } =
    [
        new(TenantAdministratorTemplateCode, "Tenant Admin", "Full administrative control of this organization.", IsAssignedToFirstAdministrator: true),
        new(HrHeadTemplateCode, "HR Head", "Runs HR: people, structure, time, hiring, appraisals, learning, rewards, assets, exits and compliance."),
        new(AccountsHeadTemplateCode, "Accounts Head", "Runs payroll, loans, expense payouts, settlements, project financials and billing approval."),
        new(ProjectManagerTemplateCode, "Project Manager", "Runs their projects and looks after the people reporting to them."),
        new(EmployeeTemplateCode, "Employee", "Self-service access to their own records.", IsDefaultForNewEmployees: true),
        new(ConsultantTemplateCode, "Consultant", "Contract staff on client projects: their projects, tasks, leave and attendance."),
        new(ClientPartnerTemplateCode, "Client Partner", "Owns client accounts: their leads, deals, proposals and bookings, and the customers' projects."),
        new(SalesHeadTemplateCode, "Sales Head", "Runs sales: the CRM, every booking and its approval, customers and contracts."),
    ];

    /// <summary>Every template this service knows how to seed, keyed by the template code.</summary>
    public static IReadOnlyDictionary<string, IReadOnlyList<PermissionAssignment>> All => Templates;

    /// <summary>
    /// The permissions for a template code, or an empty list when Platform names one this service
    /// has no opinion about.
    /// <para>
    /// Empty rather than an exception on purpose. An unknown template means the two lists have
    /// drifted, and the right outcome is one role that grants nothing plus a warning - not a
    /// installation whose setup fails outright and ends up with no roles at all.
    /// </para>
    /// </summary>
    public static IReadOnlyList<PermissionAssignment> For(string templateCode)
        => Templates.GetValueOrDefault(templateCode) ?? [];

    /// <summary>Salary components, structures and payroll rules: set-up, not anyone's pay.</summary>
    private static PermissionAssignment[] PayrollSetup() =>
    [
        new(Permissions.Payroll.ComponentManage, DataScope.Tenant),
        new(Permissions.Payroll.StructureManage, DataScope.Tenant),
        new(Permissions.Payroll.SettingsManage, DataScope.Tenant),
    ];

    private static PermissionAssignment[] ComplianceManagement() =>
    [
        new(Permissions.Compliance.RuleView, DataScope.Tenant),
        new(Permissions.Compliance.RuleManage, DataScope.Tenant),
        new(Permissions.Compliance.FilingView, DataScope.Tenant),
        new(Permissions.Compliance.FilingManage, DataScope.Tenant),
    ];

    private static PermissionAssignment[] BenefitManagement() =>
    [
        new(Permissions.Benefit.PlanView, DataScope.Tenant),
        new(Permissions.Benefit.PlanManage, DataScope.Tenant),
        new(Permissions.Benefit.EnrollmentView, DataScope.Tenant),
        new(Permissions.Benefit.EnrollmentManage, DataScope.Tenant),
    ];


    /// <summary>Workforce plans, manpower requests, recruitment end to end, and onboarding.</summary>
    /// <summary>Rewards, engagement, helpdesk, assets, expenses and separation end to end.</summary>
    private static PermissionAssignment[] ExperienceManagement() =>
    [
        new(Permissions.Reward.CatalogView, DataScope.Tenant),
        new(Permissions.Reward.CatalogManage, DataScope.Tenant),
        new(Permissions.Reward.ProgramManage, DataScope.Tenant),
        new(Permissions.Reward.RecognitionView, DataScope.Tenant),
        new(Permissions.Reward.RedemptionManage, DataScope.Tenant),
        new(Permissions.Engagement.SurveyView, DataScope.Tenant),
        new(Permissions.Engagement.SurveyManage, DataScope.Tenant),
        new(Permissions.Engagement.ResultsView, DataScope.Tenant),
        new(Permissions.Helpdesk.TicketView, DataScope.Tenant),
        new(Permissions.Helpdesk.TicketManage, DataScope.Tenant),
        new(Permissions.Helpdesk.CategoryManage, DataScope.Tenant),
        new(Permissions.Helpdesk.KnowledgeManage, DataScope.Tenant),
        new(Permissions.Asset.CategoryManage, DataScope.Tenant),
        new(Permissions.Asset.View, DataScope.Tenant),
        new(Permissions.Asset.Manage, DataScope.Tenant),
        new(Permissions.Spend.CategoryManage, DataScope.Tenant),
        new(Permissions.Spend.ClaimView, DataScope.Tenant),
        new(Permissions.Spend.TravelView, DataScope.Tenant),
        new(Permissions.Spend.TravelAdvanceManage, DataScope.Tenant),
        new(Permissions.Spend.ClaimPay, DataScope.Tenant),
        new(Permissions.Separation.CaseView, DataScope.Tenant),
        new(Permissions.Separation.CaseManage, DataScope.Tenant),
        new(Permissions.Separation.ClearanceManage, DataScope.Tenant),
        new(Permissions.Separation.SettlementManage, DataScope.Tenant),
        new(Permissions.Separation.AlumniView, DataScope.Tenant),
        new(Permissions.Separation.PolicyManage, DataScope.Tenant),
        new(Permissions.Separation.OffboardingManage, DataScope.Tenant),
        new(Permissions.Separation.TerminationManage, DataScope.Tenant),
        new(Permissions.Separation.AnalyticsView, DataScope.Tenant),
    ];

    /// <summary>Employee loans and salary advances: the types on offer, disbursement and recovery.</summary>
    private static PermissionAssignment[] LoanManagement() =>
    [
        new(Permissions.Loan.View, DataScope.Tenant),
        new(Permissions.Loan.Manage, DataScope.Tenant),
        new(Permissions.Loan.TypeManage, DataScope.Tenant),
    ];

    /// <summary>Goals, performance, learning and career end to end.</summary>
    private static PermissionAssignment[] TalentManagement() =>
    [
        new(Permissions.Performance.CycleView, DataScope.Tenant),
        new(Permissions.Performance.CycleManage, DataScope.Tenant),
        new(Permissions.Performance.GoalManage, DataScope.Tenant),
        new(Permissions.Performance.ReviewView, DataScope.Tenant),
        new(Permissions.Performance.ReviewManageAsManager, DataScope.Tenant),
        new(Permissions.Performance.CalibrationManage, DataScope.Tenant),
        new(Permissions.Performance.PipView, DataScope.Tenant),
        new(Permissions.Performance.PipManage, DataScope.Tenant),
        new(Permissions.Learning.CourseView, DataScope.Tenant),
        new(Permissions.Learning.CourseManage, DataScope.Tenant),
        new(Permissions.Learning.EnrollmentView, DataScope.Tenant),
        new(Permissions.Learning.EnrollmentManage, DataScope.Tenant),
        new(Permissions.Learning.CertificationView, DataScope.Tenant),
        new(Permissions.Career.PathView, DataScope.Tenant),
        new(Permissions.Career.PathManage, DataScope.Tenant),
        new(Permissions.Career.PromotionView, DataScope.Tenant),
        new(Permissions.Career.PromotionManage, DataScope.Tenant),
        new(Permissions.Career.SuccessionView, DataScope.Tenant),
        new(Permissions.Career.SuccessionManage, DataScope.Tenant),
        new(Permissions.Career.TalentReviewManage, DataScope.Tenant),
    ];

    /// <summary>What a people leader does for their own people: goals, reviews, plans, learning, promotions, potential.</summary>
    private static PermissionAssignment[] TalentLeadership(DataScope scope) =>
    [
        new(Permissions.Spend.ClaimView, scope),
        new(Permissions.Spend.TravelView, scope),
        new(Permissions.Separation.CaseView, scope),
        new(Permissions.Reward.RecognitionView, scope),
        new(Permissions.Performance.CycleView, DataScope.Tenant),
        new(Permissions.Performance.GoalManage, scope),
        new(Permissions.Performance.ReviewView, scope),
        new(Permissions.Performance.ReviewManageAsManager, scope),
        new(Permissions.Performance.PipView, scope),
        new(Permissions.Performance.PipManage, scope),
        new(Permissions.Learning.CourseView, DataScope.Tenant),
        new(Permissions.Learning.EnrollmentView, scope),
        new(Permissions.Learning.EnrollmentManage, scope),
        new(Permissions.Learning.CertificationView, scope),
        new(Permissions.Career.PathView, DataScope.Tenant),
        new(Permissions.Career.PromotionView, scope),
        new(Permissions.Career.PromotionManage, scope),
        new(Permissions.Career.SuccessionView, scope),
        new(Permissions.Career.TalentReviewManage, scope),
    ];

    private static PermissionAssignment[] HiringManagement() =>
    [
        new(Permissions.Workforce.PlanView, DataScope.Tenant),
        new(Permissions.Workforce.PlanManage, DataScope.Tenant),
        new(Permissions.Workforce.RequestView, DataScope.Tenant),
        new(Permissions.Workforce.RequestManage, DataScope.Tenant),
        new(Permissions.Recruitment.RequisitionView, DataScope.Tenant),
        new(Permissions.Recruitment.RequisitionManage, DataScope.Tenant),
        new(Permissions.Recruitment.PostingView, DataScope.Tenant),
        new(Permissions.Recruitment.PostingManage, DataScope.Tenant),
        new(Permissions.Recruitment.ApplicationView, DataScope.Tenant),
        new(Permissions.Recruitment.ApplicationManage, DataScope.Tenant),
        new(Permissions.Recruitment.OfferView, DataScope.Tenant),
        new(Permissions.Recruitment.OfferManage, DataScope.Tenant),
        new(Permissions.Recruitment.SettingsManage, DataScope.Tenant),
        new(Permissions.Recruitment.AnalyticsView, DataScope.Tenant),
        new(Permissions.Onboarding.TemplateView, DataScope.Tenant),
        new(Permissions.Onboarding.TemplateManage, DataScope.Tenant),
        new(Permissions.Onboarding.CaseView, DataScope.Tenant),
        new(Permissions.Onboarding.CaseManage, DataScope.Tenant),
        new(Permissions.Onboarding.TaskComplete, DataScope.Tenant),
    ];

    /// <summary>
    /// Self-service, which every role carries. A payroll administrator still has to apply for
    /// their own leave, and a role that took that away would leave the holder unable to use the
    /// product on themselves.
    /// </summary>
    private static PermissionAssignment[] SelfService() =>
    [
        new(Permissions.Self.ProfileView, DataScope.Own),
        new(Permissions.Self.ProfileEdit, DataScope.Own),
        new(Permissions.Self.AttendanceView, DataScope.Own),
        new(Permissions.Self.AttendancePunch, DataScope.Own),
        new(Permissions.Self.LeaveView, DataScope.Own),
        new(Permissions.Self.LeaveApply, DataScope.Own),
        new(Permissions.Self.PayslipView, DataScope.Own),
        new(Permissions.Self.DocumentView, DataScope.Own),
        new(Permissions.Self.PolicyView, DataScope.Own),
        new(Permissions.Self.ShiftSwapRequest, DataScope.Own),
        new(Permissions.Self.CheckInSubmit, DataScope.Own),
        new(Permissions.Self.SkillManage, DataScope.Own),
        new(Permissions.Self.TaxDeclarationManage, DataScope.Own),
        new(Permissions.Self.BenefitManage, DataScope.Own),
        new(Permissions.Self.CompensationView, DataScope.Own),
        new(Permissions.Self.ReferralCreate, DataScope.Own),
        new(Permissions.Self.InterviewFeedback, DataScope.Own),
        new(Permissions.Self.OnboardingView, DataScope.Own),
        new(Permissions.Self.FeedbackGive, DataScope.Own),
        new(Permissions.Self.LearningView, DataScope.Own),
        new(Permissions.Self.CareerView, DataScope.Own),
        new(Permissions.Performance.GoalManageOwn, DataScope.Own),
        new(Permissions.Performance.ReviewManageOwn, DataScope.Own),
        new(Permissions.Learning.EnrollmentManageOwn, DataScope.Own),
        new(Permissions.Self.RewardView, DataScope.Own),
        new(Permissions.Self.RecognitionGive, DataScope.Own),
        new(Permissions.Self.TicketCreate, DataScope.Own),
        new(Permissions.Self.SurveyRespond, DataScope.Own),
        new(Permissions.Self.ResignationSubmit, DataScope.Own),
        new(Permissions.Self.AssetView, DataScope.Own),
        new(Permissions.Self.ExpenseClaimCreate, DataScope.Own),
        new(Permissions.Self.TravelRequestCreate, DataScope.Own),
        new(Permissions.Self.LoanApply, DataScope.Own),
        new(Permissions.Ai.AssistantUse, DataScope.Own),

        // Everyone receives notifications - approvals, policies to acknowledge, invitations.
        new(Permissions.Notification.InboxView, DataScope.Own),
        new(Permissions.Notification.InboxManage, DataScope.Own),

        // Every form's dropdowns read lookup lists, so reading them is part of using the product.
        new(Permissions.MasterData.View, DataScope.Tenant),
    ];
}

/// <summary>A role seeded into a new installation.</summary>
/// <param name="IsAssignedToFirstAdministrator">Given to the administrator created during provisioning.</param>
/// <param name="IsDefaultForNewEmployees">Granted automatically when an employee gets a user account.</param>
public sealed record RoleTemplate(
    string Code,
    string Name,
    string Description,
    bool IsAssignedToFirstAdministrator = false,
    bool IsDefaultForNewEmployees = false,
    RoleAutoAssign AutoAssign = RoleAutoAssign.None)
{
    /// <summary>What this role may do, resolved from the catalog above.</summary>
    public IReadOnlyList<PermissionAssignment> Permissions => RoleTemplates.For(Code);
}
