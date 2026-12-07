using Gggs.BuildingBlocks.Domain.Abstractions;
using Gggs.BuildingBlocks.Domain.Exceptions;
using Gggs.BuildingBlocks.Domain.Primitives;

namespace Gggs.Modules.Assets.Domain;

/// <summary>Which team's inventory a category belongs to.</summary>
public enum InventoryModule
{
    /// <summary>IT equipment: devices with a serial number, owned by the IT team.</summary>
    It = 1,

    /// <summary>Admin inventory: furniture, facilities, cards and supplies, owned by Admin.</summary>
    Admin = 2,
}

/// <summary>How a category's items are counted.</summary>
public enum InventoryTracking
{
    /// <summary>Each item has its own tag (and serial, for IT) and is assigned and returned.</summary>
    Tracked = 1,

    /// <summary>Counted by quantity per store and issued, not returned (stationery, pantry).</summary>
    Quantity = 2,
}

/// <summary>Where a category's items may go.</summary>
[Flags]
public enum AssignTargets
{
    None = 0,
    Employee = 1,
    Desk = 2,
    Room = 4,
    Department = 8,
    Client = 16,
}

public enum PlaceKind
{
    Office = 1,
    Floor = 2,
    Room = 3,
    Desk = 4,
    Store = 5,
}

/// <summary>Who or what holds a tracked item.</summary>
public enum HolderKind
{
    None = 0,
    Employee = 1,

    /// <summary>A desk or a room (see <see cref="Asset.PlaceId"/>).</summary>
    Place = 2,

    /// <summary>Placed with a client, at their site.</summary>
    Client = 3,
}

/// <summary>Where a tracked item goes when it is assigned.</summary>
public sealed record AssetHolder(HolderKind Kind, Guid? EmployeeId, Guid? PlaceId, Guid? ClientId, Guid? ProjectId, string? ClientSite);

/// <summary>
/// A place inventory can sit: an office, a floor in it, and the rooms, desks and stores on a floor.
/// Desks may name who sits there; stores hold items that are not assigned.
/// </summary>
public sealed class InventoryPlace : AuditedAggregateRoot
{
    private InventoryPlace()
    {
        Name = null!;
    }

    public Guid? ParentId { get; private set; }

    public PlaceKind Kind { get; private set; }

    public string Name { get; private set; }

    public string? Notes { get; private set; }

    /// <summary>Seats in a room; not used for other kinds.</summary>
    public int? Capacity { get; private set; }

    /// <summary>Who sits at a desk, when it is not a hot desk.</summary>
    public Guid? OccupantEmployeeId { get; private set; }

    /// <summary>The organisation location an office stands for.</summary>
    public Guid? LocationId { get; private set; }

    public static InventoryPlace Create(InventoryPlace? parent, PlaceKind kind, string name, string? notes, int? capacity, Guid? occupantEmployeeId, Guid? locationId)
    {
        var place = new InventoryPlace { Kind = kind };
        place.Update(parent, name, notes, capacity, occupantEmployeeId, locationId, active: true);
        return place;
    }

    public void Update(InventoryPlace? parent, string name, string? notes, int? capacity, Guid? occupantEmployeeId, Guid? locationId, bool active)
    {
        bool allowed = Kind switch
        {
            PlaceKind.Office => parent is null,
            PlaceKind.Floor => parent?.Kind == PlaceKind.Office,
            _ => parent?.Kind is PlaceKind.Office or PlaceKind.Floor,
        };
        if (!allowed)
        {
            throw new DomainRuleException("PLACE_PARENT", Kind switch
            {
                PlaceKind.Office => "An office is a top-level place.",
                PlaceKind.Floor => "A floor belongs to an office.",
                _ => $"A {Kind.ToString().ToLowerInvariant()} belongs to an office or a floor.",
            });
        }

        if (parent is not null && parent.Id == Id)
        {
            throw new DomainRuleException("PLACE_PARENT", "A place cannot sit inside itself.");
        }

        if (capacity is < 0 or > 10000)
        {
            throw new DomainRuleException("PLACE_CAPACITY", "Give the seats as a number from 0 to 10,000.");
        }

        ParentId = parent?.Id;
        Name = Guard.MaxLength(Guard.NotNullOrWhiteSpace(name).Trim(), 100);
        Notes = string.IsNullOrWhiteSpace(notes) ? null : Guard.MaxLength(notes.Trim(), 500);
        Capacity = Kind == PlaceKind.Room ? capacity : null;
        OccupantEmployeeId = Kind == PlaceKind.Desk ? occupantEmployeeId : null;
        LocationId = Kind == PlaceKind.Office ? locationId : null;
        IsActive = active;
    }

    /// <summary>Whether items can be assigned here (desks and rooms) rather than stored (stores).</summary>
    public bool TakesAssignments => Kind is PlaceKind.Desk or PlaceKind.Room;
}

/// <summary>
/// A supply counted by quantity in one store (A4 paper in the 3rd-floor store room): received from
/// vendors, issued to people, rooms or departments, with a level below which it should be reordered.
/// </summary>
public sealed class StockItem : AuditedAggregateRoot
{
    private StockItem()
    {
        Name = null!;
        Unit = null!;
    }

    public Guid CategoryId { get; private set; }

    public string Name { get; private set; }

    /// <summary>What one counts in: reams, boxes, pcs.</summary>
    public string Unit { get; private set; }

    public Guid StorePlaceId { get; private set; }

    public decimal Quantity { get; private set; }

