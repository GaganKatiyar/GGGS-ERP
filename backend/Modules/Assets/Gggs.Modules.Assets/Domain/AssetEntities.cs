using Gggs.BuildingBlocks.Domain.Abstractions;
using Gggs.BuildingBlocks.Domain.Exceptions;
using Gggs.BuildingBlocks.Domain.Primitives;

namespace Gggs.Modules.Assets.Domain;

/// <summary>A kind of asset (laptop, monitor, phone, access card) and how long it depreciates over.</summary>
public sealed class AssetCategory : AuditedAggregateRoot
{
    private AssetCategory()
    {
        Code = null!;
        Name = null!;
    }

    public string Code { get; private set; }

    public string Name { get; private set; }

    /// <summary>Straight-line depreciation period; zero for items that do not depreciate.</summary>
    public int DepreciationYears { get; private set; }

    public bool RequiresSerial { get; private set; }

    /// <summary>The team whose inventory this is: IT equipment or Admin.</summary>
    public InventoryModule Module { get; private set; } = InventoryModule.It;

    public InventoryTracking Tracking { get; private set; } = InventoryTracking.Tracked;

    /// <summary>The start of each item's tag (IT-LAP); a default from the code when empty.</summary>
    public string? TagPrefix { get; private set; }

    public AssignTargets AssignableTo { get; private set; } = AssignTargets.Employee | AssignTargets.Desk | AssignTargets.Room | AssignTargets.Client;

    /// <summary>Whether exit clearance asks for these items back.</summary>
    public bool CollectAtExit { get; private set; } = true;

    public static AssetCategory Create(string code, string name, int depreciationYears, bool requiresSerial)
    {
        var category = new AssetCategory();
        category.Update(code, name, depreciationYears, requiresSerial, active: true);
        return category;
    }

    /// <summary>Which module the category sits in, how its items are counted, and where they may go.</summary>
    public void Classify(InventoryModule module, InventoryTracking tracking, string? tagPrefix, AssignTargets assignableTo, bool collectAtExit)
    {
        if (!Enum.IsDefined(module) || !Enum.IsDefined(tracking))
        {
            throw new DomainRuleException("ASSET_CATEGORY_KIND", "Choose the module and how items are counted.");
        }

        string? prefix = string.IsNullOrWhiteSpace(tagPrefix) ? null : tagPrefix.Trim().ToUpperInvariant().TrimEnd('-');
        if (prefix is not null && (prefix.Length > 12 || !prefix.All(ch => char.IsAsciiLetterOrDigit(ch) || ch == '-')))
        {
            throw new DomainRuleException("ASSET_CATEGORY_PREFIX", "A tag prefix has up to 12 letters, digits or hyphens.");
        }

        AssignTargets allowed = tracking == InventoryTracking.Quantity
            ? assignableTo & (AssignTargets.Employee | AssignTargets.Room | AssignTargets.Department)
            : assignableTo & ~AssignTargets.Department;
        if (allowed == AssignTargets.None)
        {
            throw new DomainRuleException("ASSET_CATEGORY_TARGETS", tracking == InventoryTracking.Quantity
                ? "Stock is issued to an employee, a room or a department; choose at least one."
                : "Choose where items can be assigned: an employee, a desk, a room or a client.");
        }

        Module = module;
        Tracking = tracking;
        TagPrefix = tracking == InventoryTracking.Tracked ? prefix : null;
        AssignableTo = allowed;
        CollectAtExit = collectAtExit;
        if (tracking == InventoryTracking.Quantity)
        {
            RequiresSerial = false;
            DepreciationYears = 0;
        }
    }

    /// <summary>The prefix tags start with, ending in a hyphen.</summary>
    public string EffectiveTagPrefix => $"{TagPrefix ?? "AST-" + Code[..Math.Min(4, Code.Length)]}-";

