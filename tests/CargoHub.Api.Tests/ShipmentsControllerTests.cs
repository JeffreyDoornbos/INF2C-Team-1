using CargoHub.Api.Controllers;
using CargoHub.Api.Data;
using CargoHub.Api.Domain;
using CargoHub.Api.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace CargoHub.Api.Tests;

public class ShipmentsControllerTests
{
    // Creates a new in-memory database for each test.
    private static CargoHubDbContext CreateDatabase()
    {
        var options = new DbContextOptionsBuilder<CargoHubDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;

        return new CargoHubDbContext(options);
    }

    // Creates the controller with its required services.
    private static ShipmentsController CreateController(CargoHubDbContext db)
    {
        var store = new ShipmentItemStore(db);
        var service = new ShipmentService(db, store);

        return new ShipmentsController(service);
    }

    // Creates a shipment with default test values.
    private static Shipment NewShipment(int id = 1) => new()
    {
        Id = id,
        Reference = $"SHIP-{id:D3}",
        ShipmentDate = new DateTimeOffset(2026, 1, id, 10, 0, 0, TimeSpan.Zero),
        ShipmentType = "I",
        ShipmentStatus = "Pending",
        CarrierName = "Test Carrier",
        ShippingMethod = "Road",
        PaymentType = "Automatic",
        StatusChangedAt = DateTimeOffset.UtcNow,
        CreatedAt = DateTimeOffset.UtcNow,
        UpdatedAt = DateTimeOffset.UtcNow
    };

    // Tests if all shipments are returned.
    [Fact]
    public async Task GetShipments_ReturnsAllShipments()
    {
        await using var db = CreateDatabase();

        db.Set<Shipment>().AddRange(
            NewShipment(1),
            NewShipment(2));

        await db.SaveChangesAsync();

        var controller = CreateController(db);
        var action = await controller.GetShipments();

        var result = Assert.IsType<OkObjectResult>(action);
        var shipments = Assert.IsAssignableFrom<IEnumerable<CargoHub.Api.Contracts.ShipmentResponse>>(result.Value);

        Assert.Equal(2, shipments.Count());
    }

    // Verifies that the first page returns only the requested number of shipments.
    [Fact]
    public async Task GetShipments_ReturnsFirstPage()
    {
        await using var db = CreateDatabase();

        db.Set<Shipment>().AddRange(
            NewShipment(1),
            NewShipment(2),
            NewShipment(3));

        await db.SaveChangesAsync();

        var controller = CreateController(db);
        var action = await controller.GetShipments(page: 1, size: 2);

        var result = Assert.IsType<OkObjectResult>(action);
        var shipments = Assert.IsAssignableFrom<IEnumerable<CargoHub.Api.Contracts.ShipmentResponse>>(result.Value);

        Assert.Equal(new[] { 1, 2 }, shipments.Select(x => x.Id));
    }

    // Verifies that the second page returns the remaining shipments.
    [Fact]
    public async Task GetShipments_ReturnsSecondPage()
    {
        await using var db = CreateDatabase();

        db.Set<Shipment>().AddRange(
            NewShipment(1),
            NewShipment(2),
            NewShipment(3));

        await db.SaveChangesAsync();

        var controller = CreateController(db);
        var action = await controller.GetShipments(page: 2, size: 2);

        var result = Assert.IsType<OkObjectResult>(action);
        var shipments = Assert.IsAssignableFrom<IEnumerable<CargoHub.Api.Contracts.ShipmentResponse>>(result.Value);

        Assert.Equal(new[] { 3 }, shipments.Select(x => x.Id));
    }

    // Verifies that an invalid page returns a bad request.
    [Theory]
    [InlineData(0)]
    [InlineData(1_000_001)]
    public async Task GetShipments_InvalidPage_ReturnsBadRequest(int page)
    {
        await using var db = CreateDatabase();
        var controller = CreateController(db);

        var action = await controller.GetShipments(page: page);

        Assert.IsType<BadRequestObjectResult>(action);
    }

