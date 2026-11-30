using Gggs.BuildingBlocks.Application;
using Gggs.BuildingBlocks.Domain.Exceptions;
using Gggs.Data;
using Gggs.Modules.Client.Contracts;
using Gggs.Modules.Crm.Contracts;
using Gggs.Modules.Employee.Contracts;
using Gggs.Modules.MasterData.Contracts;
using Gggs.Modules.Notification.Contracts;
using Gggs.Modules.Project.Contracts;
using Gggs.Modules.ProjectFinancials.Contracts;
using Gggs.Modules.Sales.Domain;
using Gggs.Modules.Sales.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace Gggs.Modules.Sales.Application;

/// <summary>
/// Reviewing and deciding bookings. Approving completes what sales did not provide and, in one
/// transaction, creates or tops up the customer, creates or extends the project, adds the billing
/// milestones and their amounts, and fixes the booking's value in USD and INR; then tells the team.
/// </summary>
internal sealed class ApprovalService(
    AppDbContext dbContext,
    BookingService bookings,
    ICustomerProvisioning customers,
    IProjectProvisioning projects,
    IProjectFinanceSetup finance,
    ICurrencyRates rates,
    IMasterDataLookup masterData,
    IEmployeeDirectory employees,
    INotifier notifier,
    ICurrentUser currentUser,
    IUnitOfWork unitOfWork,
    TimeProvider timeProvider,
    ICrmDealLinks crmDeals)
{
    private DateTime Now => timeProvider.GetUtcNow().UtcDateTime;

    /// <summary>The set-up saved so far, or what the booking suggests: codes, the account manager, and an existing project's team.</summary>
    public async Task<ApprovalSetupView> SetupAsync(Guid id, CancellationToken cancellationToken)
    {
        SalesBooking booking = await bookings.VisibleAsync(id, tracked: false, cancellationToken);
        BookingSetup setup = booking.Setup ?? await SuggestAsync(booking, cancellationToken);
        BookingView view = await bookings.ViewAsync(booking, cancellationToken);
        return new ApprovalSetupView(view, setup, await SetupProblemsAsync(booking, setup, cancellationToken));
    }

    public async Task<ApprovalSetupView> SaveSetupAsync(Guid id, BookingSetup setup, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(setup);
        SalesBooking booking = await bookings.VisibleAsync(id, tracked: true, cancellationToken);
        await ValidateSetupAsync(setup, cancellationToken);
        booking.SaveSetup(setup);
        await dbContext.SaveChangesAsync(cancellationToken);
        return new ApprovalSetupView(await bookings.ViewAsync(booking, cancellationToken), setup, await SetupProblemsAsync(booking, setup, cancellationToken));
    }

    public async Task<BookingView> ApproveAsync(Guid id, DecisionBody body, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(body);
        SalesBooking booking = await bookings.VisibleAsync(id, tracked: true, cancellationToken);
        if (body.Setup is { } incoming)
        {
            await ValidateSetupAsync(incoming, cancellationToken);
            booking.SaveSetup(incoming);
        }

        BookingSetup setup = booking.Setup ?? throw new DomainRuleException("BOOKING_SETUP", "Complete the customer and project set-up before approving.");
        List<BookingAttachment> files = await dbContext.BookingAttachments.AsNoTracking().Where(file => file.BookingId == id).ToListAsync(cancellationToken);
        List<string> problems = [.. await bookings.ProblemsAsync(booking, files, cancellationToken), .. await SetupProblemsAsync(booking, setup, cancellationToken)];
        if (problems.Count > 0)
        {
            throw new DomainRuleException("BOOKING_INCOMPLETE", "Before approving: " + string.Join("; ", problems) + ".");
        }

        ProvisionedProject? created = null;
        Guid clientId = Guid.Empty;
        await unitOfWork.ExecuteInTransactionAsync(async ct =>
        {
            clientId = await ProvideCustomerAsync(booking, setup, ct);
            Guid projectId;
            if (booking.ExistingProjectId is { } existingProject)
            {
                await projects.SetTeamAsync(existingProject, Team(setup, accountManager: null), ct);
                projectId = existingProject;
            }
            else
            {
                created = await projects.CreateAsync(new NewCustomerProject(
                    Blank(setup.ProjectCode), setup.ProjectTitle ?? booking.ProjectTitle, clientId, setup.BusinessUnitId ?? booking.BusinessUnitId, setup.DepartmentId ?? booking.DepartmentId,
                    booking.StartDate!.Value, booking.EndDate!.Value, booking.Model == EngagementModel.FixedPrice ? "FixedPrice" : "TimeAndMaterial",
                    booking.Currency, booking.BookedValue, setup.CategoryCode, setup.ServiceTypeCode, booking.Offerings, setup.TechStackCodes, setup.SubTechStackCodes,
                    booking.NotesToDelivery, Team(setup, setup.AccountManagerEmployeeId ?? booking.OwnerEmployeeId)), ct);
                projectId = created.Id;
            }

            IReadOnlyList<BookingMilestone> milestones = booking.Milestones;
            IReadOnlyList<Guid> milestoneIds = await projects.AddBillingMilestonesAsync(
                projectId, [.. milestones.Select(milestone => new NewBillingMilestone(milestone.Description, DueDateOf(booking, milestone)))], ct);
            var amounts = new Dictionary<Guid, decimal>();
            for (int index = 0; index < milestones.Count; index++)
            {
                if (milestones[index].SharePercent is { } share)
                {
                    amounts[milestoneIds[index]] = decimal.Round(booking.BookedValue * share / 100m, 2);
                }
            }

            await finance.AddCommercialsAsync(projectId, booking.BookedValue, amounts, booking.PoNumber, ct);
            decimal? usd = (await rates.ConvertAsync(booking.BookedValue, booking.Currency, "USD", booking.BookingDate, ct))?.Amount;
            decimal? inr = (await rates.ConvertAsync(booking.BookedValue, booking.Currency, "INR", booking.BookingDate, ct))?.Amount;
            booking.Approve(clientId, projectId, milestoneIds, currentUser.EmployeeId, body.Comment, Now, usd, inr);
            await crmDeals.BookingApprovedAsync(booking.Id, clientId, projectId, ct);
            await dbContext.SaveChangesAsync(ct);
            return true;
        }, cancellationToken);

        // The notifier only adds its rows, so they are saved here, after the approval itself.
        await NotifyDecisionAsync(booking, "approved", body.Comment, cancellationToken);
        await NotifyProjectManagerAsync(booking, setup, created?.Code, cancellationToken);
        await dbContext.SaveChangesAsync(cancellationToken);
        return await bookings.ViewAsync(booking, cancellationToken);
    }

    public async Task<BookingView> ReturnAsync(Guid id, DecisionBody body, bool reject, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(body);
        if (string.IsNullOrWhiteSpace(body.Comment))
        {
            throw new DomainRuleException("BOOKING_COMMENT", reject ? "Say why the booking is rejected." : "Say what needs to change.");
        }

        SalesBooking booking = await bookings.VisibleAsync(id, tracked: true, cancellationToken);
        if (reject)
        {
            booking.Reject(currentUser.EmployeeId, body.Comment, Now);
        }
        else
        {
            booking.Return(currentUser.EmployeeId, body.Comment, Now);
        }

        await NotifyDecisionAsync(booking, reject ? "rejected" : "returned for changes", body.Comment, cancellationToken);
        await dbContext.SaveChangesAsync(cancellationToken);
        return await bookings.ViewAsync(booking, cancellationToken);
    }

    // ----- Internals ----------------------------------------------------------------------------

    private async Task<Guid> ProvideCustomerAsync(SalesBooking booking, BookingSetup setup, CancellationToken cancellationToken)
    {
        List<NewCustomerContact> contacts =
        [
            .. booking.Contacts.Select((contact, index) => new NewCustomerContact(
                contact.Salutation, contact.Name, contact.JobTitle, contact.Email, contact.RelationshipCode, contact.StakeholderRoleCode,
                IsPrimary: contact.RelationshipCode == "DELIVERY_SPOC" && booking.Contacts.ToList().FindIndex(one => one.RelationshipCode == "DELIVERY_SPOC") == index)),
        ];

        if (booking.ExistingClientId is { } existing)
        {
            if (setup.CustomerEdits is { } edits)
            {
                CustomerProfileView profile = await customers.GetProfileAsync(existing, cancellationToken) ?? throw new NotFoundException("Client", existing);
                await customers.UpdateProfileAsync(existing, ToNewCustomer(edits, profile.Code, setup, booking, profile), cancellationToken);
            }

            await customers.AddContactsAsync(existing, contacts, cancellationToken);
            return existing;
        }

        BookingCustomer customer = setup.CustomerEdits ?? booking.Customer ?? throw new DomainRuleException("BOOKING_CUSTOMER", "The booking has no customer details.");
        string code = setup.CustomerCode!.Trim().ToUpperInvariant();
        if (await customers.CodeInUseAsync(code, cancellationToken))
        {
            throw new DomainRuleException("BOOKING_CUSTOMER_CODE", $"Another customer already uses the code {code}.");
        }

        return await customers.CreateAsync(ToNewCustomer(customer, code, setup, booking, profile: null), contacts, cancellationToken);
    }

    private static NewCustomer ToNewCustomer(BookingCustomer c, string code, BookingSetup setup, SalesBooking booking, CustomerProfileView? profile)
        => new(
            code, c.Name, c.Website, c.GeographyCode, c.DomainCode, c.SubDomainCode, c.LeadSourceCode, c.LeadProcessingCode, c.Address, c.City, c.StateCode,
            c.PostalCode, c.CountryCode, c.Phone, c.NewsletterOptOut,
            setup.CustomerSince ?? profile?.CustomerSince ?? booking.BookingDate,
            setup.AccountManagerEmployeeId ?? profile?.AccountManagerEmployeeId ?? booking.OwnerEmployeeId,
            setup.BillingCompanyId ?? booking.ContractCompanyId ?? profile?.BillingCompanyId,
            booking.PartnerId ?? profile?.PartnerId,
            profile?.Currency ?? booking.Currency,
            profile?.PaymentTermDays ?? booking.PaymentTermDays);

    /// <summary>The project manager (and, for a new project, the account manager); the other roles are left as they are, for the project manager to fill.</summary>
    private static ProjectTeam Team(BookingSetup setup, Guid? accountManager)
        => new(setup.Team.ProjectManagerEmployeeId, null, accountManager, null, null, null);

    /// <summary>When the milestone's invoice falls due: its own date, else the booking date, project start or project end by its rule.</summary>
    internal static DateOnly DueDateOf(SalesBooking booking, BookingMilestone milestone)
        => milestone.DueDate ?? milestone.DueRule switch
        {
            MilestoneDueRule.Immediate => booking.BookingDate,
            MilestoneDueRule.MilestoneStart => booking.StartDate ?? booking.BookingDate,
            _ => booking.EndDate ?? booking.BookingDate,
        };

    private async Task<BookingSetup> SuggestAsync(SalesBooking booking, CancellationToken cancellationToken)
    {
        BookingTeam team = new(ProjectManagerEmployeeId: null);
        if (booking.ExistingClientId is { } client && booking.ExistingProjectId is { } projectId
            && (await projects.OpenForClientAsync(client, cancellationToken)).FirstOrDefault(project => project.Id == projectId) is { } project)
        {
            team = new BookingTeam(project.Team.ProjectManagerEmployeeId);
        }

        CustomerProfileView? profile = booking.ExistingClientId is { } existing ? await customers.GetProfileAsync(existing, cancellationToken) : null;
        string? customerCode = booking.ExistingClientId is null
            ? booking.Customer?.Code ?? await SuggestCustomerCodeAsync(booking.CustomerName, cancellationToken)
            : profile?.Code;
        return new BookingSetup(
            customerCode,
            CustomerEdits: null,
            profile?.AccountManagerEmployeeId ?? booking.OwnerEmployeeId,
            booking.ContractCompanyId ?? profile?.BillingCompanyId,
            profile?.CustomerSince ?? booking.BookingDate,
            booking.ExistingProjectId is null ? await projects.NextCodeAsync(cancellationToken) : null,
            booking.ProjectTitle,
            booking.BusinessUnitId,
            booking.DepartmentId,
            ServiceTypeCode: null,
            CategoryCode: "DELIVERY",
            TechStackCodes: [],
            SubTechStackCodes: [],
            team);
    }

    /// <summary>Up to six letters of the name, made unique with a number when taken.</summary>
    private async Task<string> SuggestCustomerCodeAsync(string name, CancellationToken cancellationToken)
    {
        string letters = new([.. name.ToUpperInvariant().Where(char.IsAsciiLetterOrDigit).Take(6)]);
        string stem = letters.Length == 0 ? "CUST" : letters;
        string code = stem;
        for (int suffix = 2; await customers.CodeInUseAsync(code, cancellationToken) && suffix < 100; suffix++)
        {
            code = $"{stem}{suffix}";
        }

        return code;
    }

    private async Task<IReadOnlyList<string>> SetupProblemsAsync(SalesBooking booking, BookingSetup setup, CancellationToken cancellationToken)
    {
        var problems = new List<string>();
        if (booking.ExistingClientId is null)
        {
            if (string.IsNullOrWhiteSpace(setup.CustomerCode))
            {
                problems.Add("Give the new customer a code");
            }
            else if (await customers.CodeInUseAsync(setup.CustomerCode, cancellationToken))
            {
                problems.Add($"The customer code {setup.CustomerCode.Trim().ToUpperInvariant()} is already used");
            }
        }

        if (booking.ExistingProjectId is null)
        {
            if (setup.DepartmentId is null)
            {
                problems.Add("Choose the project's department");
            }

            if (string.IsNullOrWhiteSpace(setup.CategoryCode))
            {
                problems.Add("Choose the project category");
            }

            if (!string.IsNullOrWhiteSpace(setup.ProjectCode) && await projects.CodeInUseAsync(setup.ProjectCode, cancellationToken))
            {
                problems.Add($"The project code {setup.ProjectCode.Trim().ToUpperInvariant()} is already used");
            }
        }

        if (setup.Team.ProjectManagerEmployeeId is null)
        {
            problems.Add("Choose the project manager");
        }

        return problems;
    }

    private async Task ValidateSetupAsync(BookingSetup setup, CancellationToken cancellationToken)
    {
        async Task CheckAsync(string list, IEnumerable<string?> codes, string label)
        {
            foreach (string code in codes.OfType<string>().Where(code => code.Length > 0))
            {
                if (!await masterData.IsValidAsync(list, code, cancellationToken))
                {
                    throw new DomainRuleException("BOOKING_CODE_INVALID", $"'{code}' is not a {label} this organisation uses.");
                }
            }
        }

        await CheckAsync(LookupLists.ProjectCategory, [setup.CategoryCode], "project category");
        await CheckAsync(LookupLists.ProjectServiceType, [setup.ServiceTypeCode], "project type");
        await CheckAsync(LookupLists.TechStack, setup.TechStackCodes, "technology stack");
        await CheckAsync(LookupLists.SubTechStack, setup.SubTechStackCodes, "sub technology stack");
        Guid?[] people = [setup.AccountManagerEmployeeId, setup.Team.ProjectManagerEmployeeId];
        foreach (Guid person in people.OfType<Guid>().Distinct())
        {
            if (!await employees.IsActiveAsync(person, cancellationToken))
            {
                throw new DomainRuleException("BOOKING_TEAM_INVALID", "Everyone named in the set-up must be an active employee.");
            }
        }
    }

    private async Task NotifyDecisionAsync(SalesBooking booking, string decision, string? comment, CancellationToken cancellationToken)
    {
        string? approver = currentUser.EmployeeId is { } me ? await NameOfAsync(me, cancellationToken) : null;
        await notifier.NotifyAsync(new NotificationRequest(
            NotificationTemplates.BookingDecided,
            [new NotificationRecipient(EmployeeId: booking.OwnerEmployeeId)],
            new Dictionary<string, string>
            {
                ["reference"] = booking.Reference,
                ["customer"] = booking.CustomerName,
                ["decision"] = decision,
                ["approverName"] = approver ?? "the approver",
                ["comment"] = string.IsNullOrWhiteSpace(comment) ? string.Empty : $"Comment: {comment.Trim()}",
            },
            $"/sales/bookings/{booking.Id}"), cancellationToken);
    }

    /// <summary>Tells the project manager the project is theirs.</summary>
    private async Task NotifyProjectManagerAsync(SalesBooking booking, BookingSetup setup, string? projectCode, CancellationToken cancellationToken)
    {
        if (setup.Team.ProjectManagerEmployeeId is not { } manager)
        {
            return;
        }

        await notifier.NotifyAsync(new NotificationRequest(
            NotificationTemplates.ProjectAssigned,
            [new NotificationRecipient(EmployeeId: manager)],
            new Dictionary<string, string>
            {
                ["role"] = "project manager",
                ["project"] = setup.ProjectTitle ?? booking.ProjectTitle,
                ["code"] = projectCode ?? string.Empty,
                ["customer"] = booking.CustomerName,
                ["reference"] = booking.Reference,
            },
            booking.ProjectId is { } projectId ? $"/projects/{projectId}" : null), cancellationToken);
    }

    private async Task<string?> NameOfAsync(Guid employeeId, CancellationToken cancellationToken)
    {
        IReadOnlyList<EmployeeSummary> people = await employees.GetManyAsync([employeeId], cancellationToken);
        return people.Count > 0 ? people[0].DisplayName : null;
    }

    private static string? Blank(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}