    public void Update(string code, string name, int depreciationYears, bool requiresSerial, bool active)
    {
        if (depreciationYears is < 0 or > 20)
        {
            throw new DomainRuleException("ASSET_CATEGORY_DEPRECIATION", "Depreciation runs over 0 to 20 years.");
        }

        Code = Guard.MaxLength(Guard.NotNullOrWhiteSpace(code).Trim().ToUpperInvariant(), 30);
        Name = Guard.MaxLength(Guard.NotNullOrWhiteSpace(name).Trim(), 100);
        DepreciationYears = depreciationYears;
        RequiresSerial = requiresSerial;
        IsActive = active;
    }
}

public enum AssetStatus
{
    InStock = 1,
    Assigned = 2,
    InRepair = 3,
    Retired = 4,
    Lost = 5,
}

public enum AssetCondition
{
    New = 1,
    Good = 2,
    Fair = 3,
    Poor = 4,
    Damaged = 5,
}

public sealed record AssetDetails(
    Guid CategoryId,
    string Name,
    string? Make,
    string? Model,
    string? SerialNumber,
    DateOnly? PurchaseDate,
    decimal? PurchaseCost,
    string? Vendor,
    DateOnly? WarrantyUntil,
    Guid? LocationId,
    string? Notes);

/// <summary>
/// A company asset through its whole life (spec: assets): bought into stock, assigned and returned,
/// sent for repair, and retired or written off - with straight-line book value along the way.
/// </summary>
public sealed class Asset : AuditedAggregateRoot
{
    private Asset()
    {
        Tag = null!;
        Name = null!;
    }

    public string Tag { get; private set; }

    public Guid CategoryId { get; private set; }

    public string Name { get; private set; }

    public string? Make { get; private set; }

    public string? Model { get; private set; }

    public string? SerialNumber { get; private set; }

    public DateOnly? PurchaseDate { get; private set; }

    public decimal? PurchaseCost { get; private set; }

    public string? Vendor { get; private set; }

    public DateOnly? WarrantyUntil { get; private set; }

    public Guid? LocationId { get; private set; }

    public string? Notes { get; private set; }

    public AssetStatus Status { get; private set; }

    public AssetCondition Condition { get; private set; }

    public Guid? AssignedEmployeeId { get; private set; }

    public DateOnly? AssignedOn { get; private set; }

    /// <summary>Who or what holds it now: an employee, a desk or room, or a client.</summary>
    public HolderKind HolderKind { get; private set; }

    /// <summary>The desk or room it is assigned to.</summary>
    public Guid? PlaceId { get; private set; }

    public Guid? ClientId { get; private set; }

    public Guid? ProjectId { get; private set; }

    /// <summary>Where at the client it is (an office, a site address).</summary>
    public string? ClientSite { get; private set; }

    /// <summary>When it is due back; empty for permanent use.</summary>
    public DateOnly? ExpectedReturnOn { get; private set; }

    /// <summary>The store it sits in while not assigned.</summary>
    public Guid? StorePlaceId { get; private set; }

    /// <summary>What went with it at handover (charger, bag).</summary>
    public string? Accessories { get; private set; }

    /// <summary>When the employee confirmed they received it.</summary>
    public DateOnly? AcknowledgedOn { get; private set; }

    public string? RepairVendor { get; private set; }

    public DateOnly? RepairDueOn { get; private set; }

    public static Asset Register(string tag, AssetDetails details, AssetCondition condition)
    {
        var asset = new Asset { Tag = Guard.MaxLength(Guard.NotNullOrWhiteSpace(tag), 30), Status = AssetStatus.InStock, Condition = condition };
        asset.Update(details);
        return asset;
    }

    public void Update(AssetDetails details)
    {
        ArgumentNullException.ThrowIfNull(details);
        if (details.PurchaseCost < 0)
        {
            throw new DomainRuleException("ASSET_COST", "The purchase cost cannot be negative.");
        }

        CategoryId = Guard.NotEmpty(details.CategoryId);
        Name = Guard.MaxLength(Guard.NotNullOrWhiteSpace(details.Name).Trim(), 200);
        Make = Optional(details.Make, 100);
        Model = Optional(details.Model, 100);
        SerialNumber = Optional(details.SerialNumber, 100);
        PurchaseDate = details.PurchaseDate;
        PurchaseCost = details.PurchaseCost;
        Vendor = Optional(details.Vendor, 200);
        WarrantyUntil = details.WarrantyUntil;
        LocationId = details.LocationId;
        Notes = Optional(details.Notes, 2000);
    }

