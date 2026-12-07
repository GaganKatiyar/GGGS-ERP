using Gggs.BuildingBlocks.Application;
using Gggs.BuildingBlocks.Domain.Exceptions;
using Gggs.BuildingBlocks.Installation;
using Gggs.Data;
using Gggs.Modules.Assets.Domain;
using Gggs.Modules.Assets.Infrastructure;
using Gggs.Modules.Employee.Contracts;
using Gggs.Modules.Organization.Contracts;
using Microsoft.EntityFrameworkCore;

namespace Gggs.Modules.Assets.Application;

public sealed record PlaceItem(
    Guid Id,
    Guid? ParentId,
    PlaceKind Kind,
    string Name,
    string Path,
    int Depth,
    string? Notes,
    int? Capacity,
    Guid? OccupantEmployeeId,
    string? OccupantName,
    Guid? LocationId,
    bool IsActive,
    int Assets,
    int StockItems);

public sealed record PlaceBody(Guid? ParentId, PlaceKind Kind, string Name, string? Notes, int? Capacity, Guid? OccupantEmployeeId, Guid? LocationId, bool IsActive = true);

public sealed record StockItemView(
    Guid Id,
    Guid CategoryId,
    string CategoryName,
    InventoryModule Module,
    string Name,
    string Unit,
    Guid StorePlaceId,
    string? StoreName,
    string? StorePath,
    decimal Quantity,
    decimal ReorderLevel,
    bool IsLow,
    bool IsActive);

public sealed record StockItemBody(Guid CategoryId, string Name, string Unit, Guid StorePlaceId, decimal ReorderLevel, decimal OpeningQuantity = 0, bool IsActive = true);

public sealed record ReceiveBody(decimal Quantity, decimal? UnitCost, string? Vendor, string? InvoiceNumber, string? Note, DateOnly? On);

public sealed record IssueBody(decimal Quantity, IssueTarget Target, Guid? EmployeeId, Guid? PlaceId, Guid? DepartmentId, string? Purpose, string? Note, DateOnly? On);

public sealed record CountBody(decimal Counted, string? Note);

public sealed record MovementItem(
    Guid Id,
    Guid StockItemId,
    string ItemName,
    string Unit,
    StockMovementKind Kind,
    decimal Quantity,
    DateOnly On,
    IssueTarget Target,
    string? TargetName,
    string? Purpose,
    string? Vendor,
    string? InvoiceNumber,
    decimal? UnitCost,
    string? Note,
    string? ByName,
    DateTime CreatedDate);

public sealed record DepartmentOption(Guid Id, string Name);

/// <summary>
/// The places inventory sits (offices, floors, rooms, desks, stores) and the supplies counted by
/// quantity in each store: received, issued to people, rooms or departments, and counted.
/// </summary>
internal sealed class InventoryService(AppDbContext dbContext, IEmployeeDirectory employees, IOrgStructure organization, ICurrentUser currentUser, IOrganisationClock clock)
{
    // ----- Places -------------------------------------------------------------------------------

    /// <summary>Every place as a flat list in tree order (each office, then its floors and their rooms, desks and stores).</summary>
    public async Task<IReadOnlyList<PlaceItem>> PlacesAsync(CancellationToken cancellationToken)
    {
        List<InventoryPlace> places = await dbContext.InventoryPlaces.AsNoTracking().ToListAsync(cancellationToken);
        Dictionary<Guid, InventoryPlace> byId = places.ToDictionary(row => row.Id);
        var assets = await dbContext.Assets.AsNoTracking().Where(row => row.Status != AssetStatus.Retired && row.Status != AssetStatus.Lost && (row.PlaceId != null || row.StorePlaceId != null))
            .Select(row => new { row.PlaceId, row.StorePlaceId }).ToListAsync(cancellationToken);
        Dictionary<Guid, int> assetCounts = assets.Select(row => row.PlaceId ?? row.StorePlaceId!.Value).GroupBy(id => id).ToDictionary(group => group.Key, group => group.Count());
        Dictionary<Guid, int> stockCounts = await dbContext.StockItems.AsNoTracking().GroupBy(row => row.StorePlaceId)
            .Select(group => new { group.Key, Count = group.Count() }).ToDictionaryAsync(row => row.Key, row => row.Count, cancellationToken);
        Dictionary<Guid, string> occupants = await NamesAsync(places.Where(row => row.OccupantEmployeeId != null).Select(row => row.OccupantEmployeeId!.Value), cancellationToken);

        List<PlaceItem> ordered = [];
        void Walk(Guid? parent, int depth)
        {
            foreach (InventoryPlace place in places.Where(row => row.ParentId == parent).OrderBy(row => row.Kind).ThenBy(row => row.Name, StringComparer.OrdinalIgnoreCase))
            {
                ordered.Add(new PlaceItem(
                    place.Id, place.ParentId, place.Kind, place.Name, AssetService.PlacePath(place, byId), depth, place.Notes, place.Capacity,
                    place.OccupantEmployeeId, place.OccupantEmployeeId is { } who ? occupants.GetValueOrDefault(who) : null, place.LocationId, place.IsActive,
                    assetCounts.GetValueOrDefault(place.Id), stockCounts.GetValueOrDefault(place.Id)));
                if (depth < 4)
                {
                    Walk(place.Id, depth + 1);
                }
            }
        }

        Walk(null, 0);
        return ordered;
    }

