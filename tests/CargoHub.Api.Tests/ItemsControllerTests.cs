using CargoHub.Api.Controllers;
using CargoHub.Api.Data;
using CargoHub.Api.Domain;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace CargoHub.Api.Tests;

public class ItemsControllerTests
{
    // Creates a separate in-memory database for each test.
    private static CargoHubDbContext CreateDatabase()
    {
        var options = new DbContextOptionsBuilder<CargoHubDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;

        return new CargoHubDbContext(options);
    }

    // Creates a test item with default values.
    private static Item NewItem(int id = 1) => new()
    {
        Id = id,
        Code = "ITEM-001",
        Description = "Test Item",
        Barcode = "123456789",
        ModelNumber = "MODEL-001",
        CommodityCode = "COM-001",
        UnitWeight = 2.5m,
        ItemLineId = 1,
        ItemGroupId = 1,
        ItemTypeId = 1,
        MinPurchaseQty = 5,
        CaseSize = 10,
        PackagingType = "Box",
        OrderMultiple = 5,
        SupplierId = 1,
        SupplierSku = "SUP-001"
    };

    // Creates a test inventory record for an item and location.
    private static Inventory NewInventory(
        int itemId = 1,
        int locationId = 1) => new()
    {
        ItemId = itemId,
        LocationId = locationId,
        QuantityOnHand = 100,
        QuantityExpected = 20,
        QuantityOrdered = 30,
        QuantityAllocated = 10
    };

    // Verifies that all items are returned.
    [Fact]
    public async Task GetItems_ReturnsAllItems()
    {
        await using var db = CreateDatabase();

        db.Items.Add(NewItem(1));
        db.Items.Add(NewItem(2));
        await db.SaveChangesAsync();

        var controller = new ItemsController(db);
        var action = await controller.GetItems(null, null, null, null);

        var result = Assert.IsType<OkObjectResult>(action.Result);
        var items = Assert.IsAssignableFrom<IEnumerable<Item>>(result.Value);

        Assert.Equal(2, items.Count());
    }

    // Verifies that the first page contains the requested number of items.
    [Fact]
    public async Task GetItems_ReturnsFirstPage()
    {
        await using var db = CreateDatabase();
        db.Items.AddRange(NewItem(1), NewItem(2), NewItem(3));
        await db.SaveChangesAsync();

        var controller = new ItemsController(db);
        var result = await controller.GetItems(null, null, null, null, page: 1, size: 2);

        var okResult = Assert.IsType<OkObjectResult>(result.Result);
        var items = Assert.IsAssignableFrom<IEnumerable<Item>>(okResult.Value);

        Assert.Equal(new[] { 1, 2 }, items.Select(item => item.Id));
    }

    // Verifies that pagination returns the correct items on the second page.
    [Fact]
    public async Task GetItems_ReturnsSecondPage()
    {
        await using var db = CreateDatabase();
        db.Items.AddRange(NewItem(1), NewItem(2), NewItem(3));
        await db.SaveChangesAsync();

        var controller = new ItemsController(db);
        var result = await controller.GetItems(null, null, null, null, page: 2, size: 2);

        var okResult = Assert.IsType<OkObjectResult>(result.Result);
        var items = Assert.IsAssignableFrom<IEnumerable<Item>>(okResult.Value);

        Assert.Equal(new[] { 3 }, items.Select(item => item.Id));
    }

    // Verifies that page numbers outside the allowed range return Bad Request.
    [Theory]
    [InlineData(0)]
    [InlineData(1_000_001)]
    public async Task GetItems_InvalidPage_ReturnsBadRequest(int page)
    {
        await using var db = CreateDatabase();
        var controller = new ItemsController(db);

        var result = await controller.GetItems(null, null, null, null, page: page);

        Assert.IsType<BadRequestObjectResult>(result.Result);
    }

    // Verifies that page sizes outside the allowed range return Bad Request.
    [Theory]
    [InlineData(0)]
    [InlineData(101)]
    public async Task GetItems_InvalidSize_ReturnsBadRequest(int size)
    {
        await using var db = CreateDatabase();
        var controller = new ItemsController(db);

        var result = await controller.GetItems(null, null, null, null, size: size);

        Assert.IsType<BadRequestObjectResult>(result.Result);
    }

    // Verifies that only items within the requested date range are returned.
    [Fact]
    public async Task GetItems_FilterByDateRange_ReturnsMatchingItems()
    {
        await using var db = CreateDatabase();

        var first = NewItem(1);
        first.UpdatedAt = new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);

