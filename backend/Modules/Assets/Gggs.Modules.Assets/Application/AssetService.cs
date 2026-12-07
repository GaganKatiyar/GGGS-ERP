using System.Globalization;
using Gggs.BuildingBlocks.Application;
using Gggs.BuildingBlocks.Domain.Exceptions;
using Gggs.BuildingBlocks.Installation;
using Gggs.Data;
using Gggs.Modules.Assets.Contracts;
using Gggs.Modules.Assets.Domain;
using Gggs.Modules.Assets.Infrastructure;
using Gggs.Modules.Client.Contracts;
using Gggs.Modules.Employee.Contracts;
using Gggs.Modules.Notification.Contracts;
using Gggs.Modules.Organization.Contracts;
using Microsoft.EntityFrameworkCore;

namespace Gggs.Modules.Assets.Application;

public sealed record CategoryItem(
    Guid Id,
    string Code,
    string Name,
    int DepreciationYears,
    bool RequiresSerial,
    bool IsActive,
    int Assets,
    int InStock,
    InventoryModule Module = InventoryModule.It,
    InventoryTracking Tracking = InventoryTracking.Tracked,
    string? TagPrefix = null,
    IReadOnlyList<AssignTargets>? AssignableTo = null,
    bool CollectAtExit = true,
    int StockItems = 0);

public sealed record CategoryBody(
    string Code,
    string Name,
    int DepreciationYears,
    bool RequiresSerial,
    bool IsActive = true,
    InventoryModule? Module = null,
    InventoryTracking? Tracking = null,
    string? TagPrefix = null,
    IReadOnlyList<AssignTargets>? AssignableTo = null,
    bool CollectAtExit = true);

public sealed record AssetItem(
    Guid Id,
    string Tag,
    Guid CategoryId,
    string CategoryName,
    string Name,
    string? Make,
    string? Model,
    string? SerialNumber,
    DateOnly? PurchaseDate,
    decimal? PurchaseCost,
    decimal BookValue,
    string? Vendor,
    DateOnly? WarrantyUntil,
    bool WarrantyExpiringSoon,
    Guid? LocationId,
    string? LocationName,
    string? Notes,
    AssetStatus Status,
    AssetCondition Condition,
    Guid? AssignedEmployeeId,
    string? AssignedName,
    DateOnly? AssignedOn,
    InventoryModule Module = InventoryModule.It,
    HolderKind HolderKind = HolderKind.None,
    Guid? PlaceId = null,
    string? PlaceName = null,
    string? PlacePath = null,
    PlaceKind? PlaceKind = null,
    Guid? ClientId = null,
    string? ClientName = null,
    string? ClientSite = null,
    DateOnly? ExpectedReturnOn = null,
    Guid? StorePlaceId = null,
    string? StoreName = null,
    string? Accessories = null,
    DateOnly? AcknowledgedOn = null,
    string? RepairVendor = null,
    DateOnly? RepairDueOn = null);

public sealed record AssetEventItem(Guid Id, AssetEventKind Kind, DateOnly On, string? EmployeeName, string? ByName, decimal? Cost, string? Note);

public sealed record AssetView(AssetItem Asset, IReadOnlyList<AssetEventItem> History);

public sealed record AssetQuery
{
    public AssetStatus? Status { get; init; }

    public Guid? CategoryId { get; init; }

    public Guid? EmployeeId { get; init; }

    public string? Search { get; init; }

    public InventoryModule? Module { get; init; }

    public HolderKind? Holder { get; init; }

    public Guid? PlaceId { get; init; }

    public Guid? ClientId { get; init; }
}

public sealed record AssetBody(AssetDetails Details, AssetCondition Condition = AssetCondition.New, Guid? StorePlaceId = null);

public sealed record AssignBody(
    Guid? EmployeeId,
    DateOnly? On,
    Guid? RequestId,
    HolderKind Kind = HolderKind.Employee,
    Guid? PlaceId = null,
    Guid? ClientId = null,
    Guid? ProjectId = null,
    string? ClientSite = null,
    DateOnly? ExpectedReturnOn = null,
    string? Accessories = null,
    AssetCondition? Condition = null,
    string? Note = null);

public sealed record ReturnBody(AssetCondition Condition, string? Note, Guid? StorePlaceId = null);

public sealed record EventBody(string? Note, decimal? Cost, AssetCondition? Condition, string? Vendor = null, DateOnly? DueOn = null, Guid? StorePlaceId = null);

public sealed record RequestItem(
    Guid Id,
    Guid EmployeeId,
    string? EmployeeName,
    Guid CategoryId,
    string CategoryName,
    string Reason,
    AssetRequestStatus Status,
    Guid? AssetId,
    string? AssetTag,
    string? Response,
    DateTime CreatedDate,
    DateOnly? ClosedOn,
    InventoryModule Module = InventoryModule.It);

public sealed record RaiseBody(Guid CategoryId, string Reason);

public sealed record RejectBody(string Response);

public sealed record ClientOption(Guid Id, string Code, string Name);

public sealed record PersonOption(Guid Id, string Name, string Code, string? Designation);