    public async Task<IReadOnlyList<PlaceItem>> SavePlaceAsync(Guid? id, PlaceBody body, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(body);
        if (!Enum.IsDefined(body.Kind))
        {
            throw new DomainRuleException("PLACE_KIND", "Choose what kind of place it is.");
        }

        InventoryPlace? parent = body.ParentId is { } parentId
            ? await dbContext.InventoryPlaces.AsNoTracking().FirstOrDefaultAsync(row => row.Id == parentId, cancellationToken) ?? throw new NotFoundException(nameof(InventoryPlace), parentId)
            : null;
        if (body.OccupantEmployeeId is { } occupant && !await employees.IsActiveAsync(occupant, cancellationToken))
        {
            throw new DomainRuleException("PLACE_OCCUPANT", "The person at the desk must be an active employee.");
        }

        string name = (body.Name ?? string.Empty).Trim();
        if (await dbContext.InventoryPlaces.AnyAsync(row => row.ParentId == body.ParentId && row.Name == name && row.Id != id, cancellationToken))
        {
            throw new DomainRuleException("PLACE_NAME", $"There is already a place called {name} there.");
        }

        if (id is { } existing)
        {
            InventoryPlace place = await dbContext.InventoryPlaces.FirstOrDefaultAsync(row => row.Id == existing, cancellationToken) ?? throw new NotFoundException(nameof(InventoryPlace), existing);
            if (place.Kind != body.Kind)
            {
                throw new DomainRuleException("PLACE_KIND", "A place keeps its kind; add a new one instead.");
            }

            if (!body.IsActive && place.IsActive && await dbContext.Assets.AnyAsync(row => row.PlaceId == existing && row.Status == AssetStatus.Assigned, cancellationToken))
            {
                throw new DomainRuleException("PLACE_IN_USE", "Items are still assigned here; move or return them first.");
            }

            place.Update(parent, name, body.Notes, body.Capacity, body.OccupantEmployeeId, body.LocationId, body.IsActive);
        }
        else
        {
            dbContext.InventoryPlaces.Add(InventoryPlace.Create(parent, body.Kind, name, body.Notes, body.Capacity, body.OccupantEmployeeId, body.LocationId));
        }

        await dbContext.SaveChangesAsync(cancellationToken);
        return await PlacesAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<DepartmentOption>> DepartmentsAsync(CancellationToken cancellationToken)
        => [.. (await organization.DepartmentsAsync(cancellationToken)).Where(row => row.IsActive).OrderBy(row => row.Name).Select(row => new DepartmentOption(row.Id, row.Name))];

    // ----- Stock --------------------------------------------------------------------------------

    public async Task<IReadOnlyList<StockItemView>> StockAsync(InventoryModule? module, Guid? storeId, CancellationToken cancellationToken)
    {
        IQueryable<StockItem> rows = dbContext.StockItems.AsNoTracking();
        if (storeId is { } store)
        {
            rows = rows.Where(row => row.StorePlaceId == store);
        }

        List<StockItem> items = await rows.OrderBy(row => row.Name).ToListAsync(cancellationToken);
        Dictionary<Guid, AssetCategory> categories = await dbContext.AssetCategories.AsNoTracking().ToDictionaryAsync(row => row.Id, cancellationToken);
        Dictionary<Guid, InventoryPlace> places = await dbContext.InventoryPlaces.AsNoTracking().ToDictionaryAsync(row => row.Id, cancellationToken);
        return [.. items
            .Where(row => module is null || categories[row.CategoryId].Module == module)
            .Select(row => new StockItemView(
                row.Id, row.CategoryId, categories[row.CategoryId].Name, categories[row.CategoryId].Module, row.Name, row.Unit, row.StorePlaceId,
                places.GetValueOrDefault(row.StorePlaceId)?.Name, places.TryGetValue(row.StorePlaceId, out InventoryPlace? at) ? AssetService.PlacePath(at, places) : null,
                row.Quantity, row.ReorderLevel, row.IsLow, row.IsActive))];
    }

    public async Task<IReadOnlyList<StockItemView>> SaveStockItemAsync(Guid? id, StockItemBody body, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(body);
        AssetCategory category = await dbContext.AssetCategories.AsNoTracking().FirstOrDefaultAsync(row => row.Id == body.CategoryId, cancellationToken)
            ?? throw new NotFoundException(nameof(AssetCategory), body.CategoryId);
        if (category.Tracking != InventoryTracking.Quantity)
        {
            throw new DomainRuleException("STOCK_CATEGORY", $"{category.Name} items are tracked one by one; add them as items, not stock.");
        }

        if (!await dbContext.InventoryPlaces.AnyAsync(row => row.Id == body.StorePlaceId && row.Kind == PlaceKind.Store && row.IsActive, cancellationToken))
        {
            throw new DomainRuleException("STOCK_STORE", "Choose an active store.");
        }

        string name = (body.Name ?? string.Empty).Trim();
        if (await dbContext.StockItems.AnyAsync(row => row.StorePlaceId == body.StorePlaceId && row.Name == name && row.Id != id, cancellationToken))
        {
            throw new DomainRuleException("STOCK_NAME", $"That store already keeps {name}.");
        }

        if (id is { } existing)
        {
            StockItem item = await dbContext.StockItems.FirstOrDefaultAsync(row => row.Id == existing, cancellationToken) ?? throw new NotFoundException(nameof(StockItem), existing);
            item.Update(body.CategoryId, name, body.Unit, body.StorePlaceId, body.ReorderLevel, body.IsActive);
        }
        else
        {
            var item = StockItem.Create(body.CategoryId, name, body.Unit, body.StorePlaceId, body.ReorderLevel);
            dbContext.StockItems.Add(item);
            if (body.OpeningQuantity > 0)
            {
                item.Receive(body.OpeningQuantity);
                dbContext.StockMovements.Add(StockMovement.Received(item.Id, body.OpeningQuantity, await clock.TodayAsync(cancellationToken), null, null, null, "Opening stock.", currentUser.EmployeeId));
            }
        }

        await dbContext.SaveChangesAsync(cancellationToken);
        return await StockAsync(null, null, cancellationToken);
    }

    public async Task<StockItemView> ReceiveAsync(Guid id, ReceiveBody body, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(body);
        StockItem item = await TrackedAsync(id, cancellationToken);
        item.Receive(body.Quantity);
        dbContext.StockMovements.Add(StockMovement.Received(id, body.Quantity, body.On ?? await clock.TodayAsync(cancellationToken), body.UnitCost, body.Vendor, body.InvoiceNumber, body.Note, currentUser.EmployeeId));
        await dbContext.SaveChangesAsync(cancellationToken);
        return await ViewAsync(id, cancellationToken);
    }

    public async Task<StockItemView> IssueAsync(Guid id, IssueBody body, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(body);
        StockItem item = await TrackedAsync(id, cancellationToken);
        AssetCategory category = await dbContext.AssetCategories.AsNoTracking().FirstAsync(row => row.Id == item.CategoryId, cancellationToken);
        switch (body.Target)
        {
            case IssueTarget.Employee:
                Allow(category, AssignTargets.Employee, "employees");
                if (body.EmployeeId is not { } employee || !await employees.IsActiveAsync(employee, cancellationToken))
                {
                    throw new DomainRuleException("STOCK_TARGET", "Issue to an active employee.");
                }

                break;
            case IssueTarget.Room:
                Allow(category, AssignTargets.Room, "rooms");
                if (body.PlaceId is not { } room || !await dbContext.InventoryPlaces.AnyAsync(row => row.Id == room && row.Kind == PlaceKind.Room && row.IsActive, cancellationToken))
                {
                    throw new DomainRuleException("STOCK_TARGET", "Choose an active room.");
                }

                break;
            case IssueTarget.Department:
                Allow(category, AssignTargets.Department, "departments");
                if (body.DepartmentId is not { } department || (await organization.FindInvalidAsync([new OrgReference(OrgUnitKind.Department, department)], cancellationToken)).Count > 0)
                {
                    throw new DomainRuleException("STOCK_TARGET", "Choose an active department.");
                }

                break;
        }

        item.Issue(body.Quantity);
        dbContext.StockMovements.Add(StockMovement.Issued(id, body.Quantity, body.On ?? await clock.TodayAsync(cancellationToken), body.Target, body.EmployeeId, body.PlaceId, body.DepartmentId, body.Purpose, body.Note, currentUser.EmployeeId));
        await dbContext.SaveChangesAsync(cancellationToken);
        return await ViewAsync(id, cancellationToken);

        static void Allow(AssetCategory category, AssignTargets target, string what)
        {
            if (!category.AssignableTo.HasFlag(target))
            {
                throw new DomainRuleException("STOCK_TARGET", $"{category.Name} is not issued to {what}. Change the category to allow it.");
            }
        }
    }

    public async Task<StockItemView> CountAsync(Guid id, CountBody body, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(body);
        StockItem item = await TrackedAsync(id, cancellationToken);
        decimal difference = item.Count(body.Counted);
        if (difference != 0)
        {
            dbContext.StockMovements.Add(StockMovement.Counted(id, difference, await clock.TodayAsync(cancellationToken), body.Note, currentUser.EmployeeId));
        }

        await dbContext.SaveChangesAsync(cancellationToken);
        return await ViewAsync(id, cancellationToken);
    }

    /// <summary>The issue log: the latest movements, newest first.</summary>
    public async Task<IReadOnlyList<MovementItem>> MovementsAsync(InventoryModule? module, Guid? stockItemId, CancellationToken cancellationToken)
    {
        IQueryable<StockMovement> rows = dbContext.StockMovements.AsNoTracking();
        if (stockItemId is { } item)
        {
            rows = rows.Where(row => row.StockItemId == item);
        }

        List<StockMovement> movements = await rows.OrderByDescending(row => row.CreatedDate).Take(300).ToListAsync(cancellationToken);
        List<Guid> itemIds = [.. movements.Select(row => row.StockItemId).Distinct()];
        Dictionary<Guid, StockItem> items = await dbContext.StockItems.AsNoTracking().Where(row => itemIds.Contains(row.Id)).ToDictionaryAsync(row => row.Id, cancellationToken);
        Dictionary<Guid, InventoryModule> modules = await dbContext.AssetCategories.AsNoTracking().ToDictionaryAsync(row => row.Id, row => row.Module, cancellationToken);
        Dictionary<Guid, string> people = await NamesAsync(movements.SelectMany(row => new[] { row.EmployeeId, row.ByEmployeeId }).OfType<Guid>(), cancellationToken);
        Dictionary<Guid, string> rooms = await dbContext.InventoryPlaces.AsNoTracking().ToDictionaryAsync(row => row.Id, row => row.Name, cancellationToken);
        IReadOnlyDictionary<Guid, string> departments = await organization.GetNamesAsync(OrgUnitKind.Department, movements.Where(row => row.DepartmentId != null).Select(row => row.DepartmentId!.Value).Distinct(), cancellationToken);
        return [.. movements
            .Where(row => items.ContainsKey(row.StockItemId) && (module is null || modules.GetValueOrDefault(items[row.StockItemId].CategoryId) == module))
            .Select(row => new MovementItem(
                row.Id, row.StockItemId, items[row.StockItemId].Name, items[row.StockItemId].Unit, row.Kind, row.Quantity, row.On, row.Target,
                row.Target switch
                {
                    IssueTarget.Employee => row.EmployeeId is { } who ? people.GetValueOrDefault(who) : null,
                    IssueTarget.Room => row.PlaceId is { } room ? rooms.GetValueOrDefault(room) : null,
                    IssueTarget.Department => row.DepartmentId is { } department ? departments.GetValueOrDefault(department) : null,
                    _ => null,
                },
                row.Purpose, row.Vendor, row.InvoiceNumber, row.UnitCost, row.Note, row.ByEmployeeId is { } by ? people.GetValueOrDefault(by) : null, row.CreatedDate))];
    }

    // ----- Internals ----------------------------------------------------------------------------

    private async Task<StockItem> TrackedAsync(Guid id, CancellationToken cancellationToken)
        => await dbContext.StockItems.FirstOrDefaultAsync(row => row.Id == id, cancellationToken) ?? throw new NotFoundException(nameof(StockItem), id);

    private async Task<StockItemView> ViewAsync(Guid id, CancellationToken cancellationToken)
        => (await StockAsync(null, null, cancellationToken)).First(row => row.Id == id);

    private async Task<Dictionary<Guid, string>> NamesAsync(IEnumerable<Guid> ids, CancellationToken cancellationToken)
        => (await employees.GetManyAsync(ids.Distinct(), cancellationToken)).ToDictionary(person => person.Id, person => person.DisplayName);
}