        var second = NewItem(2);
        second.UpdatedAt = new DateTimeOffset(2026, 1, 31, 23, 59, 0, TimeSpan.Zero);

        var third = NewItem(3);
        third.UpdatedAt = new DateTimeOffset(2026, 2, 1, 0, 0, 0, TimeSpan.Zero);

        db.Items.AddRange(first, second, third);
        await db.SaveChangesAsync();

        var controller = new ItemsController(db);

        var result = await controller.GetItems(
            null, null, null, null,
            from: new DateOnly(2026, 1, 1),
            to: new DateOnly(2026, 1, 31));

        var okResult = Assert.IsType<OkObjectResult>(result.Result);
        var items = Assert.IsAssignableFrom<IEnumerable<Item>>(okResult.Value);

        Assert.Equal(new[] { 1, 2 }, items.Select(item => item.Id));
    }

    // Verifies that a date range with the start date after the end date is rejected.
    [Fact]
    public async Task GetItems_InvalidDateRange_ReturnsBadRequest()
    {
        await using var db = CreateDatabase();
        var controller = new ItemsController(db);

        var result = await controller.GetItems(
            null, null, null, null,
            from: new DateOnly(2026, 2, 1),
            to: new DateOnly(2026, 1, 1));

        Assert.IsType<BadRequestObjectResult>(result.Result);
    }

    // Verifies that a valid date range without matching items returns an empty list.
    [Fact]
    public async Task GetItems_DateRangeWithoutMatches_ReturnsEmptyList()
    {
        await using var db = CreateDatabase();

        var item = NewItem(1);
        item.UpdatedAt = new DateTimeOffset(2025, 1, 1, 0, 0, 0, TimeSpan.Zero);

        db.Items.Add(item);
        await db.SaveChangesAsync();

        var controller = new ItemsController(db);

        var result = await controller.GetItems(
            null, null, null, null,
            from: new DateOnly(2026, 1, 1),
            to: new DateOnly(2026, 1, 31));

        var okResult = Assert.IsType<OkObjectResult>(result.Result);
        var items = Assert.IsAssignableFrom<IEnumerable<Item>>(okResult.Value);

        Assert.Empty(items);
    }

    // Verifies that items are sorted by ID in ascending order.
    [Fact]
    public async Task GetItems_SortAscending_ReturnsItemsInAscendingOrder()
    {
        await using var db = CreateDatabase();
        db.Items.AddRange(NewItem(3), NewItem(1), NewItem(2));
        await db.SaveChangesAsync();

        var controller = new ItemsController(db);

        var result = await controller.GetItems(
            null, null, null, null, sort: "asc", sortBy: "id");

        var okResult = Assert.IsType<OkObjectResult>(result.Result);
        var items = Assert.IsAssignableFrom<IEnumerable<Item>>(okResult.Value);

        Assert.Equal(new[] { 1, 2, 3 }, items.Select(item => item.Id));
    }

    // Verifies that items are sorted by ID in descending order.
    [Fact]
    public async Task GetItems_SortDescending_ReturnsItemsInDescendingOrder()
    {
        await using var db = CreateDatabase();
        db.Items.AddRange(NewItem(1), NewItem(2), NewItem(3));
        await db.SaveChangesAsync();

        var controller = new ItemsController(db);

        var result = await controller.GetItems(
            null, null, null, null, sort: "desc", sortBy: "id");

        var okResult = Assert.IsType<OkObjectResult>(result.Result);
        var items = Assert.IsAssignableFrom<IEnumerable<Item>>(okResult.Value);

        Assert.Equal(new[] { 3, 2, 1 }, items.Select(item => item.Id));
    }

    // Verifies that unsupported sorting directions return Bad Request.
    [Theory]
    [InlineData("random")]
    [InlineData("ascending")]
    public async Task GetItems_InvalidSortDirection_ReturnsBadRequest(string sort)
    {
        await using var db = CreateDatabase();
        var controller = new ItemsController(db);

        var result = await controller.GetItems(
            null, null, null, null, sort: sort);

        Assert.IsType<BadRequestObjectResult>(result.Result);
    }

    // Verifies that sorting by a field that is not allowed is rejected.
    [Fact]
    public async Task GetItems_InvalidSortField_ReturnsBadRequest()
    {
        await using var db = CreateDatabase();
        var controller = new ItemsController(db);

        var result = await controller.GetItems(
            null, null, null, null, sortBy: "supplierId");

        Assert.IsType<BadRequestObjectResult>(result.Result);
    }

    // Verifies that filtering, sorting and pagination work together correctly.
    [Fact]
    public async Task GetItems_CombinedFiltersAndSorting_ReturnsCorrectPage()
    {
        await using var db = CreateDatabase();

        var first = NewItem(1);
        first.UpdatedAt = new DateTimeOffset(2026, 1, 5, 0, 0, 0, TimeSpan.Zero);

        var second = NewItem(2);
        second.UpdatedAt = new DateTimeOffset(2026, 1, 10, 0, 0, 0, TimeSpan.Zero);

        var third = NewItem(3);
        third.UpdatedAt = new DateTimeOffset(2026, 1, 15, 0, 0, 0, TimeSpan.Zero);

        var fourth = NewItem(4);
        fourth.UpdatedAt = new DateTimeOffset(2026, 2, 1, 0, 0, 0, TimeSpan.Zero);

        db.Items.AddRange(first, second, third, fourth);
        await db.SaveChangesAsync();

        var controller = new ItemsController(db);

        var result = await controller.GetItems(
            null, null, null, null,
            page: 2,
            size: 1,
            from: new DateOnly(2026, 1, 1),
            to: new DateOnly(2026, 1, 31),
            sort: "desc",
            sortBy: "updatedAt");

        var okResult = Assert.IsType<OkObjectResult>(result.Result);
        var items = Assert.IsAssignableFrom<IEnumerable<Item>>(okResult.Value);

        Assert.Equal(new[] { 2 }, items.Select(item => item.Id));
    }

    // Verifies that filtering by item line returns only matching items.
    [Fact]
    public async Task GetItems_FilterByItemLine_ReturnsMatchingItems()
    {
        await using var db = CreateDatabase();

        var first = NewItem(1);
        var second = NewItem(2);
        second.ItemLineId = 2;

        db.Items.AddRange(first, second);
        await db.SaveChangesAsync();

        var controller = new ItemsController(db);
        var action = await controller.GetItems(1, null, null, null);

        var result = Assert.IsType<OkObjectResult>(action.Result);
        var items = Assert.IsAssignableFrom<IEnumerable<Item>>(result.Value);

        Assert.Single(items);
        Assert.Equal(1, items.First().Id);
    }

    // Verifies that filtering by item group returns only matching items.
    [Fact]
    public async Task GetItems_FilterByItemGroup_ReturnsMatchingItems()
    {
        await using var db = CreateDatabase();

        var first = NewItem(1);
        var second = NewItem(2);
        second.ItemGroupId = 2;

        db.Items.AddRange(first, second);
        await db.SaveChangesAsync();

        var controller = new ItemsController(db);
        var action = await controller.GetItems(null, 1, null, null);

        var result = Assert.IsType<OkObjectResult>(action.Result);
        var items = Assert.IsAssignableFrom<IEnumerable<Item>>(result.Value);

        Assert.Single(items);
        Assert.Equal(1, items.First().Id);
    }

    // Verifies that filtering by item type returns only matching items.
    [Fact]
    public async Task GetItems_FilterByItemType_ReturnsMatchingItems()
    {
        await using var db = CreateDatabase();

        var first = NewItem(1);
        var second = NewItem(2);
        second.ItemTypeId = 2;

        db.Items.AddRange(first, second);
        await db.SaveChangesAsync();

        var controller = new ItemsController(db);
        var action = await controller.GetItems(null, null, 1, null);

        var result = Assert.IsType<OkObjectResult>(action.Result);
        var items = Assert.IsAssignableFrom<IEnumerable<Item>>(result.Value);

        Assert.Single(items);
        Assert.Equal(1, items.First().Id);
    }

    // Verifies that filtering by supplier returns only matching items.
    [Fact]
    public async Task GetItems_FilterBySupplier_ReturnsMatchingItems()
    {
        await using var db = CreateDatabase();

        var first = NewItem(1);
        var second = NewItem(2);
        second.SupplierId = 2;

        db.Items.AddRange(first, second);
        await db.SaveChangesAsync();

        var controller = new ItemsController(db);
        var action = await controller.GetItems(null, null, null, 1);

        var result = Assert.IsType<OkObjectResult>(action.Result);
        var items = Assert.IsAssignableFrom<IEnumerable<Item>>(result.Value);

        Assert.Single(items);
        Assert.Equal(1, items.First().Id);
    }

    // Verifies that an existing item can be retrieved by ID.
    [Fact]
    public async Task GetItem_ReturnsExistingItem()
    {
        await using var db = CreateDatabase();
        db.Items.Add(NewItem(1));
        await db.SaveChangesAsync();

        var controller = new ItemsController(db);
        var action = await controller.GetItem(1);

        var result = Assert.IsType<OkObjectResult>(action.Result);
        var item = Assert.IsType<Item>(result.Value);

        Assert.Equal(1, item.Id);
        Assert.Equal("Test Item", item.Description);
    }

    // Verifies that requesting an unknown item ID returns Not Found.
    [Fact]
    public async Task GetItem_UnknownId_ReturnsNotFound()
    {
        await using var db = CreateDatabase();
        var controller = new ItemsController(db);

        var action = await controller.GetItem(999);

        Assert.IsType<NotFoundResult>(action.Result);
    }

    // Verifies that only inventory records belonging to the requested item are returned.
    [Fact]
    public async Task GetInventoriesForItem_ReturnsMatchingInventories()
    {
        await using var db = CreateDatabase();

        db.Items.AddRange(NewItem(1), NewItem(2));
        db.Inventories.AddRange(
            NewInventory(1, 1),
            NewInventory(1, 2),
            NewInventory(2, 1));

        await db.SaveChangesAsync();

        var controller = new ItemsController(db);
        var action = await controller.GetInventoriesForItem(1);

        var result = Assert.IsType<OkObjectResult>(action.Result);
        var inventories = Assert.IsAssignableFrom<IEnumerable<Inventory>>(result.Value);

        Assert.Equal(2, inventories.Count());
        Assert.All(inventories, inventory => Assert.Equal(1, inventory.ItemId));
    }

    // Verifies that inventory pagination returns the requested page.
    [Fact]
    public async Task GetInventoriesForItem_ReturnsRequestedPage()
    {
        await using var db = CreateDatabase();

        db.Items.Add(NewItem(1));
        db.Inventories.AddRange(
            NewInventory(1, 1),
            NewInventory(1, 2),
            NewInventory(1, 3));

        await db.SaveChangesAsync();

        var controller = new ItemsController(db);
        var action = await controller.GetInventoriesForItem(1, page: 2, size: 1);

        var result = Assert.IsType<OkObjectResult>(action.Result);
        var inventories = Assert.IsAssignableFrom<IEnumerable<Inventory>>(result.Value);

        var inventory = Assert.Single(inventories);
        Assert.Equal(2, inventory.LocationId);
    }

    // Verifies that inventory records can be sorted by location ID in descending order.
    [Fact]
    public async Task GetInventoriesForItem_SortDescending_ReturnsDescendingLocationIds()
    {
        await using var db = CreateDatabase();

        db.Items.Add(NewItem(1));
        db.Inventories.AddRange(
            NewInventory(1, 1),
            NewInventory(1, 2),
            NewInventory(1, 3));

        await db.SaveChangesAsync();

        var controller = new ItemsController(db);
        var action = await controller.GetInventoriesForItem(
            1, sort: "desc", sortBy: "locationId");

        var result = Assert.IsType<OkObjectResult>(action.Result);
        var inventories = Assert.IsAssignableFrom<IEnumerable<Inventory>>(result.Value);

        Assert.Equal(new[] { 3, 2, 1 }, inventories.Select(x => x.LocationId));
    }

    // Verifies that invalid pagination parameters for inventory return Bad Request.
    [Theory]
    [InlineData(0, 20)]
    [InlineData(1, 101)]
    public async Task GetInventoriesForItem_InvalidPagination_ReturnsBadRequest(
        int page, int size)
    {
        await using var db = CreateDatabase();

        db.Items.Add(NewItem(1));
        await db.SaveChangesAsync();

        var controller = new ItemsController(db);
        var action = await controller.GetInventoriesForItem(
            1, page: page, size: size);

        Assert.IsType<BadRequestObjectResult>(action.Result);
    }

    // Verifies that unsupported inventory sorting parameters return Bad Request.
    [Theory]
    [InlineData("random", "id")]
    [InlineData("asc", "name")]
    public async Task GetInventoriesForItem_InvalidSortParameters_ReturnsBadRequest(
        string sort, string sortBy)
    {
        await using var db = CreateDatabase();

        db.Items.Add(NewItem(1));
        db.Inventories.Add(NewInventory(1, 1));
        await db.SaveChangesAsync();

        var controller = new ItemsController(db);
        var action = await controller.GetInventoriesForItem(
            1, sort: sort, sortBy: sortBy);

        Assert.IsType<BadRequestObjectResult>(action.Result);
    }

    // Verifies that requesting inventory for an unknown item returns Not Found.
    [Fact]
    public async Task GetInventoriesForItem_UnknownId_ReturnsNotFound()
    {
        await using var db = CreateDatabase();
        var controller = new ItemsController(db);

        var action = await controller.GetInventoriesForItem(999);

        Assert.IsType<NotFoundResult>(action.Result);
    }

    // Verifies that inventory totals are calculated correctly for an item.
    [Fact]
    public async Task GetInventoryTotalsForItem_ReturnsCorrectTotals()
    {
        await using var db = CreateDatabase();

        db.Items.Add(NewItem(1));
        db.Inventories.AddRange(
            NewInventory(1, 1),
            new Inventory
            {
                ItemId = 1,
                LocationId = 2,
                QuantityOnHand = 200,
                QuantityExpected = 30,
                QuantityOrdered = 40,
                QuantityAllocated = 20
            });

        await db.SaveChangesAsync();

        var controller = new ItemsController(db);
        var result = await controller.GetInventoryTotalsForItem(1);

        var response = Assert.IsType<OkObjectResult>(result);
        Assert.NotNull(response.Value);

        var totals = response.Value;

        Assert.Equal(50, (int)totals.GetType()
            .GetProperty("total_expected")!.GetValue(totals)!);

        Assert.Equal(70, (int)totals.GetType()
            .GetProperty("total_ordered")!.GetValue(totals)!);

        Assert.Equal(30, (int)totals.GetType()
            .GetProperty("total_allocated")!.GetValue(totals)!);

        Assert.Equal(270, (int)totals.GetType()
            .GetProperty("total_available")!.GetValue(totals)!);
    }

    // Verifies that requesting inventory totals for an unknown item returns Not Found.
    [Fact]
    public async Task GetInventoryTotalsForItem_UnknownId_ReturnsNotFound()
    {
        await using var db = CreateDatabase();
        var controller = new ItemsController(db);

        var result = await controller.GetInventoryTotalsForItem(999);

        Assert.IsType<NotFoundResult>(result);
    }

    // Verifies that the endpoint returns the IDs of items belonging to the requested item line.
    [Fact]
    public async Task GetItemsForItemLine_ReturnsMatchingItemIds()
    {
        await using var db = CreateDatabase();

        var first = NewItem(1);
        var second = NewItem(2);
        second.ItemLineId = 2;

        db.Items.AddRange(first, second);
        await db.SaveChangesAsync();

        var controller = new ItemsController(db);
        var action = await controller.GetItemsForItemLine(1);

        var result = Assert.IsType<OkObjectResult>(action.Result);
        var itemIds = Assert.IsAssignableFrom<IEnumerable<int>>(result.Value);

        Assert.Equal(new[] { 1 }, itemIds);
    }

    // Verifies that pagination returns the requested item IDs for an item line.
    [Fact]
    public async Task GetItemsForItemLine_ReturnsRequestedPage()
    {
        await using var db = CreateDatabase();

        db.Items.AddRange(NewItem(1), NewItem(2), NewItem(3));
        await db.SaveChangesAsync();

        var controller = new ItemsController(db);
        var action = await controller.GetItemsForItemLine(1, page: 2, size: 1);

        var result = Assert.IsType<OkObjectResult>(action.Result);
        var itemIds = Assert.IsAssignableFrom<IEnumerable<int>>(result.Value);

        Assert.Equal(new[] { 2 }, itemIds);
    }

    // Verifies that item IDs for an item line can be sorted in descending order.
    [Fact]
    public async Task GetItemsForItemLine_SortDescending_ReturnsDescendingIds()
    {
        await using var db = CreateDatabase();

        db.Items.AddRange(NewItem(1), NewItem(2), NewItem(3));
        await db.SaveChangesAsync();

        var controller = new ItemsController(db);
        var action = await controller.GetItemsForItemLine(1, sort: "desc");

        var result = Assert.IsType<OkObjectResult>(action.Result);
        var itemIds = Assert.IsAssignableFrom<IEnumerable<int>>(result.Value);

        Assert.Equal(new[] { 3, 2, 1 }, itemIds);
    }

    // Verifies that invalid pagination parameters for an item line return Bad Request.
    [Theory]
    [InlineData(0, 20)]
    [InlineData(1, 101)]
    public async Task GetItemsForItemLine_InvalidPagination_ReturnsBadRequest(
        int page, int size)
    {
        await using var db = CreateDatabase();

        db.Items.Add(NewItem(1));
        await db.SaveChangesAsync();

        var controller = new ItemsController(db);
        var action = await controller.GetItemsForItemLine(
            1, page: page, size: size);

        Assert.IsType<BadRequestObjectResult>(action.Result);
    }

    // Verifies that unsupported sorting parameters for an item line return Bad Request.
    [Theory]
    [InlineData("random", "id")]
    [InlineData("asc", "name")]
    public async Task GetItemsForItemLine_InvalidSortParameters_ReturnsBadRequest(
        string sort, string sortBy)
    {
        await using var db = CreateDatabase();

        db.Items.Add(NewItem(1));
        await db.SaveChangesAsync();

        var controller = new ItemsController(db);
        var action = await controller.GetItemsForItemLine(
            1, sort: sort, sortBy: sortBy);

        Assert.IsType<BadRequestObjectResult>(action.Result);
    }

    // Verifies that the endpoint returns the IDs of items belonging to the requested item group.
    [Fact]
    public async Task GetItemsItemGroup_ReturnsMatchingItemIds()
    {
        await using var db = CreateDatabase();

        var first = NewItem(1);
        var second = NewItem(2);
        second.ItemGroupId = 2;

        db.Items.AddRange(first, second);
        await db.SaveChangesAsync();

        var controller = new ItemsController(db);
        var action = await controller.GetItemsItemGroup(1);

        var result = Assert.IsType<OkObjectResult>(action.Result);
        var itemIds = Assert.IsAssignableFrom<IEnumerable<int>>(result.Value);

        Assert.Equal(new[] { 1 }, itemIds);
    }

    // Verifies that pagination returns the requested item IDs for an item group.
    [Fact]
    public async Task GetItemsItemGroup_ReturnsRequestedPage()
    {
        await using var db = CreateDatabase();
        db.Items.AddRange(NewItem(1), NewItem(2), NewItem(3));
        await db.SaveChangesAsync();

        var controller = new ItemsController(db);
        var action = await controller.GetItemsItemGroup(1, page: 2, size: 1);

        var result = Assert.IsType<OkObjectResult>(action.Result);
        var itemIds = Assert.IsAssignableFrom<IEnumerable<int>>(result.Value);

        Assert.Equal(new[] { 2 }, itemIds);
    }

    // Verifies that item IDs for an item group can be sorted in descending order.
    [Fact]
    public async Task GetItemsItemGroup_SortDescending_ReturnsDescendingIds()
    {
        await using var db = CreateDatabase();
        db.Items.AddRange(NewItem(1), NewItem(2), NewItem(3));
        await db.SaveChangesAsync();

        var controller = new ItemsController(db);
        var action = await controller.GetItemsItemGroup(1, sort: "desc");

        var result = Assert.IsType<OkObjectResult>(action.Result);
        var itemIds = Assert.IsAssignableFrom<IEnumerable<int>>(result.Value);

        Assert.Equal(new[] { 3, 2, 1 }, itemIds);
    }

    // Verifies that invalid pagination parameters for an item group return Bad Request.
    [Theory]
    [InlineData(0, 20)]
    [InlineData(1, 101)]
    public async Task GetItemsItemGroup_InvalidPagination_ReturnsBadRequest(
        int page, int size)
    {
        await using var db = CreateDatabase();
        db.Items.Add(NewItem(1));
        await db.SaveChangesAsync();

        var controller = new ItemsController(db);
        var action = await controller.GetItemsItemGroup(
            1, page: page, size: size);

        Assert.IsType<BadRequestObjectResult>(action.Result);
    }

    // Verifies that unsupported sorting parameters for an item group return Bad Request.
    [Theory]
    [InlineData("random", "id")]
    [InlineData("asc", "name")]
    public async Task GetItemsItemGroup_InvalidSortParameters_ReturnsBadRequest(
        string sort, string sortBy)
    {
        await using var db = CreateDatabase();
        db.Items.Add(NewItem(1));
        await db.SaveChangesAsync();

        var controller = new ItemsController(db);
        var action = await controller.GetItemsItemGroup(
            1, sort: sort, sortBy: sortBy);

        Assert.IsType<BadRequestObjectResult>(action.Result);
    }

    // Verifies that the endpoint returns the IDs of items belonging to the requested item type.
    [Fact]
    public async Task GetItemsForItemType_ReturnsMatchingItemIds()
    {
        await using var db = CreateDatabase();

        var first = NewItem(1);
        var second = NewItem(2);
        second.ItemTypeId = 2;

        db.Items.AddRange(first, second);
        await db.SaveChangesAsync();

        var controller = new ItemsController(db);
        var action = await controller.GetItemsForItemType(1);

        var result = Assert.IsType<OkObjectResult>(action.Result);
        var itemIds = Assert.IsAssignableFrom<IEnumerable<int>>(result.Value);

        Assert.Equal(new[] { 1 }, itemIds);
    }

    // Verifies that pagination returns the requested item IDs for an item type.
    [Fact]
    public async Task GetItemsForItemType_ReturnsRequestedPage()
    {
        await using var db = CreateDatabase();
        db.Items.AddRange(NewItem(1), NewItem(2), NewItem(3));
        await db.SaveChangesAsync();

        var controller = new ItemsController(db);
        var action = await controller.GetItemsForItemType(1, page: 2, size: 1);

        var result = Assert.IsType<OkObjectResult>(action.Result);
        var itemIds = Assert.IsAssignableFrom<IEnumerable<int>>(result.Value);

        Assert.Equal(new[] { 2 }, itemIds);
    }

    // Verifies that item IDs for an item type can be sorted in descending order.
    [Fact]
    public async Task GetItemsForItemType_SortDescending_ReturnsDescendingIds()
    {
        await using var db = CreateDatabase();
        db.Items.AddRange(NewItem(1), NewItem(2), NewItem(3));
        await db.SaveChangesAsync();

        var controller = new ItemsController(db);
        var action = await controller.GetItemsForItemType(1, sort: "desc");

        var result = Assert.IsType<OkObjectResult>(action.Result);
        var itemIds = Assert.IsAssignableFrom<IEnumerable<int>>(result.Value);

        Assert.Equal(new[] { 3, 2, 1 }, itemIds);
    }

    // Verifies that invalid pagination parameters for an item type return Bad Request.
    [Theory]
    [InlineData(0, 20)]
    [InlineData(1, 101)]
    public async Task GetItemsForItemType_InvalidPagination_ReturnsBadRequest(
        int page, int size)
    {
        await using var db = CreateDatabase();
        db.Items.Add(NewItem(1));
        await db.SaveChangesAsync();

        var controller = new ItemsController(db);
        var action = await controller.GetItemsForItemType(
            1, page: page, size: size);

        Assert.IsType<BadRequestObjectResult>(action.Result);
    }

    // Verifies that unsupported sorting parameters for an item type return Bad Request.
    [Theory]
    [InlineData("random", "id")]
    [InlineData("asc", "name")]
    public async Task GetItemsForItemType_InvalidSortParameters_ReturnsBadRequest(
        string sort, string sortBy)
    {
        await using var db = CreateDatabase();
        db.Items.Add(NewItem(1));
        await db.SaveChangesAsync();

        var controller = new ItemsController(db);
        var action = await controller.GetItemsForItemType(
            1, sort: sort, sortBy: sortBy);

        Assert.IsType<BadRequestObjectResult>(action.Result);
    }

    // Verifies that filtering by supplier returns only items belonging to that supplier.
    [Fact]
    public async Task GetItemsForSupplier_ReturnsMatchingItems()
    {
        await using var db = CreateDatabase();

        var first = NewItem(1);
        var second = NewItem(2);
        second.SupplierId = 2;

        db.Items.AddRange(first, second);
        await db.SaveChangesAsync();

        var controller = new ItemsController(db);
        var action = await controller.GetItemsForSupplier(1);

        var result = Assert.IsType<OkObjectResult>(action.Result);
        var items = Assert.IsAssignableFrom<IEnumerable<Item>>(result.Value);

        Assert.Single(items);
        Assert.Equal(1, items.First().Id);
    }

    // Verifies that pagination returns the requested items for a supplier.
    [Fact]
    public async Task GetItemsForSupplier_ReturnsRequestedPage()
    {
        await using var db = CreateDatabase();
        db.Items.AddRange(NewItem(1), NewItem(2), NewItem(3));
        await db.SaveChangesAsync();

        var controller = new ItemsController(db);
        var action = await controller.GetItemsForSupplier(1, page: 2, size: 1);

        var result = Assert.IsType<OkObjectResult>(action.Result);
        var items = Assert.IsAssignableFrom<IEnumerable<Item>>(result.Value);

        Assert.Equal(new[] { 2 }, items.Select(item => item.Id));
    }

    // Verifies that items for a supplier can be sorted in descending order.
    [Fact]
    public async Task GetItemsForSupplier_SortDescending_ReturnsDescendingIds()
    {
        await using var db = CreateDatabase();
        db.Items.AddRange(NewItem(1), NewItem(2), NewItem(3));
        await db.SaveChangesAsync();

        var controller = new ItemsController(db);
        var action = await controller.GetItemsForSupplier(1, sort: "desc");

        var result = Assert.IsType<OkObjectResult>(action.Result);
        var items = Assert.IsAssignableFrom<IEnumerable<Item>>(result.Value);

        Assert.Equal(new[] { 3, 2, 1 }, items.Select(item => item.Id));
    }

    // Verifies that invalid pagination parameters for a supplier return Bad Request.
    [Theory]
    [InlineData(0, 20)]
    [InlineData(1, 101)]
    public async Task GetItemsForSupplier_InvalidPagination_ReturnsBadRequest(
        int page, int size)
    {
        await using var db = CreateDatabase();
        db.Items.Add(NewItem(1));
        await db.SaveChangesAsync();

        var controller = new ItemsController(db);
        var action = await controller.GetItemsForSupplier(
            1, page: page, size: size);

        Assert.IsType<BadRequestObjectResult>(action.Result);
    }

    // Verifies that unsupported sorting parameters for a supplier return Bad Request.
    [Theory]
    [InlineData("random", "id")]
    [InlineData("asc", "name")]
    public async Task GetItemsForSupplier_InvalidSortParameters_ReturnsBadRequest(
        string sort, string sortBy)
    {
        await using var db = CreateDatabase();
        db.Items.Add(NewItem(1));
        await db.SaveChangesAsync();

        var controller = new ItemsController(db);
        var action = await controller.GetItemsForSupplier(
            1, sort: sort, sortBy: sortBy);

        Assert.IsType<BadRequestObjectResult>(action.Result);
    }

    // Verifies that a new item can be created and returns HTTP 201 Created.
    [Fact]
    public async Task AddItem_CreatesRecordAndReturns201()
    {
        await using var db = CreateDatabase();
        var controller = new ItemsController(db);

        var result = await controller.AddItem(NewItem());

        var created = Assert.IsType<ObjectResult>(result.Result);
        Assert.Equal(201, created.StatusCode);

        var item = await db.Items.SingleAsync();

        Assert.Equal(1, item.Id);
        Assert.Equal("Test Item", item.Description);
        Assert.True(item.CreatedAt > DateTimeOffset.MinValue);
        Assert.True(item.UpdatedAt > DateTimeOffset.MinValue);
    }

    // Verifies that an existing item can be updated with new values.
    [Fact]
    public async Task UpdateItem_UpdatesExistingRecord()
    {
        await using var db = CreateDatabase();
        db.Items.Add(NewItem(1));
        await db.SaveChangesAsync();

        var controller = new ItemsController(db);

        var updated = NewItem(1);
        updated.Description = "Updated Item";
        updated.Code = "ITEM-UPDATED";
        updated.SupplierId = 2;

        var result = await controller.UpdateItem(1, updated);

        var response = Assert.IsType<OkObjectResult>(result);
        var item = Assert.IsType<Item>(response.Value);

        Assert.Equal("Updated Item", item.Description);
        Assert.Equal("ITEM-UPDATED", item.Code);
        Assert.Equal(2, item.SupplierId);
    }

    // Verifies that updating an item that does not exist returns Not Found.
    [Fact]
    public async Task UpdateItem_UnknownId_ReturnsNotFound()
    {
        await using var db = CreateDatabase();
        var controller = new ItemsController(db);

        var result = await controller.UpdateItem(999, NewItem(999));

        Assert.IsType<NotFoundResult>(result);
        Assert.Empty(await db.Items.ToListAsync());
    }

    // Verifies that an existing item can be deleted.
    [Fact]
    public async Task DeleteItem_RemovesRecord()
    {
        await using var db = CreateDatabase();
        db.Items.Add(NewItem(1));
        await db.SaveChangesAsync();

        var controller = new ItemsController(db);
        var result = await controller.DeleteItem(1);

        Assert.IsType<OkResult>(result);
        Assert.Empty(await db.Items.ToListAsync());
    }

    // Verifies that deleting an item that does not exist returns Not Found.
    [Fact]
    public async Task DeleteItem_UnknownId_ReturnsNotFound()
    {
        await using var db = CreateDatabase();
        var controller = new ItemsController(db);

        var result = await controller.DeleteItem(999);

        Assert.IsType<NotFoundResult>(result);
    }
}