public sealed record AssetDashboard(
    int Total,
    int InStock,
    int Assigned,
    int InRepair,
    decimal BookValue,
    int WarrantyExpiring,
    int OpenRequests,
    IReadOnlyDictionary<string, int> ByCategory,
    int AtClients = 0,
    int AtPlaces = 0,
    int DueBack = 0,
    int StockItems = 0,
    int StockLow = 0,
    decimal IssuedThisMonth = 0);

/// <summary>
/// The inventory register (spec: assets, full lifecycle), split into IT equipment and Admin inventory
/// by category: items bought into a store, assigned to an employee, a desk or room, or a client,
/// returned, repaired, retired or lost, every step in the item's history, employees' requests, and
/// straight-line book value for exit clearance.
/// </summary>
internal sealed class AssetService(
    AppDbContext dbContext,
    IEmployeeDirectory employees,
    IOrgStructure organization,
    IClientDirectory clients,
    INotifier notifier,
    ICurrentUser currentUser,
    IOrganisationClock clock)
{
    // ----- Categories ---------------------------------------------------------------------------

    public async Task<IReadOnlyList<CategoryItem>> CategoriesAsync(CancellationToken cancellationToken)
    {
        List<AssetCategory> categories = await dbContext.AssetCategories.AsNoTracking().OrderBy(row => row.Module).ThenBy(row => row.Name).ToListAsync(cancellationToken);
        var counts = await dbContext.Assets.AsNoTracking().Where(row => row.Status != AssetStatus.Retired && row.Status != AssetStatus.Lost)
            .GroupBy(row => row.CategoryId)
            .Select(group => new { group.Key, Total = group.Count(), InStock = group.Count(row => row.Status == AssetStatus.InStock) })
            .ToDictionaryAsync(row => row.Key, cancellationToken);
        Dictionary<Guid, int> stock = await dbContext.StockItems.AsNoTracking().GroupBy(row => row.CategoryId)
            .Select(group => new { group.Key, Count = group.Count() }).ToDictionaryAsync(row => row.Key, row => row.Count, cancellationToken);
        return [.. categories.Select(row => new CategoryItem(
            row.Id, row.Code, row.Name, row.DepreciationYears, row.RequiresSerial, row.IsActive,
            counts.TryGetValue(row.Id, out var count) ? count.Total : 0, count?.InStock ?? 0,
            row.Module, row.Tracking, row.Tracking == InventoryTracking.Tracked ? row.EffectiveTagPrefix.TrimEnd('-') : null,
            Targets(row.AssignableTo), row.CollectAtExit, stock.GetValueOrDefault(row.Id)))];
    }

    public async Task<IReadOnlyList<CategoryItem>> SaveCategoryAsync(Guid? id, CategoryBody body, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(body);
        string code = (body.Code ?? string.Empty).Trim().ToUpperInvariant();
        if (await dbContext.AssetCategories.AnyAsync(row => row.Code == code && row.Id != id, cancellationToken))
        {
            throw new DomainRuleException("ASSET_CATEGORY_CODE", $"A category already uses the code {code}.");
        }

        AssetCategory category;
        if (id is { } existing)
        {
            category = await dbContext.AssetCategories.FirstOrDefaultAsync(row => row.Id == existing, cancellationToken) ?? throw new NotFoundException(nameof(AssetCategory), existing);
            if (body.Tracking is { } tracking && tracking != category.Tracking && await InUseAsync(category.Id, cancellationToken))
            {
                throw new DomainRuleException("ASSET_CATEGORY_TRACKING", "Items are already recorded under this category, so how they are counted cannot change.");
            }

            category.Update(code, body.Name, body.DepreciationYears, body.RequiresSerial, body.IsActive);
        }
        else
        {
            category = AssetCategory.Create(code, body.Name, body.DepreciationYears, body.RequiresSerial);
            dbContext.AssetCategories.Add(category);
        }

        AssignTargets targets = body.AssignableTo is { Count: > 0 } list ? list.Aggregate(AssignTargets.None, (all, one) => all | one) : category.AssignableTo;
        category.Classify(body.Module ?? category.Module, body.Tracking ?? category.Tracking, body.TagPrefix ?? category.TagPrefix, targets, body.CollectAtExit);
        await dbContext.SaveChangesAsync(cancellationToken);
        return await CategoriesAsync(cancellationToken);
    }

    // ----- Assets -------------------------------------------------------------------------------

    public async Task<IReadOnlyList<AssetItem>> AssetsAsync(AssetQuery query, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        IQueryable<Asset> rows = dbContext.Assets.AsNoTracking();
        if (query.Status is { } status)
        {
            rows = rows.Where(row => row.Status == status);
        }

        if (query.CategoryId is { } category)
        {
            rows = rows.Where(row => row.CategoryId == category);
        }

        if (query.Module is { } module)
        {
            List<Guid> ids = await dbContext.AssetCategories.AsNoTracking().Where(row => row.Module == module).Select(row => row.Id).ToListAsync(cancellationToken);
            rows = rows.Where(row => ids.Contains(row.CategoryId));
        }

        if (query.EmployeeId is { } employee)
        {
            rows = rows.Where(row => row.AssignedEmployeeId == employee);
        }

        if (query.Holder is { } holder)
        {
            rows = rows.Where(row => row.HolderKind == holder);
        }

        if (query.PlaceId is { } place)
        {
            rows = rows.Where(row => row.PlaceId == place || row.StorePlaceId == place);
        }

        if (query.ClientId is { } client)
        {
            rows = rows.Where(row => row.ClientId == client);
        }

        if (!string.IsNullOrWhiteSpace(query.Search))
        {
            string term = query.Search.Trim();
            rows = rows.Where(row => row.Tag.Contains(term) || row.Name.Contains(term) || (row.SerialNumber != null && row.SerialNumber.Contains(term)));
        }

        return await ItemsAsync(await rows.OrderBy(row => row.Tag).Take(1000).ToListAsync(cancellationToken), cancellationToken);
    }

    public async Task<AssetView> AssetAsync(Guid id, CancellationToken cancellationToken)
    {
        Asset asset = await dbContext.Assets.AsNoTracking().FirstOrDefaultAsync(row => row.Id == id, cancellationToken) ?? throw new NotFoundException(nameof(Asset), id);
        List<AssetEvent> history = await dbContext.AssetEvents.AsNoTracking().Where(row => row.AssetId == id).OrderByDescending(row => row.On).ThenByDescending(row => row.CreatedDate).ToListAsync(cancellationToken);
        Dictionary<Guid, string> names = await NamesAsync(history.SelectMany(row => new[] { row.EmployeeId, row.ByEmployeeId }), cancellationToken);
        return new AssetView(
            (await ItemsAsync([asset], cancellationToken))[0],
            [.. history.Select(row => new AssetEventItem(row.Id, row.Kind, row.On, Name(names, row.EmployeeId), Name(names, row.ByEmployeeId), row.Cost, row.Note))]);
    }

    public async Task<AssetView> RegisterAsync(AssetBody body, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(body);
        AssetCategory category = await ValidateAsync(body.Details, null, cancellationToken);
        if (category.Tracking == InventoryTracking.Quantity)
        {
            throw new DomainRuleException("ASSET_CATEGORY_TRACKING", $"{category.Name} is counted by quantity: add it as a stock item instead.");
        }

        await EnsurePlaceAsync(body.StorePlaceId, PlaceKind.Store, cancellationToken);
        DateOnly today = await clock.TodayAsync(cancellationToken);
        string tag = await NextTagAsync(category, cancellationToken);
        var asset = Asset.Register(tag, body.Details, body.Condition);
        asset.Store(body.StorePlaceId);
        dbContext.Assets.Add(asset);
        dbContext.AssetEvents.Add(AssetEvent.Record(asset.Id, AssetEventKind.Registered, body.Details.PurchaseDate ?? today, null, currentUser.EmployeeId, body.Details.PurchaseCost, null));
        await dbContext.SaveChangesAsync(cancellationToken);
        return await AssetAsync(asset.Id, cancellationToken);
    }

    public async Task<AssetView> UpdateAsync(Guid id, AssetDetails details, CancellationToken cancellationToken)
    {
        Asset asset = await TrackedAsync(id, cancellationToken);
        await ValidateAsync(details, id, cancellationToken);
        asset.Update(details);
        await dbContext.SaveChangesAsync(cancellationToken);
        return await AssetAsync(id, cancellationToken);
    }

    /// <summary>Hands an item to an employee, places it at a desk or room, or with a client.</summary>
    public async Task<AssetView> AssignAsync(Guid id, AssignBody body, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(body);
        Asset asset = await TrackedAsync(id, cancellationToken);
        AssetCategory category = await dbContext.AssetCategories.AsNoTracking().FirstAsync(row => row.Id == asset.CategoryId, cancellationToken);
        AssetHolder holder = await HolderAsync(body, category, cancellationToken);
        DateOnly on = body.On ?? await clock.TodayAsync(cancellationToken);
        asset.AssignTo(holder, on, body.ExpectedReturnOn, body.Accessories, body.Condition);
        string where = await DescribeHolderAsync(holder, cancellationToken);
        dbContext.AssetEvents.Add(AssetEvent.Record(id, AssetEventKind.Assigned, on, holder.EmployeeId, currentUser.EmployeeId, null,
            Join(holder.Kind == HolderKind.Employee ? null : $"Assigned to {where}.", string.IsNullOrWhiteSpace(body.Accessories) ? null : $"With {body.Accessories.Trim()}.", body.Note)));
        if (body.RequestId is { } requestId)
        {
            AssetRequest request = await dbContext.AssetRequests.FirstOrDefaultAsync(row => row.Id == requestId, cancellationToken) ?? throw new NotFoundException(nameof(AssetRequest), requestId);
            if (holder.Kind != HolderKind.Employee || request.EmployeeId != holder.EmployeeId)
            {
                throw new DomainRuleException("ASSET_REQUEST", "The request was raised by someone else.");
            }

            request.Fulfil(id, on);
        }

        await dbContext.SaveChangesAsync(cancellationToken);
        if (holder.EmployeeId is { } employee)
        {
            await notifier.NotifyAsync(
                new NotificationRequest(
                    NotificationTemplates.AssetAssigned,
                    [new NotificationRecipient(employee)],
                    new Dictionary<string, string> { ["assetName"] = asset.Name, ["tag"] = asset.Tag },
                    "/me/assets"),
                cancellationToken);
            await dbContext.SaveChangesAsync(cancellationToken);
        }

        return await AssetAsync(id, cancellationToken);
    }

    public async Task<AssetView> ReturnAsync(Guid id, ReturnBody body, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(body);
        Asset asset = await TrackedAsync(id, cancellationToken);
        await EnsurePlaceAsync(body.StorePlaceId, PlaceKind.Store, cancellationToken);
        Guid? holder = asset.AssignedEmployeeId;
        string from = await DescribeHolderAsync(new AssetHolder(asset.HolderKind, asset.AssignedEmployeeId, asset.PlaceId, asset.ClientId, asset.ProjectId, asset.ClientSite), cancellationToken);
        asset.Return(body.Condition, body.StorePlaceId);
        dbContext.AssetEvents.Add(AssetEvent.Record(id, AssetEventKind.Returned, await clock.TodayAsync(cancellationToken), holder, currentUser.EmployeeId, null,
            Join($"Returned from {from} in {body.Condition.ToString().ToLowerInvariant()} condition.", body.Note)));
        await dbContext.SaveChangesAsync(cancellationToken);
        return await AssetAsync(id, cancellationToken);
    }

    public async Task<AssetView> ActAsync(Guid id, string action, EventBody body, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(body);
        Asset asset = await TrackedAsync(id, cancellationToken);
        DateOnly today = await clock.TodayAsync(cancellationToken);
        Guid? holder = asset.AssignedEmployeeId;
        AssetEventKind kind;
        string? note = body.Note;
        switch (action)
        {
            case "repair":
                asset.SendForRepair(body.Vendor, body.DueOn);
                kind = AssetEventKind.Repair;
                note = Join(string.IsNullOrWhiteSpace(body.Vendor) ? null : $"Sent to {body.Vendor.Trim()}.", body.DueOn is { } due ? $"Expected back {due:d MMM yyyy}." : null, body.Note);
                break;
            case "repaired":
                await EnsurePlaceAsync(body.StorePlaceId, PlaceKind.Store, cancellationToken);
                asset.Repaired(body.Condition ?? AssetCondition.Good, body.StorePlaceId);
                kind = AssetEventKind.Repaired;
                break;
            case "retire":
                asset.Retire(lost: false);
                kind = AssetEventKind.Retired;
                break;
            case "lost":
                asset.Retire(lost: true);
                kind = AssetEventKind.Lost;
                break;
            case "note":
                if (string.IsNullOrWhiteSpace(body.Note))
                {
                    throw new DomainRuleException("ASSET_NOTE", "Write the note.");
                }

                kind = AssetEventKind.Note;
                break;
            default:
                throw new DomainRuleException("ASSET_ACTION", $"'{action}' is not an asset action.");
        }

        dbContext.AssetEvents.Add(AssetEvent.Record(id, kind, today, holder, currentUser.EmployeeId, body.Cost, note));
        await dbContext.SaveChangesAsync(cancellationToken);
        return await AssetAsync(id, cancellationToken);
    }

    /// <summary>The holder confirms they have the item.</summary>
    public async Task<IReadOnlyList<AssetItem>> AcknowledgeAsync(Guid id, CancellationToken cancellationToken)
    {
        Guid me = Me();
        Asset asset = await dbContext.Assets.FirstOrDefaultAsync(row => row.Id == id && row.AssignedEmployeeId == me, cancellationToken) ?? throw new NotFoundException(nameof(Asset), id);
        DateOnly today = await clock.TodayAsync(cancellationToken);
        bool first = asset.AcknowledgedOn is null;
        asset.Acknowledge(me, today);
        if (first)
        {
            dbContext.AssetEvents.Add(AssetEvent.Record(id, AssetEventKind.Acknowledged, today, me, me, null, "Receipt confirmed."));
        }

        await dbContext.SaveChangesAsync(cancellationToken);
        return await MineAsync(cancellationToken);
    }

    /// <summary>Active employees matching a name or code, for the assign and issue pickers: name, code and title only.</summary>
    public async Task<IReadOnlyList<PersonOption>> PeopleAsync(string? search, CancellationToken cancellationToken)
    {
        string term = (search ?? string.Empty).Trim();
        if (term.Length < 2)
        {
            return [];
        }

        IReadOnlyList<Guid> ids = await employees.ListActiveIdsAsync(null, null, cancellationToken);
        return [.. (await employees.GetManyAsync(ids, cancellationToken))
            .Where(person => person.DisplayName.Contains(term, StringComparison.OrdinalIgnoreCase) || person.EmployeeCode.Contains(term, StringComparison.OrdinalIgnoreCase))
            .OrderBy(person => !person.DisplayName.StartsWith(term, StringComparison.OrdinalIgnoreCase)).ThenBy(person => person.DisplayName)
            .Take(10)
            .Select(person => new PersonOption(person.Id, person.DisplayName, person.EmployeeCode, person.Designation))];
    }

    public async Task<IReadOnlyList<ClientOption>> ClientsAsync(CancellationToken cancellationToken)
        => [.. (await clients.ListActiveAsync(cancellationToken)).Select(client => new ClientOption(client.Id, client.Code, client.Name))];

    // ----- Requests and self-service ------------------------------------------------------------

    public async Task<IReadOnlyList<RequestItem>> RequestsAsync(AssetRequestStatus? status, CancellationToken cancellationToken)
    {
        IQueryable<AssetRequest> rows = dbContext.AssetRequests.AsNoTracking();
        if (status is { } wanted)
        {
            rows = rows.Where(row => row.Status == wanted);
        }

        return await RequestItemsAsync(await rows.OrderByDescending(row => row.CreatedDate).Take(500).ToListAsync(cancellationToken), cancellationToken);
    }

    public async Task<IReadOnlyList<RequestItem>> MyRequestsAsync(CancellationToken cancellationToken)
    {
        Guid me = Me();
        return await RequestItemsAsync(await dbContext.AssetRequests.AsNoTracking().Where(row => row.EmployeeId == me).OrderByDescending(row => row.CreatedDate).ToListAsync(cancellationToken), cancellationToken);
    }

    public async Task<IReadOnlyList<RequestItem>> RaiseAsync(RaiseBody body, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(body);
        Guid me = Me();
        AssetCategory category = await dbContext.AssetCategories.AsNoTracking().FirstOrDefaultAsync(row => row.Id == body.CategoryId && row.IsActive, cancellationToken)
            ?? throw new NotFoundException(nameof(AssetCategory), body.CategoryId);
        if (category.Tracking == InventoryTracking.Quantity)
        {
            throw new DomainRuleException("ASSET_REQUEST_STOCK", $"{category.Name} is handed out from stock; ask the admin team.");
        }

        if (await dbContext.AssetRequests.AnyAsync(row => row.EmployeeId == me && row.CategoryId == body.CategoryId && row.Status == AssetRequestStatus.Requested, cancellationToken))
        {
            throw new DomainRuleException("ASSET_REQUEST_OPEN", "You already have an open request for this kind of asset.");
        }

        dbContext.AssetRequests.Add(AssetRequest.Raise(me, body.CategoryId, body.Reason));
        await dbContext.SaveChangesAsync(cancellationToken);
        return await MyRequestsAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<RequestItem>> CloseRequestAsync(Guid id, bool cancelled, string? response, CancellationToken cancellationToken)
    {
        AssetRequest request = await dbContext.AssetRequests.FirstOrDefaultAsync(row => row.Id == id, cancellationToken) ?? throw new NotFoundException(nameof(AssetRequest), id);
        if (cancelled && request.EmployeeId != currentUser.EmployeeId)
        {
            throw new NotFoundException(nameof(AssetRequest), id);
        }

        request.Close(cancelled, response, await clock.TodayAsync(cancellationToken));
        await dbContext.SaveChangesAsync(cancellationToken);
        return cancelled ? await MyRequestsAsync(cancellationToken) : await RequestsAsync(null, cancellationToken);
    }

    public async Task<IReadOnlyList<AssetItem>> MineAsync(CancellationToken cancellationToken)
    {
        Guid me = Me();
        return await ItemsAsync(await dbContext.Assets.AsNoTracking().Where(row => row.AssignedEmployeeId == me).OrderBy(row => row.Tag).ToListAsync(cancellationToken), cancellationToken);
    }

    public Task<AssetDashboard> DashboardAsync(CancellationToken cancellationToken) => DashboardAsync(null, cancellationToken);

    public async Task<AssetDashboard> DashboardAsync(InventoryModule? module, CancellationToken cancellationToken)
    {
        DateOnly today = await clock.TodayAsync(cancellationToken);
        Dictionary<Guid, AssetCategory> categories = await dbContext.AssetCategories.AsNoTracking().ToDictionaryAsync(row => row.Id, cancellationToken);
        HashSet<Guid> inModule = [.. categories.Values.Where(row => module is null || row.Module == module).Select(row => row.Id)];
        List<Asset> assets = [.. (await dbContext.Assets.AsNoTracking().Where(row => row.Status != AssetStatus.Retired && row.Status != AssetStatus.Lost).ToListAsync(cancellationToken)).Where(row => inModule.Contains(row.CategoryId))];
        List<StockItem> stock = [.. (await dbContext.StockItems.AsNoTracking().Where(row => row.IsActive).ToListAsync(cancellationToken)).Where(row => inModule.Contains(row.CategoryId))];
        List<Guid> stockIds = [.. stock.Select(row => row.Id)];
        DateOnly monthStart = new(today.Year, today.Month, 1);
        decimal issued = stockIds.Count == 0 ? 0 : -await dbContext.StockMovements.AsNoTracking()
            .Where(row => row.Kind == StockMovementKind.Issued && row.On >= monthStart && stockIds.Contains(row.StockItemId)).SumAsync(row => row.Quantity, cancellationToken);
        List<Guid> moduleCategories = [.. inModule];
        return new AssetDashboard(
            assets.Count,
            assets.Count(row => row.Status == AssetStatus.InStock),
            assets.Count(row => row.Status == AssetStatus.Assigned),
            assets.Count(row => row.Status == AssetStatus.InRepair),
            assets.Sum(row => row.BookValue(today, categories[row.CategoryId].DepreciationYears)),
            assets.Count(row => row.WarrantyUntil is { } until && until >= today && until <= today.AddDays(60)),
            await dbContext.AssetRequests.CountAsync(row => row.Status == AssetRequestStatus.Requested && moduleCategories.Contains(row.CategoryId), cancellationToken),
            assets.GroupBy(row => categories[row.CategoryId].Name).ToDictionary(group => group.Key, group => group.Count()),
            assets.Count(row => row.HolderKind == HolderKind.Client),
            assets.Count(row => row.HolderKind == HolderKind.Place),
            assets.Count(row => row.Status == AssetStatus.Assigned && row.ExpectedReturnOn is { } due && due <= today.AddDays(7)),
            stock.Count,
            stock.Count(row => row.IsLow),
            issued);
    }

    // ----- Internals ----------------------------------------------------------------------------

    private static IReadOnlyList<AssignTargets> Targets(AssignTargets targets)
        => [.. Enum.GetValues<AssignTargets>().Where(one => one != AssignTargets.None && targets.HasFlag(one))];

    private static string? Join(params string?[] parts)
    {
        string text = string.Join(' ', parts.Where(part => !string.IsNullOrWhiteSpace(part)).Select(part => part!.Trim()));
        return text.Length == 0 ? null : text;
    }

    private Guid Me() => currentUser.EmployeeId ?? throw new DomainRuleException("ASSET_NO_EMPLOYEE", "Your account is not linked to an employee record.");

    private async Task<Asset> TrackedAsync(Guid id, CancellationToken cancellationToken)
        => await dbContext.Assets.FirstOrDefaultAsync(row => row.Id == id, cancellationToken) ?? throw new NotFoundException(nameof(Asset), id);

    private async Task<bool> InUseAsync(Guid categoryId, CancellationToken cancellationToken)
        => await dbContext.Assets.AnyAsync(row => row.CategoryId == categoryId, cancellationToken)
            || await dbContext.StockItems.AnyAsync(row => row.CategoryId == categoryId, cancellationToken);

    /// <summary>Checks the holder against the category's allowed targets and that it exists and is active.</summary>
    private async Task<AssetHolder> HolderAsync(AssignBody body, AssetCategory category, CancellationToken cancellationToken)
    {
        switch (body.Kind)
        {
            case HolderKind.Employee:
                if (body.EmployeeId is not { } employee || !await employees.IsActiveAsync(employee, cancellationToken))
                {
                    throw new DomainRuleException("ASSET_EMPLOYEE", "Assets are assigned to active employees.");
                }

                Allow(category, AssignTargets.Employee, "an employee");
                return new AssetHolder(HolderKind.Employee, employee, null, null, null, null);
            case HolderKind.Place:
                InventoryPlace place = body.PlaceId is { } placeId
                    ? await dbContext.InventoryPlaces.AsNoTracking().FirstOrDefaultAsync(row => row.Id == placeId && row.IsActive, cancellationToken) ?? throw new DomainRuleException("ASSET_PLACE", "Choose an active desk or room.")
                    : throw new DomainRuleException("ASSET_PLACE", "Choose the desk or room.");
                if (!place.TakesAssignments)
                {
                    throw new DomainRuleException("ASSET_PLACE", "Items are assigned to a desk or a room; stores hold unassigned items.");
                }

                Allow(category, place.Kind == PlaceKind.Desk ? AssignTargets.Desk : AssignTargets.Room, place.Kind == PlaceKind.Desk ? "a desk" : "a room");
                return new AssetHolder(HolderKind.Place, null, place.Id, null, null, null);
            case HolderKind.Client:
                if (body.ClientId is not { } clientId || await clients.GetAsync(clientId, cancellationToken) is not { CanTakeWork: true })
                {
                    throw new DomainRuleException("ASSET_CLIENT", "Choose an active customer.");
                }

                Allow(category, AssignTargets.Client, "a client");
                return new AssetHolder(HolderKind.Client, null, null, clientId, body.ProjectId, body.ClientSite);
            default:
                throw new DomainRuleException("ASSET_HOLDER", "Say whom or where it goes to: an employee, a desk or room, or a customer.");
        }

        static void Allow(AssetCategory category, AssignTargets target, string what)
        {
            if (!category.AssignableTo.HasFlag(target))
            {
                throw new DomainRuleException("ASSET_TARGET", $"{category.Name} items are not assigned to {what}. Change the category to allow it.");
            }
        }
    }

    private async Task<string> DescribeHolderAsync(AssetHolder holder, CancellationToken cancellationToken)
    {
        switch (holder.Kind)
        {
            case HolderKind.Employee when holder.EmployeeId is { } employee:
                return (await employees.GetAsync(employee, cancellationToken))?.DisplayName ?? "an employee";
            case HolderKind.Place when holder.PlaceId is { } place:
                return (await dbContext.InventoryPlaces.AsNoTracking().FirstOrDefaultAsync(row => row.Id == place, cancellationToken))?.Name ?? "a place";
            case HolderKind.Client when holder.ClientId is { } client:
                string name = (await clients.GetAsync(client, cancellationToken))?.Name ?? "a client";
                return string.IsNullOrWhiteSpace(holder.ClientSite) ? name : $"{name}, {holder.ClientSite.Trim()}";
            default:
                return "nobody";
        }
    }

    private async Task EnsurePlaceAsync(Guid? placeId, PlaceKind kind, CancellationToken cancellationToken)
    {
        if (placeId is { } id && !await dbContext.InventoryPlaces.AnyAsync(row => row.Id == id && row.Kind == kind && row.IsActive, cancellationToken))
        {
            throw new DomainRuleException("ASSET_PLACE", $"Choose an active {kind.ToString().ToLowerInvariant()}.");
        }
    }

    private async Task<AssetCategory> ValidateAsync(AssetDetails details, Guid? assetId, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(details);
        AssetCategory category = await dbContext.AssetCategories.AsNoTracking().FirstOrDefaultAsync(row => row.Id == details.CategoryId, cancellationToken)
            ?? throw new NotFoundException(nameof(AssetCategory), details.CategoryId);
        if (category.RequiresSerial && string.IsNullOrWhiteSpace(details.SerialNumber))
        {
            throw new DomainRuleException("ASSET_SERIAL", $"A {category.Name.ToLowerInvariant()} needs its serial number.");
        }

        if (!string.IsNullOrWhiteSpace(details.SerialNumber))
        {
            string serial = details.SerialNumber.Trim();
            if (await dbContext.Assets.AnyAsync(row => row.SerialNumber == serial && row.Id != assetId, cancellationToken))
            {
                throw new DomainRuleException("ASSET_SERIAL", $"Another asset has the serial number {serial}.");
            }
        }

        if (details.LocationId is { } location && (await organization.FindInvalidAsync([new OrgReference(OrgUnitKind.Location, location)], cancellationToken)).Count > 0)
        {
            throw new DomainRuleException("ASSET_LOCATION", "The location is not active.");
        }

        return category;
    }

    private async Task<string> NextTagAsync(AssetCategory category, CancellationToken cancellationToken)
    {
        string prefix = category.EffectiveTagPrefix;
        List<string> taken = await dbContext.Assets.IgnoreQueryFilters([Gggs.BuildingBlocks.Persistence.QueryFilters.SoftDelete])
            .Where(row => row.Tag.StartsWith(prefix)).Select(row => row.Tag).ToListAsync(cancellationToken);
        int next = taken.Select(tag => int.TryParse(tag[prefix.Length..], NumberStyles.Integer, CultureInfo.InvariantCulture, out int value) ? value : 0).DefaultIfEmpty(0).Max() + 1;
        return $"{prefix}{next:0000}";
    }

    private async Task<List<AssetItem>> ItemsAsync(List<Asset> assets, CancellationToken cancellationToken)
    {
        if (assets.Count == 0)
        {
            return [];
        }

        DateOnly today = await clock.TodayAsync(cancellationToken);
        Dictionary<Guid, AssetCategory> categories = await dbContext.AssetCategories.AsNoTracking().ToDictionaryAsync(row => row.Id, cancellationToken);
        Dictionary<Guid, string> holders = await NamesAsync(assets.Select(row => row.AssignedEmployeeId), cancellationToken);
        IReadOnlyDictionary<Guid, string> locations = await organization.GetNamesAsync(OrgUnitKind.Location, assets.Where(row => row.LocationId != null).Select(row => row.LocationId!.Value).Distinct(), cancellationToken);
        Dictionary<Guid, InventoryPlace> places = await dbContext.InventoryPlaces.AsNoTracking().ToDictionaryAsync(row => row.Id, cancellationToken);
        IReadOnlyDictionary<Guid, ClientSummary> clientNames = await clients.GetManyAsync(assets.Where(row => row.ClientId != null).Select(row => row.ClientId!.Value), cancellationToken);
        return [.. assets.Select(row =>
        {
            AssetCategory category = categories[row.CategoryId];
            InventoryPlace? place = row.PlaceId is { } placeId ? places.GetValueOrDefault(placeId) : null;
            return new AssetItem(
                row.Id, row.Tag, row.CategoryId, category.Name, row.Name, row.Make, row.Model, row.SerialNumber, row.PurchaseDate, row.PurchaseCost,
                row.BookValue(today, category.DepreciationYears), row.Vendor, row.WarrantyUntil,
                row.WarrantyUntil is { } until && until >= today && until <= today.AddDays(60), row.LocationId,
                row.LocationId is { } location ? locations.GetValueOrDefault(location) : null, row.Notes, row.Status, row.Condition, row.AssignedEmployeeId,
                Name(holders, row.AssignedEmployeeId), row.AssignedOn,
                category.Module, row.HolderKind, row.PlaceId, place?.Name, place is null ? null : PlacePath(place, places), place?.Kind,
                row.ClientId, row.ClientId is { } client ? clientNames.GetValueOrDefault(client)?.Name : null, row.ClientSite, row.ExpectedReturnOn,
                row.StorePlaceId, row.StorePlaceId is { } store ? places.GetValueOrDefault(store)?.Name : null,
                row.Accessories, row.AcknowledgedOn, row.RepairVendor, row.RepairDueOn);
        })];
    }

    /// <summary>"Noida office › Floor 3", the place's parents.</summary>
    internal static string PlacePath(InventoryPlace place, IReadOnlyDictionary<Guid, InventoryPlace> places)
    {
        List<string> names = [];
        Guid? parent = place.ParentId;
        for (int guard = 0; parent is { } id && guard < 5 && places.TryGetValue(id, out InventoryPlace? up); guard++)
        {
            names.Insert(0, up.Name);
            parent = up.ParentId;
        }

        return string.Join(" › ", names);
    }

    private async Task<List<RequestItem>> RequestItemsAsync(IReadOnlyList<AssetRequest> requests, CancellationToken cancellationToken)
    {
        Dictionary<Guid, AssetCategory> categories = await dbContext.AssetCategories.AsNoTracking().ToDictionaryAsync(row => row.Id, cancellationToken);
        List<Guid> assetIds = [.. requests.Where(row => row.AssetId != null).Select(row => row.AssetId!.Value)];
        Dictionary<Guid, string> tags = await dbContext.Assets.AsNoTracking().Where(row => assetIds.Contains(row.Id)).ToDictionaryAsync(row => row.Id, row => row.Tag, cancellationToken);
        Dictionary<Guid, string> names = await NamesAsync(requests.Select(row => (Guid?)row.EmployeeId), cancellationToken);
        return [.. requests.Select(row => new RequestItem(
            row.Id, row.EmployeeId, names.GetValueOrDefault(row.EmployeeId), row.CategoryId, categories.GetValueOrDefault(row.CategoryId)?.Name ?? string.Empty, row.Reason, row.Status,
            row.AssetId, row.AssetId is { } asset ? tags.GetValueOrDefault(asset) : null, row.Response, row.CreatedDate, row.ClosedOn,
            categories.GetValueOrDefault(row.CategoryId)?.Module ?? InventoryModule.It))];
    }

    private async Task<Dictionary<Guid, string>> NamesAsync(IEnumerable<Guid?> ids, CancellationToken cancellationToken)
        => (await employees.GetManyAsync(ids.OfType<Guid>().Distinct(), cancellationToken)).ToDictionary(person => person.Id, person => person.DisplayName);

    private static string? Name(Dictionary<Guid, string> names, Guid? id) => id is { } value ? names.GetValueOrDefault(value) : null;
}

/// <summary>Assets people hold, for other modules.</summary>
internal sealed class AssetLedger(AppDbContext dbContext, IOrganisationClock clock) : IAssetLedger
{
    public async Task<IReadOnlyList<HeldAsset>> HeldByAsync(Guid employeeId, CancellationToken cancellationToken = default)
    {
        DateOnly today = await clock.TodayAsync(cancellationToken);
        List<Asset> assets = await dbContext.Assets.AsNoTracking().Where(row => row.AssignedEmployeeId == employeeId).ToListAsync(cancellationToken);
        Dictionary<Guid, AssetCategory> categories = await dbContext.AssetCategories.AsNoTracking().ToDictionaryAsync(row => row.Id, cancellationToken);
        return [.. assets.Where(row => categories[row.CategoryId].CollectAtExit).Select(row => new HeldAsset(row.Id, row.Tag, row.Name, categories[row.CategoryId].Name, row.AssignedOn ?? today, row.BookValue(today, categories[row.CategoryId].DepreciationYears)))];
    }
}

/// <summary>Seeds an organisation's default asset categories, split between IT equipment and Admin inventory.</summary>
public sealed class AssetSeeder(AppDbContext dbContext)
{
    public async Task<int> SeedDefaultsAsync(CancellationToken cancellationToken = default)
    {
        HashSet<string> codes = [.. await dbContext.AssetCategories.IgnoreQueryFilters([Gggs.BuildingBlocks.Persistence.QueryFilters.SoftDelete]).Select(row => row.Code).ToListAsync(cancellationToken)];
        int added = 0;
        foreach ((string code, string name, int years, bool serial) in AssetDefaults.Categories.Where(row => !codes.Contains(row.Code)))
        {
            var category = AssetCategory.Create(code, name, years, serial);
            if (AssetDefaults.Classes.TryGetValue(code, out var kind))
            {
                category.Classify(kind.Module, kind.Tracking, kind.Prefix, kind.To, collectAtExit: kind.Tracking == InventoryTracking.Tracked);
            }

            dbContext.AssetCategories.Add(category);
            added++;
        }

        await dbContext.SaveChangesAsync(cancellationToken);
        return added;
    }
}
