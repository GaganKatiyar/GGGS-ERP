using Gggs.BuildingBlocks.Domain.Exceptions;
using Gggs.Modules.Assets.Domain;
using Shouldly;

namespace Gggs.Experience.UnitTests;

/// <summary>The IT / Admin split: categories, places, assigning to any holder, and stock.</summary>
public sealed class InventoryTests
{
    private static readonly DateOnly Today = new(2026, 11, 20);

    private static Asset Laptop()
        => Asset.Register("IT-LAP-0001", new AssetDetails(Guid.NewGuid(), "Dell Latitude 7440", null, null, "SN1", Today.AddMonths(-3), 90000m, null, null, null, null), AssetCondition.New);

    [Fact]
    public void A_category_is_classified_into_a_module_and_keeps_only_targets_that_fit_its_tracking()
    {
        var chairs = AssetCategory.Create("CHAIR", "Chair", 5, false);
        chairs.Classify(InventoryModule.Admin, InventoryTracking.Tracked, "ad-chr-", AssignTargets.Desk | AssignTargets.Room | AssignTargets.Department, collectAtExit: false);
        chairs.Module.ShouldBe(InventoryModule.Admin);
        chairs.EffectiveTagPrefix.ShouldBe("AD-CHR-");
        chairs.AssignableTo.ShouldBe(AssignTargets.Desk | AssignTargets.Room);

        var paper = AssetCategory.Create("PAPER", "Paper", 0, false);
        paper.Classify(InventoryModule.Admin, InventoryTracking.Quantity, "X", AssignTargets.Department | AssignTargets.Client, collectAtExit: false);
        paper.AssignableTo.ShouldBe(AssignTargets.Department);
        paper.TagPrefix.ShouldBeNull();

        Should.Throw<DomainRuleException>(() => paper.Classify(InventoryModule.Admin, InventoryTracking.Quantity, null, AssignTargets.Client, false)).ErrorCode.ShouldBe("ASSET_CATEGORY_TARGETS");
        AssetCategory.Create("LAPTOP", "Laptop", 3, true).EffectiveTagPrefix.ShouldBe("AST-LAPT-");
    }

    [Fact]
    public void Places_nest_office_floor_then_rooms_desks_and_stores()
    {
        var office = InventoryPlace.Create(null, PlaceKind.Office, "Noida office", null, null, null, null);
        var floor = InventoryPlace.Create(office, PlaceKind.Floor, "Floor 3", null, null, null, null);
        var desk = InventoryPlace.Create(floor, PlaceKind.Desk, "3F-D12", null, 4, Guid.NewGuid(), null);
        desk.Capacity.ShouldBeNull();
        desk.OccupantEmployeeId.ShouldNotBeNull();
        desk.TakesAssignments.ShouldBeTrue();
        InventoryPlace.Create(office, PlaceKind.Store, "Store", null, null, null, null).TakesAssignments.ShouldBeFalse();

        Should.Throw<DomainRuleException>(() => InventoryPlace.Create(null, PlaceKind.Room, "Boardroom", null, 10, null, null)).ErrorCode.ShouldBe("PLACE_PARENT");
        Should.Throw<DomainRuleException>(() => InventoryPlace.Create(floor, PlaceKind.Floor, "Mezzanine", null, null, null, null)).ErrorCode.ShouldBe("PLACE_PARENT");
        Should.Throw<DomainRuleException>(() => InventoryPlace.Create(desk, PlaceKind.Room, "Inside a desk", null, null, null, null)).ErrorCode.ShouldBe("PLACE_PARENT");
    }