    public void Assign(Guid employeeId, DateOnly on)
        => AssignTo(new AssetHolder(HolderKind.Employee, employeeId, null, null, null, null), on, null, null, null);

    /// <summary>Hands the item to an employee, places it at a desk or room, or with a client.</summary>
    public void AssignTo(AssetHolder holder, DateOnly on, DateOnly? expectedReturn, string? accessories, AssetCondition? condition)
    {
        ArgumentNullException.ThrowIfNull(holder);
        if (Status != AssetStatus.InStock)
        {
            throw new DomainRuleException("ASSET_STATE", $"Only an asset in stock can be assigned; this one is {Describe(Status)}.");
        }

        switch (holder.Kind)
        {
            case HolderKind.Employee when holder.EmployeeId is not null:
            case HolderKind.Place when holder.PlaceId is not null:
            case HolderKind.Client when holder.ClientId is not null:
                break;
            default:
                throw new DomainRuleException("ASSET_HOLDER", "Say whom or where it goes to: an employee, a desk or room, or a customer.");
        }

        if (holder.Kind == HolderKind.Client && expectedReturn is null)
        {
            throw new DomainRuleException("ASSET_RETURN_DATE", "Give the date the customer returns it by.");
        }

        if (expectedReturn is { } due && due < on)
        {
            throw new DomainRuleException("ASSET_RETURN_DATE", "The return date is before the handover date.");
        }

        Status = AssetStatus.Assigned;
        HolderKind = holder.Kind;
        AssignedEmployeeId = holder.Kind == HolderKind.Employee ? holder.EmployeeId : null;
        PlaceId = holder.Kind == HolderKind.Place ? holder.PlaceId : null;
        ClientId = holder.Kind == HolderKind.Client ? holder.ClientId : null;
        ProjectId = holder.Kind == HolderKind.Client ? holder.ProjectId : null;
        ClientSite = holder.Kind == HolderKind.Client ? Optional(holder.ClientSite, 200) : null;
        AssignedOn = on;
        ExpectedReturnOn = expectedReturn;
        Accessories = Optional(accessories, 300);
        AcknowledgedOn = null;
        StorePlaceId = null;
        if (condition is { } handedOver)
        {
            Condition = handedOver;
        }
    }

    /// <summary>The employee confirms they have it.</summary>
    public void Acknowledge(Guid employeeId, DateOnly on)
    {
        if (Status != AssetStatus.Assigned || HolderKind != HolderKind.Employee || AssignedEmployeeId != employeeId)
        {
            throw new DomainRuleException("ASSET_ACKNOWLEDGE", "Only the person it is assigned to can confirm receiving it.");
        }

        AcknowledgedOn ??= on;
    }

    public void Return(AssetCondition condition, Guid? storePlaceId = null)
    {
        if (Status != AssetStatus.Assigned)
        {
            throw new DomainRuleException("ASSET_STATE", "The asset is not assigned to anyone.");
        }

        Status = condition == AssetCondition.Damaged ? AssetStatus.InRepair : AssetStatus.InStock;
        Condition = condition;
        StorePlaceId = storePlaceId ?? StorePlaceId;
        ClearHolder();
    }

    public void SendForRepair(string? vendor = null, DateOnly? dueOn = null)
    {
        if (Status is not (AssetStatus.InStock or AssetStatus.Assigned))
        {
            throw new DomainRuleException("ASSET_STATE", $"The asset is {Describe(Status)}.");
        }

        Status = AssetStatus.InRepair;
        RepairVendor = Optional(vendor, 200);
        RepairDueOn = dueOn;
        ClearHolder();
    }

    public void Repaired(AssetCondition condition, Guid? storePlaceId = null)
    {
        if (Status != AssetStatus.InRepair)
        {
            throw new DomainRuleException("ASSET_STATE", "The asset is not in repair.");
        }

        Status = AssetStatus.InStock;
        Condition = condition;
        StorePlaceId = storePlaceId ?? StorePlaceId;
        RepairVendor = null;
        RepairDueOn = null;
    }