    // Verifies that an invalid page size returns a bad request.
    [Theory]
    [InlineData(0)]
    [InlineData(101)]
    public async Task GetShipments_InvalidSize_ReturnsBadRequest(int size)
    {
        await using var db = CreateDatabase();
        var controller = CreateController(db);

        var action = await controller.GetShipments(size: size);

        Assert.IsType<BadRequestObjectResult>(action);
    }

    // Verifies that an invalid date range returns a bad request.
    [Fact]
    public async Task GetShipments_InvalidDateRange_ReturnsBadRequest()
    {
        await using var db = CreateDatabase();
        var controller = CreateController(db);

        var action = await controller.GetShipments(
            from: new DateOnly(2026, 2, 1),
            to: new DateOnly(2026, 1, 1));

        Assert.IsType<BadRequestObjectResult>(action);
    }

    // Verifies that a date range without matches returns an empty list.
    [Fact]
    public async Task GetShipments_DateRangeWithoutMatches_ReturnsEmptyList()
    {
        await using var db = CreateDatabase();

        var shipment = NewShipment(1);
        shipment.ShipmentDate = new DateTimeOffset(2025, 1, 1, 0, 0, 0, TimeSpan.Zero);

        db.Set<Shipment>().Add(shipment);
        await db.SaveChangesAsync();

        var controller = CreateController(db);

        var action = await controller.GetShipments(
            from: new DateOnly(2026, 1, 1),
            to: new DateOnly(2026, 1, 31));

        var result = Assert.IsType<OkObjectResult>(action);
        var shipments = Assert.IsAssignableFrom<IEnumerable<CargoHub.Api.Contracts.ShipmentResponse>>(result.Value);

        Assert.Empty(shipments);
    }

    // Verifies that shipments are returned in ascending order.
    [Fact]
    public async Task GetShipments_SortAscending_ReturnsShipmentsInAscendingOrder()
    {
        await using var db = CreateDatabase();

        db.Set<Shipment>().AddRange(
            NewShipment(3),
            NewShipment(1),
            NewShipment(2));

        await db.SaveChangesAsync();

        var controller = CreateController(db);
        var action = await controller.GetShipments(sort: "asc", sortBy: "id");

        var result = Assert.IsType<OkObjectResult>(action);
        var shipments = Assert.IsAssignableFrom<IEnumerable<CargoHub.Api.Contracts.ShipmentResponse>>(result.Value);

        Assert.Equal(new[] { 1, 2, 3 }, shipments.Select(x => x.Id));
    }

    // Verifies that shipments are returned in descending order.
    [Fact]
    public async Task GetShipments_SortDescending_ReturnsShipmentsInDescendingOrder()
    {
        await using var db = CreateDatabase();

        db.Set<Shipment>().AddRange(
            NewShipment(1),
            NewShipment(2),
            NewShipment(3));

        await db.SaveChangesAsync();

        var controller = CreateController(db);
        var action = await controller.GetShipments(sort: "desc", sortBy: "id");

        var result = Assert.IsType<OkObjectResult>(action);
        var shipments = Assert.IsAssignableFrom<IEnumerable<CargoHub.Api.Contracts.ShipmentResponse>>(result.Value);

        Assert.Equal(new[] { 3, 2, 1 }, shipments.Select(x => x.Id));
    }

    // Verifies that an invalid sort direction returns a bad request.
    [Theory]
    [InlineData("random")]
    [InlineData("ascending")]
    public async Task GetShipments_InvalidSortDirection_ReturnsBadRequest(string sort)
    {
        await using var db = CreateDatabase();
        var controller = CreateController(db);

        var action = await controller.GetShipments(sort: sort);

        Assert.IsType<BadRequestObjectResult>(action);
    }

    // Verifies that an unsupported sort field returns a bad request.
    [Fact]
    public async Task GetShipments_InvalidSortField_ReturnsBadRequest()
    {
        await using var db = CreateDatabase();
        var controller = CreateController(db);

        var action = await controller.GetShipments(sortBy: "unknown");

        Assert.IsType<BadRequestObjectResult>(action);
    }

