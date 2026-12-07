using System.Text.Json;
using Gggs.BuildingBlocks.Domain.Abstractions;
using Gggs.BuildingBlocks.Domain.Exceptions;
using Gggs.BuildingBlocks.Domain.Primitives;

namespace Gggs.Modules.Sales.Domain;

/// <summary>
/// Core fields are needed to create the customer and project, so they are always asked. Standard
/// fields exist in every organisation and can be hidden or made optional. Custom fields are added
/// by the organisation; their answers are kept with each booking.
/// </summary>
public enum FormFieldKind
{
    Core = 1,
    Standard = 2,
    Custom = 3,
}

public enum FormFieldType
{
    Text = 1,
    LongText = 2,
    Number = 3,
    Money = 4,
    Date = 5,
    Dropdown = 6,
    MultiSelect = 7,
    YesNo = 8,
    Person = 9,
}

/// <summary>One field of a configurable form (today the booking form): where it sits, whether it is asked, and for custom fields what it holds.</summary>
public sealed class FormField : AuditedAggregateRoot
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private FormField()
    {
        Form = null!;
        Key = null!;
        Section = null!;
        Label = null!;
        OptionsJson = "[]";
    }

    public string Form { get; private set; }

    /// <summary>Stable key: "customer.website" for a standard field, "custom.&lt;id&gt;" for a custom one.</summary>
    public string Key { get; private set; }

    public string Section { get; private set; }

    public string Label { get; private set; }

    public FormFieldKind Kind { get; private set; }

    public FormFieldType Type { get; private set; }

    public bool Required { get; private set; }

    public bool Visible { get; private set; }

    public int SortOrder { get; private set; }

    public string? Help { get; private set; }

    /// <summary>For dropdowns: a master-data list to offer, instead of <see cref="Options"/>.</summary>
    public string? ListCode { get; private set; }

    public string OptionsJson { get; private set; }

    /// <summary>A removed custom field is hidden from new bookings; answers already given are kept.</summary>
    public bool IsRemoved { get; private set; }

    public IReadOnlyList<string> Options => JsonSerializer.Deserialize<List<string>>(OptionsJson, Json) ?? [];

    public static FormField Define(string form, string key, string section, string label, FormFieldKind kind, FormFieldType type, bool required, bool visible, int sortOrder, string? help = null)
        => new()
        {
            Form = Guard.MaxLength(Guard.NotNullOrWhiteSpace(form), 40),
            Key = Guard.MaxLength(Guard.NotNullOrWhiteSpace(key), 80),
            Section = Guard.MaxLength(Guard.NotNullOrWhiteSpace(section), 60),
            Label = Guard.MaxLength(Guard.NotNullOrWhiteSpace(label).Trim(), 120),
            Kind = kind,
            Type = type,
            Required = kind == FormFieldKind.Core || required,
            Visible = kind == FormFieldKind.Core || visible,
            SortOrder = sortOrder,
            Help = string.IsNullOrWhiteSpace(help) ? null : Guard.MaxLength(help.Trim(), 300),
        };

    public static FormField Custom(string form, Guid id, string section, string label, FormFieldType type, bool required, string? help, string? listCode, IReadOnlyList<string>? options, int sortOrder)
    {
        FormField field = Define(form, $"custom.{id:N}", section, label, FormFieldKind.Custom, type, required, visible: true, sortOrder, help);
        field.Id = id;
        field.SetChoices(type, listCode, options);
        return field;
    }

    /// <summary>A standard field can be hidden or made optional; a core one cannot.</summary>
    public void Configure(bool visible, bool required)
    {
        if (Kind == FormFieldKind.Core && (!visible || !required))
        {
            throw new DomainRuleException("FORM_FIELD_CORE", $"{Label} is needed to create the customer and project, so it is always asked.");
        }

        Visible = visible;
        Required = visible && required;
    }

    public void Edit(string section, string label, FormFieldType type, bool required, string? help, string? listCode, IReadOnlyList<string>? options)
    {
        if (Kind != FormFieldKind.Custom)
        {
            throw new DomainRuleException("FORM_FIELD_NOT_CUSTOM", "Only fields your organisation added can be edited.");
        }

        Section = Guard.MaxLength(Guard.NotNullOrWhiteSpace(section), 60);
        Label = Guard.MaxLength(Guard.NotNullOrWhiteSpace(label).Trim(), 120);
        Type = type;
        Required = required;
        Help = string.IsNullOrWhiteSpace(help) ? null : Guard.MaxLength(help.Trim(), 300);
        SetChoices(type, listCode, options);
    }

    public void Remove()
    {
        if (Kind != FormFieldKind.Custom)
        {
            throw new DomainRuleException("FORM_FIELD_NOT_CUSTOM", "Standard fields are hidden, not removed.");
        }

        IsRemoved = true;
        Visible = false;
    }

    public void Restore()
    {
        IsRemoved = false;
        Visible = true;
    }

    private void SetChoices(FormFieldType type, string? listCode, IReadOnlyList<string>? options)
    {
        bool choice = type is FormFieldType.Dropdown or FormFieldType.MultiSelect;
        List<string> clean = choice ? [.. (options ?? []).Where(option => !string.IsNullOrWhiteSpace(option)).Select(option => option.Trim()).Distinct()] : [];
        ListCode = choice && !string.IsNullOrWhiteSpace(listCode) ? listCode.Trim().ToLowerInvariant() : null;
        if (choice && ListCode is null && clean.Count == 0)
        {
            throw new DomainRuleException("FORM_FIELD_OPTIONS", "Give the dropdown its options, or pick a list.");
        }

        OptionsJson = JsonSerializer.Serialize(clean, Json);
    }
}