    public decimal ReorderLevel { get; private set; }

    public bool IsLow => Quantity <= ReorderLevel;

    public static StockItem Create(Guid categoryId, string name, string unit, Guid storePlaceId, decimal reorderLevel)
    {
        var item = new StockItem();
        item.Update(categoryId, name, unit, storePlaceId, reorderLevel, active: true);
        return item;
    }

    public void Update(Guid categoryId, string name, string unit, Guid storePlaceId, decimal reorderLevel, bool active)
    {
        if (reorderLevel < 0)
        {
            throw new DomainRuleException("STOCK_REORDER", "The reorder level cannot be negative.");
        }

        CategoryId = Guard.NotEmpty(categoryId);
        Name = Guard.MaxLength(Guard.NotNullOrWhiteSpace(name).Trim(), 200);
        Unit = Guard.MaxLength(Guard.NotNullOrWhiteSpace(unit).Trim(), 30);
        StorePlaceId = Guard.NotEmpty(storePlaceId);
        ReorderLevel = reorderLevel;
        IsActive = active;
    }

    public void Receive(decimal quantity)
    {
        EnsurePositive(quantity);
        Quantity += quantity;
    }

    public void Issue(decimal quantity)
    {
        EnsurePositive(quantity);
        if (quantity > Quantity)
        {
            throw new DomainRuleException("STOCK_SHORT", $"Only {Quantity:0.##} {Unit} are in stock.");
        }

        Quantity -= quantity;
    }

    /// <summary>Sets the counted quantity after a stock count; returns the difference.</summary>
    public decimal Count(decimal counted)
    {
        if (counted < 0)
        {
            throw new DomainRuleException("STOCK_COUNT", "A count cannot be negative.");
        }

        decimal difference = counted - Quantity;
        Quantity = counted;
        return difference;
    }

    private static void EnsurePositive(decimal quantity)
    {
        if (quantity <= 0)
        {
            throw new DomainRuleException("STOCK_QUANTITY", "Give a quantity above zero.");
        }
    }
}

public enum StockMovementKind
{
    Received = 1,
    Issued = 2,
    Counted = 3,
}

/// <summary>Who received issued stock.</summary>
public enum IssueTarget
{
    None = 0,
    Employee = 1,
    Room = 2,
    Department = 3,
}

/// <summary>Stock coming in, going out, or corrected by a count: the issue log.</summary>
public sealed class StockMovement : AuditedAggregateRoot
{
    private StockMovement()
    {
    }

    public Guid StockItemId { get; private set; }

    public StockMovementKind Kind { get; private set; }

    /// <summary>Positive for stock in, negative for stock out.</summary>
    public decimal Quantity { get; private set; }

    public DateOnly On { get; private set; }

    public IssueTarget Target { get; private set; }

    public Guid? EmployeeId { get; private set; }

    public Guid? PlaceId { get; private set; }

    public Guid? DepartmentId { get; private set; }

    public string? Purpose { get; private set; }

    public decimal? UnitCost { get; private set; }

    public string? Vendor { get; private set; }

    public string? InvoiceNumber { get; private set; }

    public string? Note { get; private set; }

    public Guid? ByEmployeeId { get; private set; }

    public static StockMovement Received(Guid stockItemId, decimal quantity, DateOnly on, decimal? unitCost, string? vendor, string? invoice, string? note, Guid? by) => new()
    {
        StockItemId = Guard.NotEmpty(stockItemId),
        Kind = StockMovementKind.Received,
        Quantity = quantity,
        On = on,
        UnitCost = unitCost is < 0 ? throw new DomainRuleException("STOCK_COST", "A cost cannot be negative.") : unitCost,
        Vendor = Optional(vendor, 200),
        InvoiceNumber = Optional(invoice, 50),
        Note = Optional(note, 500),
        ByEmployeeId = by,
    };

    public static StockMovement Issued(Guid stockItemId, decimal quantity, DateOnly on, IssueTarget target, Guid? employeeId, Guid? placeId, Guid? departmentId, string? purpose, string? note, Guid? by)
    {
        bool given = target switch
        {
            IssueTarget.Employee => employeeId is not null,
            IssueTarget.Room => placeId is not null,
            IssueTarget.Department => departmentId is not null,
            _ => false,
        };
        if (!given)
        {
            throw new DomainRuleException("STOCK_TARGET", "Say who the stock is issued to: an employee, a room or a department.");
        }

        return new StockMovement
        {
            StockItemId = Guard.NotEmpty(stockItemId),
            Kind = StockMovementKind.Issued,
            Quantity = -quantity,
            On = on,
            Target = target,
            EmployeeId = target == IssueTarget.Employee ? employeeId : null,
            PlaceId = target == IssueTarget.Room ? placeId : null,
            DepartmentId = target == IssueTarget.Department ? departmentId : null,
            Purpose = Optional(purpose, 100),
            Note = Optional(note, 500),
            ByEmployeeId = by,
        };
    }

    public static StockMovement Counted(Guid stockItemId, decimal difference, DateOnly on, string? note, Guid? by) => new()
    {
        StockItemId = Guard.NotEmpty(stockItemId),
        Kind = StockMovementKind.Counted,
        Quantity = difference,
        On = on,
        Note = Optional(note, 500),
        ByEmployeeId = by,
    };

    private static string? Optional(string? value, int max) => string.IsNullOrWhiteSpace(value) ? null : Guard.MaxLength(value.Trim(), max);
}
