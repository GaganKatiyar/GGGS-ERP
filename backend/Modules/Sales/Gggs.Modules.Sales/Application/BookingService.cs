using Gggs.BuildingBlocks.Application;
using Gggs.BuildingBlocks.Domain.Exceptions;
using Gggs.BuildingBlocks.Files;
using Gggs.BuildingBlocks.Installation;
using Gggs.BuildingBlocks.Security;
using Gggs.Data;
using Gggs.Modules.Client.Contracts;
using Gggs.Modules.Crm.Contracts;
using Gggs.Modules.Employee.Contracts;
using Gggs.Modules.Identity.Contracts;
using Gggs.Modules.MasterData.Contracts;
using Gggs.Modules.Notification.Contracts;
using Gggs.Modules.Organization.Contracts;
using Gggs.Modules.Project.Contracts;
using Gggs.Modules.ProjectFinancials.Contracts;
using Gggs.Modules.Sales.Domain;
using Gggs.Modules.Sales.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace Gggs.Modules.Sales.Application;

/// <summary>Bookings as sales records them: the list with totals, one booking, saving, submitting and files.</summary>
internal sealed class BookingService(
    AppDbContext dbContext,
    FormFieldService formFields,
    ICustomerProvisioning customers,
    IClientDirectory clientDirectory,
    IProjectProvisioning projectProvisioning,
    IProjectFinanceSetup finance,
    ICurrencyRates rates,
    IMasterDataLookup masterData,
    IOrgStructure org,
    IEmployeeDirectory employees,
    IUserAccounts accounts,
    INotifier notifier,
    IPermissionProvider permissions,
    ICurrentUser currentUser,
    IFileStorage fileStorage,
    IOrganisationClock clock,
    TimeProvider timeProvider,
    ICrmDealLinks crmDeals)
{
    public const long MaxFileBytes = 15 * 1024 * 1024;
    public const int MaxFiles = 40;

    private DateTime Now => timeProvider.GetUtcNow().UtcDateTime;

    private Guid? Me => currentUser.EmployeeId;

    /// <summary>
    /// Whether the signed-in user is one of the booking's sales owners: its account owner or supporting owner, or the
    /// person who recorded it (someone booking on behalf of a colleague keeps editing and submitting it).
    /// </summary>
    private bool Owns(SalesBooking booking)
        => (Me is { } me && (booking.OwnerEmployeeId == me || booking.SupportingOwnerEmployeeId == me))
            || (currentUser.UserId != Guid.Empty && booking.CreatedBy == currentUser.UserId);

    // ----- List ---------------------------------------------------------------------------------

    /// <summary>The bookings the signed-in user may see: everyone's with view-all or approve, else their own.</summary>
    private IQueryable<SalesBooking> Scoped(IQueryable<SalesBooking> rows, PermissionSet granted)
    {
        if (SeesAll(granted))
        {
            return rows;
        }

        Guid me = Me ?? Guid.Empty;
        Guid user = currentUser.UserId;
        return rows.Where(booking => booking.OwnerEmployeeId == me || booking.SupportingOwnerEmployeeId == me || booking.CreatedBy == user);
    }

    /// <summary>The visible bookings in these statuses, for other sales screens (billing milestones).</summary>
    internal async Task<List<SalesBooking>> VisibleInAsync(IReadOnlyCollection<BookingStatus> statuses, CancellationToken cancellationToken)
    {
        PermissionSet granted = await permissions.GetCurrentAsync(cancellationToken);
        return await Scoped(dbContext.SalesBookings.AsNoTracking(), granted)
            .Where(booking => statuses.Contains(booking.Status))
            .OrderBy(booking => booking.Reference)
            .Take(2000)
            .ToListAsync(cancellationToken);
    }

    public async Task<BookingList> ListAsync(BookingQuery query, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        PermissionSet granted = await permissions.GetCurrentAsync(cancellationToken);
        IQueryable<SalesBooking> rows = Scoped(dbContext.SalesBookings.AsNoTracking(), granted);

        if (!string.IsNullOrWhiteSpace(query.Search))
        {
            string term = query.Search.Trim();
            rows = rows.Where(booking => booking.Reference.Contains(term) || booking.CustomerName.Contains(term) || booking.ProjectTitle.Contains(term));
        }

        if (query.Status is { } status)
        {
            rows = rows.Where(booking => booking.Status == status);
        }

        if (query.Model is { } model)
        {
            rows = rows.Where(booking => booking.Model == model);
        }

        if (query.OwnerEmployeeId is { } owner)
        {
            rows = rows.Where(booking => booking.OwnerEmployeeId == owner);
        }

        if (query.FiscalYear is { } year)
        {
            rows = rows.Where(booking => booking.FiscalYear == year);
        }

        if (query.Quarter is { } quarter)
        {
            rows = rows.Where(booking => booking.Quarter == quarter);
        }

        rows = query.Category?.ToUpperInvariant() switch
        {
            "NN" => rows.Where(booking => booking.ExistingClientId == null),
            "EN" => rows.Where(booking => booking.ExistingClientId != null && booking.ExistingProjectId == null),
            "EE" => rows.Where(booking => booking.ExistingProjectId != null),
            _ => rows,
        };

        if (!string.IsNullOrWhiteSpace(query.TypeCode))
        {
            string type = query.TypeCode.Trim().ToUpperInvariant();
            rows = rows.Where(booking => booking.TypeCode == type);
        }

        if (query.DepartmentId is { } department)
        {
            rows = rows.Where(booking => booking.DepartmentId == department);
        }

        if (query.PartnerId is { } partner)
        {
            rows = rows.Where(booking => booking.PartnerId == partner);
        }

        if (!string.IsNullOrWhiteSpace(query.Customer))
        {
            string name = query.Customer.Trim();
            rows = rows.Where(booking => booking.CustomerName.Contains(name));
        }

        if (query.From is { } from)
        {
            rows = rows.Where(booking => booking.BookingDate >= from);
        }

        if (query.To is { } to)
        {
            rows = rows.Where(booking => booking.BookingDate <= to);
        }

        if (query.View == "pending")
        {
            rows = rows.Where(booking => booking.Status == BookingStatus.Submitted);
        }
        else if (query.View == "mine")
        {
            Guid me = Me ?? Guid.Empty;
            Guid user = currentUser.UserId;
            rows = rows.Where(booking => booking.OwnerEmployeeId == me || booking.SupportingOwnerEmployeeId == me || booking.CreatedBy == user);
        }

        List<SalesBooking> bookings = await rows.OrderByDescending(booking => booking.BookingDate).ThenByDescending(booking => booking.Reference).Take(1000).ToListAsync(cancellationToken);
        List<BookingListItem> items = await ToItemsAsync(bookings, granted, cancellationToken);

        if (query.View == "in-hand")
        {
            items = [.. items.Where(item => item.Status == BookingStatus.Approved && item.InHand > 0)];
        }

        if (query.MinUsd is { } minimum)
        {
            items = [.. items.Where(item => (item.BookedUsd ?? 0m) >= minimum)];
        }

        List<BookingListItem> approved = [.. items.Where(item => item.Status == BookingStatus.Approved)];
        int pending = items.Count(item => item.Status == BookingStatus.Submitted);
        BookingTotals Totals(Func<BookingListItem, decimal?> booked, Func<BookingListItem, decimal?> invoiced)
        {
            decimal b = approved.Sum(item => booked(item) ?? 0m), i = approved.Sum(item => invoiced(item) ?? 0m);
            return new BookingTotals(b, i, b - i, pending);
        }

        return new BookingList(
            items,
            Totals(item => item.BookedUsd, item => item.InvoicedUsd),
            Totals(item => item.BookedInr, item => item.InvoicedInr),
            items.Count(item => item.BookedUsd is null || item.BookedInr is null));
    }

    private async Task<List<BookingListItem>> ToItemsAsync(List<SalesBooking> bookings, PermissionSet granted, CancellationToken cancellationToken)
    {
        if (bookings.Count == 0)
        {
            return [];
        }

        Dictionary<Guid, string> people = (await employees.GetManyAsync(bookings.Select(booking => booking.OwnerEmployeeId).Distinct(), cancellationToken))
            .ToDictionary(person => person.Id, person => person.DisplayName);
        IReadOnlyDictionary<Guid, string> departments = await org.GetNamesAsync(OrgUnitKind.Department, bookings.Select(booking => booking.DepartmentId).OfType<Guid>().Distinct(), cancellationToken);
        Dictionary<Guid, string> partners = (await customers.PartnersAsync(cancellationToken)).ToDictionary(partner => partner.Id, partner => partner.Name);
        IReadOnlyDictionary<string, string> types = await masterData.GetLabelsAsync(LookupLists.BookingType, bookings.Select(booking => booking.TypeCode).Distinct(), cancellationToken);
        List<Guid> projectIds = [.. bookings.Select(booking => booking.ProjectId).OfType<Guid>().Distinct()];
        IReadOnlyList<InvoiceFact> invoices = projectIds.Count == 0 ? [] : await finance.InvoicesAsync(projectIds, cancellationToken);
        var converter = new Converter(rates);

        var items = new List<BookingListItem>(bookings.Count);
        foreach (SalesBooking booking in bookings)
        {
            decimal invoiced = InvoicedFor(booking, invoices);
            decimal? usd = booking.ValueUsd ?? await converter.ConvertAsync(booking.BookedValue, booking.Currency, "USD", booking.BookingDate, cancellationToken);
            decimal? inr = booking.ValueInr ?? await converter.ConvertAsync(booking.BookedValue, booking.Currency, "INR", booking.BookingDate, cancellationToken);
            decimal? Share(decimal? total) => total is null || booking.BookedValue == 0 ? (invoiced == 0 ? 0m : null) : decimal.Round(total.Value * invoiced / booking.BookedValue, 2);
            items.Add(new BookingListItem(
                booking.Id, booking.Reference, booking.BookingDate, booking.FiscalYear, booking.Quarter, booking.TypeCode, types.GetValueOrDefault(booking.TypeCode),
                booking.Status, booking.Category, booking.OwnerEmployeeId, people.GetValueOrDefault(booking.OwnerEmployeeId),
                booking.PartnerId, booking.PartnerId is { } partner ? partners.GetValueOrDefault(partner) : null,
                booking.CustomerName, booking.ClientId, booking.ProjectTitle, booking.ProjectId,
                booking.DepartmentId, booking.DepartmentId is { } department ? departments.GetValueOrDefault(department) : null,
                booking.Model, booking.Currency, booking.BookedValue, invoiced,
                booking.Status == BookingStatus.Approved ? Math.Max(0m, booking.BookedValue - invoiced) : 0m,
                usd, inr, Share(usd), Share(inr), booking.SubmittedOn, booking.DecidedOn, CanDelete(booking, granted)));
        }

        return items;
    }

    /// <summary>Invoices on the booking's own milestones; for T&amp;M also period invoices of its project within its dates.</summary>
    internal static decimal InvoicedFor(SalesBooking booking, IReadOnlyList<InvoiceFact> invoices)
    {
        if (booking.ProjectId is not { } projectId)
        {
            return 0m;
        }

        HashSet<Guid> milestones = [.. booking.Milestones.Select(milestone => milestone.ProjectMilestoneId).OfType<Guid>()];
        decimal total = invoices.Where(invoice => invoice.ProjectId == projectId && invoice.MilestoneId is { } id && milestones.Contains(id)).Sum(invoice => invoice.Amount);
        if (booking.Model == EngagementModel.TimeAndMaterial && booking.StartDate is { } start && booking.EndDate is { } end)
        {
            total += invoices
                .Where(invoice => invoice.ProjectId == projectId && invoice.MilestoneId is null)
                .Where(invoice => (invoice.PeriodFrom ?? invoice.InvoiceDate) >= start && (invoice.PeriodFrom ?? invoice.InvoiceDate) <= end)
                .Sum(invoice => invoice.Amount);
        }

        return total;
    }

    // ----- One booking --------------------------------------------------------------------------

    public async Task<BookingView> GetAsync(Guid id, CancellationToken cancellationToken)
        => await ViewAsync(await VisibleAsync(id, tracked: false, cancellationToken), cancellationToken);

    internal async Task<BookingView> ViewAsync(SalesBooking booking, CancellationToken cancellationToken)
    {
        PermissionSet granted = await permissions.GetCurrentAsync(cancellationToken);
        bool approver = granted.Has(Permissions.Sales.BookingApprove);
        bool owner = Owns(booking);
        bool ownerEditable = owner && booking.Status is BookingStatus.Draft or BookingStatus.Returned;
        bool approverEditable = approver && booking.Status == BookingStatus.Submitted;

        Dictionary<Guid, string> names = (await employees.GetManyAsync(
                new[] { booking.OwnerEmployeeId, booking.SupportingOwnerEmployeeId, booking.DeciderEmployeeId }.OfType<Guid>().Distinct(), cancellationToken))
            .ToDictionary(person => person.Id, person => person.DisplayName);
        List<BookingAttachment> files = await dbContext.BookingAttachments.AsNoTracking().Where(file => file.BookingId == booking.Id).OrderBy(file => file.CreatedDate).ToListAsync(cancellationToken);
        Dictionary<Guid, string> uploaders = (await employees.GetManyAsync(files.Select(file => file.UploadedByEmployeeId).OfType<Guid>().Distinct(), cancellationToken))
            .ToDictionary(person => person.Id, person => person.DisplayName);

        CustomerProfileView? existingCustomer = booking.ExistingClientId is { } clientId ? await customers.GetProfileAsync(clientId, cancellationToken) : null;
        CustomerProjectOption? existingProject = booking.ExistingClientId is { } client && booking.ExistingProjectId is { } projectId
            ? (await projectProvisioning.OpenForClientAsync(client, cancellationToken)).FirstOrDefault(project => project.Id == projectId)
            : null;

        IReadOnlyList<string> problems = booking.IsLocked ? [] : await ProblemsAsync(booking, files, cancellationToken);
        var detail = new BookingDetail(
            booking.Id, booking.Reference, booking.Status, booking.Category, booking.BookingDate, booking.FiscalYear, booking.Quarter, booking.TypeCode,
            booking.OwnerEmployeeId, names.GetValueOrDefault(booking.OwnerEmployeeId),
            booking.SupportingOwnerEmployeeId, booking.SupportingOwnerEmployeeId is { } supporting ? names.GetValueOrDefault(supporting) : null,
            booking.PartnerId, booking.ContractCompanyId, booking.ExistingClientId, booking.ClientId, booking.CustomerName, booking.Customer, booking.Contacts,
            booking.ExistingProjectId, booking.ProjectId, booking.ProjectTitle, booking.StartDate, booking.EndDate, booking.PoNumber, booking.PoDate,
            booking.DepartmentId, booking.Model, booking.DeliveryLocationCode, booking.Offerings, booking.Currency, booking.PaymentTermDays,
            booking.BookedValue, booking.BudgetedHours, booking.BillingPeriod, booking.Milestones, booking.Rates, booking.NotesToDelivery, booking.NotesToAccounts,
            booking.CustomValues, approver ? booking.Setup : null, booking.SubmittedOn, booking.DecidedOn,
            booking.DeciderEmployeeId is { } decider ? names.GetValueOrDefault(decider) : null, booking.DecisionComment, booking.ValueUsd, booking.ValueInr);

        return new BookingView(
            detail,
            [.. files.Select(file => new BookingAttachmentItem(
                file.Id, file.Purpose, file.DocumentTypeCode, file.FileName, file.ContentType, file.SizeBytes,
                file.UploadedByEmployeeId is { } by ? uploaders.GetValueOrDefault(by) : null, file.CreatedDate))],
            new BookingAbilities(
                Edit: ownerEditable || approverEditable,
                Submit: ownerEditable,
                Withdraw: owner && booking.Status == BookingStatus.Submitted,
                Delete: CanDelete(booking, granted),
                Review: approverEditable,
                Attach: ownerEditable || approverEditable),
            problems,
            existingCustomer,
            existingProject);
    }

    /// <summary>Everything missing before submitting: the booking's own rules, the form's required fields, and the documents.</summary>
    internal async Task<IReadOnlyList<string>> ProblemsAsync(SalesBooking booking, IReadOnlyList<BookingAttachment> files, CancellationToken cancellationToken)
    {
        var problems = new List<string>(booking.Problems());
        List<FormField> fields = await formFields.LoadAsync(cancellationToken);
        bool Asked(string key) => fields.FirstOrDefault(field => field.Key == key) is { Visible: true, Required: true, IsRemoved: false };
        BookingCustomer? customer = booking.ExistingClientId is null ? booking.Customer : null;

        void Need(string key, bool present, string message)
        {
            if (Asked(key) && !present)
            {
                problems.Add(message);
            }
        }

        if (customer is not null)
        {
            Need("customer.code", !string.IsNullOrWhiteSpace(customer.Code), "Give the customer a code");
            Need("customer.website", !string.IsNullOrWhiteSpace(customer.Website), "Fill in the customer's website");
            Need("customer.subDomain", !string.IsNullOrWhiteSpace(customer.SubDomainCode), "Choose the customer's sub domain");
            Need("customer.leadSource", !string.IsNullOrWhiteSpace(customer.LeadSourceCode), "Choose the lead source");
            Need("customer.leadProcessing", !string.IsNullOrWhiteSpace(customer.LeadProcessingCode), "Choose the lead processing type");
            Need("customer.phone", !string.IsNullOrWhiteSpace(customer.Phone), "Fill in the customer's phone");
        }

        Need("team.supporting", booking.SupportingOwnerEmployeeId is not null, "Choose the supporting sales owner");
        Need("project.po", !string.IsNullOrWhiteSpace(booking.PoNumber), "Fill in the PO number");
        Need("project.location", !string.IsNullOrWhiteSpace(booking.DeliveryLocationCode), "Choose the delivery location");
        Need("project.offering", booking.Offerings.Count > 0, "Pick at least one offering");
        Need("billing.hours", booking.Model != EngagementModel.FixedPrice || booking.BudgetedHours > 0, "Enter the budgeted hours");
        Need("notes.delivery", !string.IsNullOrWhiteSpace(booking.NotesToDelivery), "Add the notes to delivery");
        Need("notes.accounts", !string.IsNullOrWhiteSpace(booking.NotesToAccounts), "Add the notes to accounts");
        Need("documents.delivery", files.Any(file => file.Purpose == AttachmentPurpose.Delivery), "Attach the documents for delivery");

        List<BookingAttachment> contracts = [.. files.Where(file => file.Purpose == AttachmentPurpose.Contract)];
        if (booking.ExistingClientId is null && !contracts.Any(file => file.DocumentTypeCode == "MSA"))
        {
            problems.Add("Attach the MSA (required for a new customer)");
        }
        else if (contracts.Count == 0)
        {
            problems.Add("Attach the signed contract");
        }

        IReadOnlyDictionary<string, string> values = booking.CustomValues;
        foreach (FormField field in fields.Where(field => field.Kind == FormFieldKind.Custom && field.Visible && field.Required && !field.IsRemoved))
        {
            if (!values.ContainsKey(field.Key))
            {
                problems.Add($"Fill in {field.Label}");
            }
        }

        return problems;
    }

    // ----- Save, submit, withdraw ---------------------------------------------------------------

    public async Task<BookingView> SaveAsync(Guid? id, BookingBody body, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(body);
        PermissionSet granted = await permissions.GetCurrentAsync(cancellationToken);
        bool approver = granted.Has(Permissions.Sales.BookingApprove);

        // The booking date is the day it was first saved, in the organisation's time zone; edits keep it.
        SalesBooking? existing = id is { } bookingId ? await VisibleAsync(bookingId, tracked: true, cancellationToken) : null;
        DateOnly bookingDate = existing is { BookingDate: var saved } && saved != default ? saved : await clock.TodayAsync(cancellationToken);
        BookingDraft draft = await ValidateAsync(body, bookingDate, cancellationToken);
        string? existingName = draft.ExistingClientId is { } clientId
            ? (await clientDirectory.GetAsync(clientId, cancellationToken))?.Name ?? throw new DomainRuleException("BOOKING_CUSTOMER_UNKNOWN", "The customer does not exist.")
            : null;

        SalesBooking booking;
        if (existing is not null)
        {
            booking = existing;
            bool owner = Owns(booking);
            if (!owner && !(approver && booking.Status == BookingStatus.Submitted))
            {
                throw new ForbiddenException("BOOKING_NOT_OWNER", "Only the booking's sales owner can change it.");
            }

            bool undated = booking.BookingDate == default;
            booking.Edit(draft, asApprover: approver && booking.Status == BookingStatus.Submitted);
            if (undated)
            {
                // Saved once without a date (year 0): number it again under the year it now belongs to.
                booking.Renumber(await NextReferenceAsync(draft.BookingDate, existingName ?? booking.CustomerName, cancellationToken));
            }
        }
        else
        {
            if (!granted.Has(Permissions.Sales.BookingCreate))
            {
                throw new ForbiddenException("BOOKING_CREATE", "You cannot record bookings.");
            }

            string name = existingName ?? draft.Customer?.Name ?? "New customer";
            booking = SalesBooking.Create(await NextReferenceAsync(draft.BookingDate, name, cancellationToken), draft);
            dbContext.SalesBookings.Add(booking);
        }

        if (existingName is not null)
        {
            booking.NameCustomer(existingName);
        }

        // A booking raised from a won CRM deal: the deal points at it, and at the customer and project once approved.
        if (existing is null && body.SourceDealId is { } dealId)
        {
            await crmDeals.BookingRecordedAsync(dealId, booking.Id, booking.Reference, cancellationToken);
        }

        await dbContext.SaveChangesAsync(cancellationToken);
        return await ViewAsync(booking, cancellationToken);
    }

    public async Task<BookingView> SubmitAsync(Guid id, CancellationToken cancellationToken)
    {
        SalesBooking booking = await OwnAsync(id, cancellationToken);
        List<BookingAttachment> files = await dbContext.BookingAttachments.AsNoTracking().Where(file => file.BookingId == id).ToListAsync(cancellationToken);
        IReadOnlyList<string> problems = await ProblemsAsync(booking, files, cancellationToken);
        if (problems.Count > 0)
        {
            throw new DomainRuleException("BOOKING_INCOMPLETE", "Before submitting: " + string.Join("; ", problems) + ".");
        }

        booking.Submit(Now);

        // The notifier only adds its rows; they are saved with the submission.
        await NotifyApproversAsync(booking, cancellationToken);
        await dbContext.SaveChangesAsync(cancellationToken);
        return await ViewAsync(booking, cancellationToken);
    }

    public async Task<BookingView> WithdrawAsync(Guid id, CancellationToken cancellationToken)
    {
        SalesBooking booking = await OwnAsync(id, cancellationToken);
        booking.Withdraw();
        await dbContext.SaveChangesAsync(cancellationToken);
        return await ViewAsync(booking, cancellationToken);
    }

    public async Task DeleteAsync(Guid id, CancellationToken cancellationToken)
    {
        // Only a draft goes: once submitted it is on the approval trail. An organisation administrator deletes any
        // draft; a sales owner only their own.
        SalesBooking booking = await VisibleAsync(id, tracked: true, cancellationToken);
        if (booking.Status != BookingStatus.Draft)
        {
            throw new DomainRuleException("BOOKING_NOT_DRAFT", "Only a draft booking can be deleted.");
        }

        if (!CanDelete(booking, await permissions.GetCurrentAsync(cancellationToken)))
        {
            throw new ForbiddenException("BOOKING_NOT_OWNER", "Only the draft's own sales owner or a tenant administrator can delete it.");
        }

        List<BookingAttachment> files = await dbContext.BookingAttachments.Where(file => file.BookingId == id).ToListAsync(cancellationToken);
        dbContext.BookingAttachments.RemoveRange(files);
        dbContext.SalesBookings.Remove(booking);
        await dbContext.SaveChangesAsync(cancellationToken);
    }

    // ----- Files --------------------------------------------------------------------------------

    public async Task<BookingAttachmentItem> AttachAsync(Guid id, AttachmentPurpose purpose, string? documentTypeCode, IncomingBookingFile file, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(file);
        SalesBooking booking = await EditableAsync(id, cancellationToken);
        if (purpose == AttachmentPurpose.Contract
            && (string.IsNullOrWhiteSpace(documentTypeCode) || !await masterData.IsValidAsync(LookupLists.BookingDocumentType, documentTypeCode, cancellationToken)))
        {
            throw new DomainRuleException("BOOKING_DOCUMENT_TYPE", "Say what kind of contract the file is.");
        }

        if (file.Length is <= 0 or > MaxFileBytes)
        {
            throw new DomainRuleException("BOOKING_FILE_SIZE", "Attach a file of up to 15 MB.");
        }

        if (await dbContext.BookingAttachments.CountAsync(row => row.BookingId == id, cancellationToken) >= MaxFiles)
        {
            throw new DomainRuleException("BOOKING_FILE_COUNT", $"A booking holds at most {MaxFiles} files.");
        }

        byte[] head = new byte[8];
        await using (Stream peek = file.Open())
        {
            int read = await peek.ReadAtLeastAsync(head, head.Length, throwOnEndOfStream: false, cancellationToken);
            head = head[..read];
        }

        string fileName = Path.GetFileName(file.FileName);
        string contentType = FileKinds.ContentTypeOf(head, fileName)
            ?? throw new DomainRuleException("BOOKING_FILE_TYPE", "Attach a PDF, Word, Excel, PowerPoint, email or image file.");
        Guid attachmentId = Guid.CreateVersion7();
        StoredFile stored;
        await using (Stream content = file.Open())
        {
            stored = await fileStorage.SaveAsync(new FileToStore { Content = content, RelativeKey = $"sales/{booking.Id:N}/{attachmentId:N}", ContentType = contentType }, cancellationToken);
        }

        var attachment = BookingAttachment.Create(attachmentId, booking.Id, purpose, documentTypeCode, string.IsNullOrWhiteSpace(fileName) ? "file" : fileName, contentType, stored.SizeBytes, stored.StorageKey, Me);
        dbContext.BookingAttachments.Add(attachment);
        try
        {
            await dbContext.SaveChangesAsync(cancellationToken);
        }
        catch
        {
            await fileStorage.DeleteAsync(stored.StorageKey, CancellationToken.None);
            throw;
        }

        string? uploader = Me is { } me ? await NameOfAsync(me, cancellationToken) : null;
        return new BookingAttachmentItem(attachment.Id, attachment.Purpose, attachment.DocumentTypeCode, attachment.FileName, attachment.ContentType, attachment.SizeBytes, uploader, Now);
    }

    public async Task RemoveAttachmentAsync(Guid id, Guid attachmentId, CancellationToken cancellationToken)
    {
        await EditableAsync(id, cancellationToken);
        BookingAttachment file = await dbContext.BookingAttachments.FirstOrDefaultAsync(row => row.Id == attachmentId && row.BookingId == id, cancellationToken)
            ?? throw new NotFoundException(nameof(BookingAttachment), attachmentId);
        dbContext.BookingAttachments.Remove(file);
        await dbContext.SaveChangesAsync(cancellationToken);
    }

    public async Task<BookingFileContent> OpenAttachmentAsync(Guid id, Guid attachmentId, CancellationToken cancellationToken)
    {
        await VisibleAsync(id, tracked: false, cancellationToken);
        BookingAttachment file = await dbContext.BookingAttachments.AsNoTracking().FirstOrDefaultAsync(row => row.Id == attachmentId && row.BookingId == id, cancellationToken)
            ?? throw new NotFoundException(nameof(BookingAttachment), attachmentId);
        return new BookingFileContent(await fileStorage.OpenReadAsync(file.StorageKey, cancellationToken), file.ContentType, file.FileName);
    }

    // ----- Look-ups for the form ----------------------------------------------------------------

    public async Task<IReadOnlyList<CustomerOption>> CustomersAsync(CancellationToken cancellationToken)
        => [.. (await clientDirectory.ListActiveAsync(cancellationToken)).Select(client => new CustomerOption(client.Id, client.Code, client.Name))];

    public async Task<CustomerContext> CustomerAsync(Guid clientId, CancellationToken cancellationToken)
    {
        CustomerProfileView profile = await customers.GetProfileAsync(clientId, cancellationToken) ?? throw new NotFoundException("Client", clientId);
        return new CustomerContext(profile, await projectProvisioning.OpenForClientAsync(clientId, cancellationToken));
    }

    public Task<IReadOnlyList<PartnerOption>> PartnersAsync(CancellationToken cancellationToken) => customers.PartnersAsync(cancellationToken);

    public async Task<IReadOnlyList<CompanyOption>> CompaniesAsync(CancellationToken cancellationToken)
        => [.. (await org.CompaniesAsync(cancellationToken)).Select(company => new CompanyOption(company.Id, company.DisplayName))];

    // ----- Internals ----------------------------------------------------------------------------

    /// <summary>Only a draft can be deleted: by an organisation administrator, or by its own user (recorder, account owner or supporting owner).</summary>
    private bool CanDelete(SalesBooking booking, PermissionSet granted)
        => booking.Status == BookingStatus.Draft && (granted.Has(Permissions.Sales.BookingDelete) || Owns(booking));

    internal static bool SeesAll(PermissionSet granted) => granted.Has(Permissions.Sales.BookingViewAll) || granted.Has(Permissions.Sales.BookingApprove);

    internal async Task<SalesBooking> VisibleAsync(Guid id, bool tracked, CancellationToken cancellationToken)
    {
        IQueryable<SalesBooking> source = tracked ? dbContext.SalesBookings : dbContext.SalesBookings.AsNoTracking();
        SalesBooking booking = await source.FirstOrDefaultAsync(row => row.Id == id, cancellationToken) ?? throw new NotFoundException("Booking", id);
        if (!SeesAll(await permissions.GetCurrentAsync(cancellationToken)) && !Owns(booking))
        {
            throw new NotFoundException("Booking", id);
        }

        return booking;
    }

    private async Task<SalesBooking> OwnAsync(Guid id, CancellationToken cancellationToken)
    {
        SalesBooking booking = await VisibleAsync(id, tracked: true, cancellationToken);
        if (!Owns(booking))
        {
            throw new ForbiddenException("BOOKING_NOT_OWNER", "Only the booking's sales owner can do that.");
        }

        return booking;
    }

    /// <summary>Files can change while the owner can edit the booking, or while an approver reviews it.</summary>
    private async Task<SalesBooking> EditableAsync(Guid id, CancellationToken cancellationToken)
    {
        SalesBooking booking = await VisibleAsync(id, tracked: false, cancellationToken);
        bool owner = Owns(booking);
        bool approver = (await permissions.GetCurrentAsync(cancellationToken)).Has(Permissions.Sales.BookingApprove);
        if (!((owner && booking.Status is BookingStatus.Draft or BookingStatus.Returned) || (approver && booking.Status == BookingStatus.Submitted)))
        {
            throw new DomainRuleException("BOOKING_LOCKED", "The booking's files cannot change now.");
        }

        return booking;
    }

    private async Task<BookingDraft> ValidateAsync(BookingBody body, DateOnly bookingDate, CancellationToken cancellationToken)
    {
        Guid owner = body.OwnerEmployeeId ?? Me ?? throw new DomainRuleException("BOOKING_OWNER", "Choose the account owner.");
        foreach (Guid person in new[] { owner, body.SupportingOwnerEmployeeId ?? Guid.Empty }.Where(person => person != Guid.Empty).Distinct())
        {
            if (!await employees.IsActiveAsync(person, cancellationToken))
            {
                throw new DomainRuleException("BOOKING_OWNER", "The account owner and supporting owner must be active employees.");
            }
        }

        await CheckAsync(LookupLists.BookingType, body.TypeCode, "booking type", cancellationToken);
        await CheckAsync(LookupLists.Currency, body.Currency, "currency", cancellationToken);
        await CheckAsync(LookupLists.DeliveryLocation, body.DeliveryLocationCode, "delivery location", cancellationToken);
        foreach (string offering in body.OfferingCodes ?? [])
        {
            await CheckAsync(LookupLists.ProjectOffering, offering, "offering", cancellationToken);
        }

        if (body.ExistingClientId is null && body.Customer is { } customer)
        {
            await CheckAsync(LookupLists.CustomerGeography, customer.GeographyCode, "geography", cancellationToken);
            await CheckAsync(LookupLists.CustomerDomain, customer.DomainCode, "customer domain", cancellationToken);
            await CheckAsync(LookupLists.CustomerSubDomain, customer.SubDomainCode, "sub domain", cancellationToken);
            await CheckAsync(LookupLists.LeadSource, customer.LeadSourceCode, "lead source", cancellationToken);
            await CheckAsync(LookupLists.LeadProcessing, customer.LeadProcessingCode, "lead processing type", cancellationToken);
            await CheckAsync(LookupLists.Country, customer.CountryCode, "country", cancellationToken);
            await CheckAsync(LookupLists.State, customer.StateCode, "state", cancellationToken);
        }

        foreach (BookingContact contact in body.Contacts ?? [])
        {
            await CheckAsync(LookupLists.ContactRelationship, contact.RelationshipCode, "contact relationship", cancellationToken);
            await CheckAsync(LookupLists.StakeholderRole, contact.StakeholderRoleCode, "stakeholder role", cancellationToken);
        }

        if (body.ExistingProjectId is { } projectId && body.ExistingClientId is { } clientId
            && !(await projectProvisioning.OpenForClientAsync(clientId, cancellationToken)).Any(project => project.Id == projectId))
        {
            throw new DomainRuleException("BOOKING_PROJECT_UNKNOWN", "Choose an open project of this customer.");
        }

        // A department, not one of its functions (a function is a team inside a department).
        if (body.DepartmentId is { } department
            && !(await org.DepartmentsAsync(cancellationToken)).Any(row => row.Id == department && row.IsActive && row.ParentDepartmentId is null))
        {
            throw new DomainRuleException("BOOKING_DEPARTMENT_INVALID", "Choose an active department (not a function).");
        }

        if (body.PartnerId is { } partner && !(await customers.PartnersAsync(cancellationToken)).Any(row => row.Id == partner && row.IsActive))
        {
            throw new DomainRuleException("BOOKING_PARTNER_INVALID", "Choose an active partner.");
        }

        return new BookingDraft(
            bookingDate, body.TypeCode, owner, body.SupportingOwnerEmployeeId, body.PartnerId, body.ContractCompanyId, body.ExistingClientId,
            body.ExistingClientId is null ? body.Customer : null, body.Contacts ?? [], body.ExistingProjectId, body.ProjectTitle ?? string.Empty,
            body.StartDate, body.EndDate, body.PoNumber, body.PoDate, body.DepartmentId, body.Model, body.DeliveryLocationCode, body.OfferingCodes ?? [],
            body.Currency, body.PaymentTermDays, body.BookedValue, body.BudgetedHours, body.BillingPeriod, body.Milestones ?? [], body.Rates ?? [],
            body.NotesToDelivery, body.NotesToAccounts, body.CustomValues ?? new Dictionary<string, string>());
    }

    private async Task CheckAsync(string list, string? code, string label, CancellationToken cancellationToken)
    {
        if (!string.IsNullOrWhiteSpace(code) && !await masterData.IsValidAsync(list, code, cancellationToken))
        {
            throw new DomainRuleException("BOOKING_CODE_INVALID", $"'{code}' is not a {label} this organisation uses.");
        }
    }

    private async Task<string> NextReferenceAsync(DateOnly date, string customerName, CancellationToken cancellationToken)
    {
        int year = SalesBooking.FiscalPeriod(date).Year;
        List<string> references = await dbContext.SalesBookings.IgnoreQueryFilters([Gggs.BuildingBlocks.Persistence.QueryFilters.SoftDelete])
            .Where(booking => booking.FiscalYear == year)
            .Select(booking => booking.Reference)
            .ToListAsync(cancellationToken);
        int next = references.Select(reference => int.TryParse(reference[(reference.LastIndexOf('_') + 1)..], out int number) ? number : 0).DefaultIfEmpty(0).Max() + 1;
        return SalesBooking.ReferenceFor(date, customerName, next);
    }

    private async Task NotifyApproversAsync(SalesBooking booking, CancellationToken cancellationToken)
    {
        IReadOnlyList<Guid> approvers = await accounts.UserIdsWithPermissionAsync(Permissions.Sales.BookingApprove, cancellationToken);
        List<NotificationRecipient> recipients = [.. approvers.Where(user => user != currentUser.UserId).Select(user => new NotificationRecipient(UserId: user))];
        if (recipients.Count == 0)
        {
            return;
        }

        string? owner = await NameOfAsync(booking.OwnerEmployeeId, cancellationToken);
        await notifier.NotifyAsync(new NotificationRequest(
            NotificationTemplates.BookingSubmitted,
            recipients,
            new Dictionary<string, string>
            {
                ["reference"] = booking.Reference,
                ["ownerName"] = owner ?? "Sales",
                ["customer"] = booking.CustomerName,
                ["project"] = booking.ProjectTitle,
                ["value"] = $"{booking.Currency} {booking.BookedValue:N2}",
            },
            $"/sales/approvals?booking={booking.Id}"), cancellationToken);
    }

    private async Task<string?> NameOfAsync(Guid employeeId, CancellationToken cancellationToken)
    {
        IReadOnlyList<EmployeeSummary> people = await employees.GetManyAsync([employeeId], cancellationToken);
        return people.Count > 0 ? people[0].DisplayName : null;
    }

    /// <summary>Converts with the month's rate, remembering each month's answer for the rest of the list.</summary>
    internal sealed class Converter(ICurrencyRates rates)
    {
        private readonly Dictionary<(string, string, DateOnly), decimal?> cache = [];

        public async Task<decimal?> ConvertAsync(decimal amount, string from, string to, DateOnly on, CancellationToken cancellationToken)
        {
            var key = (from, to, new DateOnly(on.Year, on.Month, 1));
            if (!cache.TryGetValue(key, out decimal? rate))
            {
                rate = (await rates.ConvertAsync(1m, from, to, on, cancellationToken))?.Rate;
                cache[key] = rate;
            }

            return rate is { } value ? decimal.Round(amount * value, 2) : null;
        }
    }
}