    public void Retire(bool lost)
    {
        if (Status is AssetStatus.Retired or AssetStatus.Lost)
        {
            throw new DomainRuleException("ASSET_STATE", "The asset is already off the register.");
        }

        Status = lost ? AssetStatus.Lost : AssetStatus.Retired;
        StorePlaceId = null;
        ClearHolder();
    }

    /// <summary>Puts an unassigned item in a store.</summary>
    public void Store(Guid? storePlaceId)
    {
        if (Status == AssetStatus.Assigned)
        {
            throw new DomainRuleException("ASSET_STATE", "Return the asset before moving it to a store.");
        }

        StorePlaceId = storePlaceId;
    }

    private void ClearHolder()
    {
        HolderKind = HolderKind.None;
        AssignedEmployeeId = null;
        PlaceId = null;
        ClientId = null;
        ProjectId = null;
        ClientSite = null;
        AssignedOn = null;
        ExpectedReturnOn = null;
        Accessories = null;
        AcknowledgedOn = null;
    }

    /// <summary>Straight-line book value on a day: the cost spread evenly over the depreciation years, never below zero.</summary>
    public decimal BookValue(DateOnly on, int depreciationYears)
    {
        if (PurchaseCost is not { } cost || Status is AssetStatus.Retired or AssetStatus.Lost)
        {
            return 0;
        }

        if (depreciationYears == 0 || PurchaseDate is not { } bought)
        {
            return cost;
        }

        int months = Math.Max(0, ((on.Year - bought.Year) * 12) + on.Month - bought.Month);
        decimal remaining = cost - (cost * months / (depreciationYears * 12m));
        return Math.Round(Math.Max(0, remaining), 2);
    }

    private static string Describe(AssetStatus status) => status switch
    {
        AssetStatus.InStock => "in stock",
        AssetStatus.InRepair => "in repair",
        _ => status.ToString().ToLowerInvariant(),
    };

    private static string? Optional(string? value, int max) => string.IsNullOrWhiteSpace(value) ? null : Guard.MaxLength(value.Trim(), max);
}

public enum AssetEventKind
{
    Registered = 1,
    Assigned = 2,
    Returned = 3,
    Repair = 4,
    Repaired = 5,
    Retired = 6,
    Lost = 7,
    Note = 8,
    Acknowledged = 9,
    Moved = 10,
}

/// <summary>One thing that happened to an asset - its history.</summary>
public sealed class AssetEvent : AuditedAggregateRoot
{
    private AssetEvent()
    {
    }

    public Guid AssetId { get; private set; }

    public AssetEventKind Kind { get; private set; }

    public DateOnly On { get; private set; }

    public Guid? EmployeeId { get; private set; }

    public Guid? ByEmployeeId { get; private set; }

    public decimal? Cost { get; private set; }

    public string? Note { get; private set; }

    public static AssetEvent Record(Guid assetId, AssetEventKind kind, DateOnly on, Guid? employeeId, Guid? byEmployeeId, decimal? cost, string? note) => new()
    {
        AssetId = Guard.NotEmpty(assetId),
        Kind = kind,
        On = on,
        EmployeeId = employeeId,
        ByEmployeeId = byEmployeeId,
        Cost = cost is < 0 ? throw new DomainRuleException("ASSET_COST", "A cost cannot be negative.") : cost,
        Note = string.IsNullOrWhiteSpace(note) ? null : Guard.MaxLength(note.Trim(), 1000),
    };
}

public enum AssetRequestStatus
{
    Requested = 1,
    Fulfilled = 2,
    Rejected = 3,
    Cancelled = 4,
}

/// <summary>An employee asking for equipment: fulfilled by assigning an asset from stock.</summary>
public sealed class AssetRequest : AuditedAggregateRoot
{
    private AssetRequest()
    {
        Reason = null!;
    }

    public Guid EmployeeId { get; private set; }