/// <summary>The booking form's built-in fields, seeded for every organisation.</summary>
public static class BookingFormDefaults
{
    public const string Form = "booking";

    /// <summary>
    /// Built-in fields no longer on the form. Organisations set up before kept their rows; they are ignored.
    /// The booking date is set by the server on the first save; the department replaced the business unit.
    /// </summary>
    public static readonly IReadOnlySet<string> Retired = new HashSet<string>(StringComparer.Ordinal) { "booking.date", "project.businessUnit", "contact.stakeholderRole" };

    public static IReadOnlyList<FormField> Fields()
    {
        int order = 0;
        FormField Core(string key, string section, string label, FormFieldType type) => FormField.Define(Form, key, section, label, FormFieldKind.Core, type, true, true, order += 10);
        FormField Standard(string key, string section, string label, FormFieldType type, bool required, bool visible, string? help = null)
            => FormField.Define(Form, key, section, label, FormFieldKind.Standard, type, required, visible, order += 10, help);

        return
        [
            Core("booking.type", "Booking", "Booking type", FormFieldType.Dropdown),
            Core("team.owner", "Sales team", "Account owner", FormFieldType.Person),
            Standard("team.supporting", "Sales team", "Supporting sales owner", FormFieldType.Person, false, true),
            Core("team.contract", "Sales team", "Contract signed with (our company or a partner)", FormFieldType.Dropdown),
            Core("customer.name", "Customer", "Customer name", FormFieldType.Text),
            Standard("customer.code", "Customer", "Customer code", FormFieldType.Text, false, false, "Usually set by the approver."),
            Standard("customer.website", "Customer", "Company website", FormFieldType.Text, false, true),
            Core("customer.geography", "Customer", "Geography", FormFieldType.Dropdown),
            Core("customer.domain", "Customer", "Domain", FormFieldType.Dropdown),
            Standard("customer.subDomain", "Customer", "Sub domain", FormFieldType.Dropdown, false, true),
            Standard("customer.leadSource", "Customer", "Lead source", FormFieldType.Dropdown, false, true),
            Standard("customer.leadProcessing", "Customer", "Lead processing type", FormFieldType.Dropdown, false, true),
            Core("customer.address", "Customer", "Address (street, city, country)", FormFieldType.Text),
            Standard("customer.phone", "Customer", "Phone", FormFieldType.Text, false, true),
            Standard("customer.newsletter", "Customer", "Newsletter opt-out", FormFieldType.YesNo, false, true),
            Core("contact.core", "Contacts", "Name, job title, email and relationship", FormFieldType.Text),
            Core("project.title", "Project", "Project title", FormFieldType.Text),
            Core("project.dates", "Project", "Start and end date", FormFieldType.Date),
            Standard("project.po", "Project", "PO number and date", FormFieldType.Text, false, true),
            Core("project.department", "Project", "Department", FormFieldType.Dropdown),
            Core("project.model", "Project", "Engagement model", FormFieldType.Dropdown),
            Standard("project.location", "Project", "Delivery location", FormFieldType.Dropdown, true, true),
            Standard("project.offering", "Project", "Offering", FormFieldType.MultiSelect, true, true),
            Core("billing.terms", "Billing", "Currency and payment terms", FormFieldType.Money),
            Core("billing.value", "Billing", "Booked value or rate card", FormFieldType.Money),
            Standard("billing.hours", "Billing", "Budgeted hours (fixed price)", FormFieldType.Number, true, true),
            Core("billing.milestones", "Billing", "Billing milestones", FormFieldType.Text),
            Core("documents.contract", "Documents", "Signed contract (an MSA for a new customer)", FormFieldType.Text),
            Standard("documents.delivery", "Documents", "Documents for delivery", FormFieldType.Text, true, true),
            Standard("notes.delivery", "Notes", "Notes to delivery", FormFieldType.LongText, false, true),
            Standard("notes.accounts", "Notes", "Notes to accounts", FormFieldType.LongText, false, true),
        ];
    }
}