    // Verifies that filtering, sorting and pagination work together.
    [Fact]
    public async Task GetShipments_CombinedFiltersAndSorting_ReturnsCorrectPage()
    {
        await using var db = CreateDatabase();

        var first = NewShipment(1);
        first.ShipmentDate = new DateTimeOffset(2026, 1, 5, 0, 0, 0, TimeSpan.Zero);

        var second = NewShipment(2);
        second.ShipmentDate = new DateTimeOffset(2026, 1, 10, 0, 0, 0, TimeSpan.Zero);

        var third = NewShipment(3);
        third.ShipmentDate = new DateTimeOffset(2026, 1, 15, 0, 0, 0, TimeSpan.Zero);

        var fourth = NewShipment(4);
        fourth.ShipmentDate = new DateTimeOffset(2026, 2, 1, 0, 0, 0, TimeSpan.Zero);

        db.Set<Shipment>().AddRange(first, second, third, fourth);
        await db.SaveChangesAsync();

        var controller = CreateController(db);

        var action = await controller.GetShipments(
            page: 2,
            size: 1,
            from: new DateOnly(2026, 1, 1),
            to: new DateOnly(2026, 1, 31),
            sort: "desc",
            sortBy: "shipmentDate");

        var result = Assert.IsType<OkObjectResult>(action);
        var shipments = Assert.IsAssignableFrom<IEnumerable<CargoHub.Api.Contracts.ShipmentResponse>>(result.Value);

        Assert.Equal(new[] { 2 }, shipments.Select(x => x.Id));
    }

    // Verifies that shipment items are paginated.
    [Fact]
    public async Task GetItems_ReturnsRequestedPage()
    {
        await using var db = CreateDatabase();

        db.Set<Shipment>().Add(NewShipment(1));

        db.Set<ShipmentItem>().AddRange(
            new ShipmentItem { Id = 1, ShipmentId = 1, ItemId = 10, Amount = 2 },
            new ShipmentItem { Id = 2, ShipmentId = 1, ItemId = 20, Amount = 4 },
            new ShipmentItem { Id = 3, ShipmentId = 1, ItemId = 30, Amount = 6 });

        await db.SaveChangesAsync();

        var controller = CreateController(db);
        var action = await controller.GetItems(1, page: 2, size: 2);

        var result = Assert.IsType<OkObjectResult>(action);
        var items = Assert.IsAssignableFrom<IEnumerable<CargoHub.Api.Contracts.ShipmentLineResponse>>(result.Value);

        Assert.Equal(new[] { 30 }, items.Select(x => x.ItemId));
    }

    // Verifies that shipment items can be sorted by amount.
    [Fact]
    public async Task GetItems_SortDescending_ReturnsItemsInDescendingOrder()
    {
        await using var db = CreateDatabase();

        db.Set<Shipment>().Add(NewShipment(1));

        db.Set<ShipmentItem>().AddRange(
            new ShipmentItem { Id = 1, ShipmentId = 1, ItemId = 10, Amount = 2 },
            new ShipmentItem { Id = 2, ShipmentId = 1, ItemId = 20, Amount = 4 },
            new ShipmentItem { Id = 3, ShipmentId = 1, ItemId = 30, Amount = 6 });

        await db.SaveChangesAsync();

        var controller = CreateController(db);
        var action = await controller.GetItems(1, sort: "desc", sortBy: "amount");

        var result = Assert.IsType<OkObjectResult>(action);
        var items = Assert.IsAssignableFrom<IEnumerable<CargoHub.Api.Contracts.ShipmentLineResponse>>(result.Value);

        Assert.Equal(new[] { 30, 20, 10 }, items.Select(x => x.ItemId));
    }

    // Verifies that invalid shipment item pagination returns a bad request.
    [Fact]
    public async Task GetItems_InvalidPage_ReturnsBadRequest()
    {
        await using var db = CreateDatabase();
        var controller = CreateController(db);

        var action = await controller.GetItems(1, page: 0);

        Assert.IsType<BadRequestObjectResult>(action);
    }

    // Verifies that an invalid shipment item sort field returns a bad request.
    [Fact]
    public async Task GetItems_InvalidSortField_ReturnsBadRequest()
    {
        await using var db = CreateDatabase();
        var controller = CreateController(db);

        var action = await controller.GetItems(1, sortBy: "unknown");

        Assert.IsType<BadRequestObjectResult>(action);
    }
}