/// <summary>What a file is, judged by its first bytes and confirmed by its extension.</summary>
internal static class FileKinds
{
    public static string? ContentTypeOf(byte[] head, string fileName)
    {
        string extension = Path.GetExtension(fileName).ToLowerInvariant();
        bool Starts(params byte[] magic) => head.Length >= magic.Length && head.AsSpan(0, magic.Length).SequenceEqual(magic);

        if (Starts(0x25, 0x50, 0x44, 0x46))
        {
            return "application/pdf";
        }

        if (Starts(0x89, 0x50, 0x4E, 0x47))
        {
            return "image/png";
        }

        if (Starts(0xFF, 0xD8, 0xFF))
        {
            return "image/jpeg";
        }

        if (Starts(0x50, 0x4B, 0x03, 0x04))
        {
            return extension switch
            {
                ".docx" => "application/vnd.openxmlformats-officedocument.wordprocessingml.document",
                ".xlsx" => "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet",
                ".pptx" => "application/vnd.openxmlformats-officedocument.presentationml.presentation",
                _ => null,
            };
        }

        if (Starts(0xD0, 0xCF, 0x11, 0xE0))
        {
            return extension switch
            {
                ".doc" => "application/msword",
                ".xls" => "application/vnd.ms-excel",
                ".ppt" => "application/vnd.ms-powerpoint",
                ".msg" => "application/vnd.ms-outlook",
                _ => null,
            };
        }

        return extension == ".eml" ? "message/rfc822" : null;
    }
}