    public Guid CategoryId { get; private set; }

    public string Reason { get; private set; }

    public AssetRequestStatus Status { get; private set; }

    public Guid? AssetId { get; private set; }

    public string? Response { get; private set; }

    public DateOnly? ClosedOn { get; private set; }

    public static AssetRequest Raise(Guid employeeId, Guid categoryId, string reason) => new()
    {
        EmployeeId = Guard.NotEmpty(employeeId),
        CategoryId = Guard.NotEmpty(categoryId),
        Reason = Guard.MaxLength(Guard.NotNullOrWhiteSpace(reason).Trim(), 1000),
        Status = AssetRequestStatus.Requested,
    };

    public void Fulfil(Guid assetId, DateOnly today)
    {
        EnsureOpen();
        Status = AssetRequestStatus.Fulfilled;
        AssetId = assetId;
        ClosedOn = today;
    }

    public void Close(bool cancelled, string? response, DateOnly today)
    {
        EnsureOpen();
        if (!cancelled && string.IsNullOrWhiteSpace(response))
        {
            throw new DomainRuleException("ASSET_REQUEST_REASON", "Say why the request is turned down.");
        }

        Status = cancelled ? AssetRequestStatus.Cancelled : AssetRequestStatus.Rejected;
        Response = string.IsNullOrWhiteSpace(response) ? null : Guard.MaxLength(response.Trim(), 1000);
        ClosedOn = today;
    }

    private void EnsureOpen()
    {
        if (Status != AssetRequestStatus.Requested)
        {
            throw new DomainRuleException("ASSET_REQUEST_STATE", $"The request is {Status.ToString().ToLowerInvariant()}.");
        }
    }
}

/// <summary>The categories every installation starts with.</summary>
public static class AssetDefaults
{
    public static IReadOnlyList<(string Code, string Name, int Years, bool Serial)> Categories { get; } =
    [
        ("LAPTOP", "Laptop", 3, true),
        ("MONITOR", "Monitor", 5, true),
        ("PHONE", "Mobile phone", 2, true),
        ("HEADSET", "Headset", 2, false),
        ("ACCESS_CARD", "Access card", 0, false),
        ("FURNITURE", "Furniture", 10, false),
        ("STATIONERY", "Stationery", 0, false),
        ("PANTRY", "Pantry supplies", 0, false),
    ];

    /// <summary>The module, tracking, tag prefix and targets each default category starts with.</summary>
    public static IReadOnlyDictionary<string, (InventoryModule Module, InventoryTracking Tracking, string? Prefix, AssignTargets To)> Classes { get; } =
        new Dictionary<string, (InventoryModule, InventoryTracking, string?, AssignTargets)>
        {
            ["LAPTOP"] = (InventoryModule.It, InventoryTracking.Tracked, "IT-LAP", AssignTargets.Employee | AssignTargets.Client),
            ["MONITOR"] = (InventoryModule.It, InventoryTracking.Tracked, "IT-MON", AssignTargets.Employee | AssignTargets.Desk | AssignTargets.Room | AssignTargets.Client),
            ["PHONE"] = (InventoryModule.It, InventoryTracking.Tracked, "IT-PHN", AssignTargets.Employee),
            ["HEADSET"] = (InventoryModule.It, InventoryTracking.Tracked, "IT-HDS", AssignTargets.Employee | AssignTargets.Desk),
            ["ACCESS_CARD"] = (InventoryModule.Admin, InventoryTracking.Tracked, "AD-CRD", AssignTargets.Employee),
            ["FURNITURE"] = (InventoryModule.Admin, InventoryTracking.Tracked, "AD-FUR", AssignTargets.Employee | AssignTargets.Desk | AssignTargets.Room | AssignTargets.Client),
            ["STATIONERY"] = (InventoryModule.Admin, InventoryTracking.Quantity, null, AssignTargets.Employee | AssignTargets.Room | AssignTargets.Department),
            ["PANTRY"] = (InventoryModule.Admin, InventoryTracking.Quantity, null, AssignTargets.Room | AssignTargets.Department),
        };
}