    [Fact]
    public void An_item_goes_to_an_employee_a_place_or_a_client_and_comes_back_clean()
    {
        Guid employee = Guid.NewGuid();
        Asset laptop = Laptop();
        laptop.AssignTo(new AssetHolder(HolderKind.Employee, employee, null, null, null, null), Today, null, "Charger, bag", AssetCondition.Good);
        laptop.HolderKind.ShouldBe(HolderKind.Employee);
        laptop.AssignedEmployeeId.ShouldBe(employee);
        laptop.Accessories.ShouldBe("Charger, bag");

        Should.Throw<DomainRuleException>(() => laptop.Acknowledge(Guid.NewGuid(), Today)).ErrorCode.ShouldBe("ASSET_ACKNOWLEDGE");
        laptop.Acknowledge(employee, Today);
        laptop.AcknowledgedOn.ShouldBe(Today);

        Guid store = Guid.NewGuid();
        laptop.Return(AssetCondition.Good, store);
        laptop.Status.ShouldBe(AssetStatus.InStock);
        laptop.HolderKind.ShouldBe(HolderKind.None);
        laptop.AssignedEmployeeId.ShouldBeNull();
        laptop.Accessories.ShouldBeNull();
        laptop.StorePlaceId.ShouldBe(store);

        Guid desk = Guid.NewGuid();
        laptop.AssignTo(new AssetHolder(HolderKind.Place, null, desk, null, null, null), Today, null, null, null);
        laptop.PlaceId.ShouldBe(desk);
        laptop.AssignedEmployeeId.ShouldBeNull();
        laptop.StorePlaceId.ShouldBeNull();
    }

    [Fact]
    public void A_client_placement_needs_the_client_and_a_return_date()
    {
        Asset laptop = Laptop();
        Should.Throw<DomainRuleException>(() => laptop.AssignTo(new AssetHolder(HolderKind.Client, null, null, null, null, null), Today, Today.AddMonths(4), null, null)).ErrorCode.ShouldBe("ASSET_HOLDER");
        Should.Throw<DomainRuleException>(() => laptop.AssignTo(new AssetHolder(HolderKind.Client, null, null, Guid.NewGuid(), null, "Gurugram"), Today, null, null, null)).ErrorCode.ShouldBe("ASSET_RETURN_DATE");
        Should.Throw<DomainRuleException>(() => laptop.AssignTo(new AssetHolder(HolderKind.Client, null, null, Guid.NewGuid(), null, "Gurugram"), Today, Today.AddDays(-1), null, null)).ErrorCode.ShouldBe("ASSET_RETURN_DATE");

        laptop.AssignTo(new AssetHolder(HolderKind.Client, null, null, Guid.NewGuid(), null, "Gurugram"), Today, Today.AddMonths(4), null, null);
        laptop.ClientSite.ShouldBe("Gurugram");
        laptop.SendForRepair("Dell warranty", Today.AddDays(7));
        laptop.ClientId.ShouldBeNull();
        laptop.RepairVendor.ShouldBe("Dell warranty");
        laptop.Repaired(AssetCondition.Good);
        laptop.RepairVendor.ShouldBeNull();
    }

    [Fact]
    public void Stock_is_received_issued_without_going_below_zero_and_counted()
    {
        var paper = StockItem.Create(Guid.NewGuid(), "A4 paper", "reams", Guid.NewGuid(), 20);
        paper.Receive(30);
        paper.Issue(8);
        paper.Quantity.ShouldBe(22);
        paper.IsLow.ShouldBeFalse();
        Should.Throw<DomainRuleException>(() => paper.Issue(23)).ErrorCode.ShouldBe("STOCK_SHORT");
        Should.Throw<DomainRuleException>(() => paper.Receive(0)).ErrorCode.ShouldBe("STOCK_QUANTITY");
        paper.Count(18).ShouldBe(-4);
        paper.IsLow.ShouldBeTrue();
    }

    [Fact]
    public void An_issue_says_who_got_the_stock()
    {
        Guid item = Guid.NewGuid();
        Should.Throw<DomainRuleException>(() => StockMovement.Issued(item, 2, Today, IssueTarget.Room, Guid.NewGuid(), null, null, null, null, null)).ErrorCode.ShouldBe("STOCK_TARGET");
        StockMovement issued = StockMovement.Issued(item, 2, Today, IssueTarget.Department, Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), "Daily use", null, null);
        issued.Quantity.ShouldBe(-2);
        issued.EmployeeId.ShouldBeNull();
        issued.PlaceId.ShouldBeNull();
        issued.DepartmentId.ShouldNotBeNull();
    }
}
