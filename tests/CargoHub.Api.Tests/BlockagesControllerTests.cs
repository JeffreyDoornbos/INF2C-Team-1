
using CargoHub.Api.Controllers;
using CargoHub.Api.Data;
using CargoHub.Api.Domain;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace CargoHub.Api.Tests;

public class BlockagesControllerTests
{
    // Creates a separate in-memory database for each test.
    private static CargoHubDbContext CreateDatabase()
    {
        var options = new DbContextOptionsBuilder<CargoHubDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;

        return new CargoHubDbContext(options);
    }

    // Creates a blockage notification with predictable test values.
    private static BlockageNotification NewBlockage(
        int id,
        int warehouseId = 1,
        DateTimeOffset? notifiedAt = null)
    {
        return new BlockageNotification
        {
            Id = id,
            WarehouseId = warehouseId,
            ProcessType = "Order",
            ProcessId = id,
            StatusChangedAt = new DateTimeOffset(
                2026, 1, id, 9, 0, 0, TimeSpan.Zero),
            NotifiedAt = notifiedAt ?? new DateTimeOffset(
                2026, 1, id, 10, 0, 0, TimeSpan.Zero)
        };
    }

    // Verifies that all blockage notifications are returned.
    [Fact]
    public async Task GetBlockages_ReturnsAllNotifications()
    {
        await using var db = CreateDatabase();

        db.BlockageNotifications.AddRange(
            NewBlockage(1),
            NewBlockage(2));

        await db.SaveChangesAsync();

        var controller = new BlockagesController(db);
        var action = await controller.GetBlockages(null);

        var result = Assert.IsType<OkObjectResult>(action.Result);
        var notifications =
            Assert.IsAssignableFrom<IReadOnlyList<BlockageResponse>>(result.Value);

        Assert.Equal(2, notifications.Count);
    }

    // Verifies that pagination returns only the requested page.
    [Fact]
    public async Task GetBlockages_ReturnsRequestedPage()
    {
        await using var db = CreateDatabase();

        db.BlockageNotifications.AddRange(
            NewBlockage(1),
            NewBlockage(2),
            NewBlockage(3));

        await db.SaveChangesAsync();

        var controller = new BlockagesController(db);
        var action = await controller.GetBlockages(
            null,
            page: 2,
            size: 1,
            sort: "asc",
            sortBy: "id");

        var result = Assert.IsType<OkObjectResult>(action.Result);
        var notifications =
            Assert.IsAssignableFrom<IReadOnlyList<BlockageResponse>>(result.Value);

        Assert.Equal(new[] { 2 }, notifications.Select(x => x.NotificationId));
    }

    // Verifies that the warehouse_id filter returns only matching notifications.
    [Fact]
    public async Task GetBlockages_FiltersByWarehouse()
    {
        await using var db = CreateDatabase();

        db.BlockageNotifications.AddRange(
            NewBlockage(1, warehouseId: 1),
            NewBlockage(2, warehouseId: 2),
            NewBlockage(3, warehouseId: 1));

        await db.SaveChangesAsync();

        var controller = new BlockagesController(db);
        var action = await controller.GetBlockages(warehouseId: 1);

        var result = Assert.IsType<OkObjectResult>(action.Result);
        var notifications =
            Assert.IsAssignableFrom<IReadOnlyList<BlockageResponse>>(result.Value);

        // The default sort is notifiedAt descending.
        Assert.Equal(new[] { 3, 1 }, notifications.Select(x => x.NotificationId));
    }

    // Verifies that the from date includes notifications on and after that date.
    [Fact]
    public async Task GetBlockages_FiltersFromDate()
    {
        await using var db = CreateDatabase();

        db.BlockageNotifications.AddRange(
            NewBlockage(1),
            NewBlockage(2),
            NewBlockage(3));

        await db.SaveChangesAsync();

        var controller = new BlockagesController(db);
        var action = await controller.GetBlockages(
            null,
            from: new DateOnly(2026, 1, 2));

        var result = Assert.IsType<OkObjectResult>(action.Result);
        var notifications =
            Assert.IsAssignableFrom<IReadOnlyList<BlockageResponse>>(result.Value);

        // The default sort is notifiedAt descending.
        Assert.Equal(new[] { 3, 2 }, notifications.Select(x => x.NotificationId));
    }

    // Verifies that the to date includes notifications on that date.
    [Fact]
    public async Task GetBlockages_FiltersToDate()
    {
        await using var db = CreateDatabase();

        db.BlockageNotifications.AddRange(
            NewBlockage(1),
            NewBlockage(2),
            NewBlockage(3));

        await db.SaveChangesAsync();

        var controller = new BlockagesController(db);
        var action = await controller.GetBlockages(
            null,
            to: new DateOnly(2026, 1, 2));

        var result = Assert.IsType<OkObjectResult>(action.Result);
        var notifications =
            Assert.IsAssignableFrom<IReadOnlyList<BlockageResponse>>(result.Value);

        // The default sort is notifiedAt descending.
        Assert.Equal(new[] { 2, 1 }, notifications.Select(x => x.NotificationId));
    }

    // Verifies that the default sort returns the newest notifications first.
    [Fact]
    public async Task GetBlockages_DefaultSort_ReturnsNewestFirst()
    {
        await using var db = CreateDatabase();

        db.BlockageNotifications.AddRange(
            NewBlockage(1),
            NewBlockage(3),
            NewBlockage(2));

        await db.SaveChangesAsync();

        var controller = new BlockagesController(db);
        var action = await controller.GetBlockages(null);

        var result = Assert.IsType<OkObjectResult>(action.Result);
        var notifications =
            Assert.IsAssignableFrom<IReadOnlyList<BlockageResponse>>(result.Value);

        Assert.Equal(new[] { 3, 2, 1 }, notifications.Select(x => x.NotificationId));
    }

    // Verifies that notifications can be sorted by ID in ascending order.
    [Fact]
    public async Task GetBlockages_SortsIdAscending()
    {
        await using var db = CreateDatabase();

        db.BlockageNotifications.AddRange(
            NewBlockage(3),
            NewBlockage(1),
            NewBlockage(2));

        await db.SaveChangesAsync();

        var controller = new BlockagesController(db);
        var action = await controller.GetBlockages(
            null,
            sort: "asc",
            sortBy: "id");

        var result = Assert.IsType<OkObjectResult>(action.Result);
        var notifications =
            Assert.IsAssignableFrom<IReadOnlyList<BlockageResponse>>(result.Value);

        Assert.Equal(new[] { 1, 2, 3 }, notifications.Select(x => x.NotificationId));
    }

    // Verifies that notifications can be sorted by ID in descending order.
    [Fact]
    public async Task GetBlockages_SortsIdDescending()
    {
        await using var db = CreateDatabase();

        db.BlockageNotifications.AddRange(
            NewBlockage(1),
            NewBlockage(2),
            NewBlockage(3));

        await db.SaveChangesAsync();

        var controller = new BlockagesController(db);
        var action = await controller.GetBlockages(
            null,
            sort: "desc",
            sortBy: "id");

        var result = Assert.IsType<OkObjectResult>(action.Result);
        var notifications =
            Assert.IsAssignableFrom<IReadOnlyList<BlockageResponse>>(result.Value);

        Assert.Equal(new[] { 3, 2, 1 }, notifications.Select(x => x.NotificationId));
    }

    // Verifies that invalid pagination values return a bad request.
    [Theory]
    [InlineData(0, 20)]
    [InlineData(1, 101)]
    public async Task GetBlockages_InvalidPagination_ReturnsBadRequest(
        int page,
        int size)
    {
        await using var db = CreateDatabase();

        var controller = new BlockagesController(db);
        var action = await controller.GetBlockages(
            null,
            page: page,
            size: size);

        Assert.IsType<BadRequestObjectResult>(action.Result);
    }

    // Verifies that a from date later than the to date is rejected.
    [Fact]
    public async Task GetBlockages_InvalidDateRange_ReturnsBadRequest()
    {
        await using var db = CreateDatabase();

        var controller = new BlockagesController(db);
        var action = await controller.GetBlockages(
            null,
            from: new DateOnly(2026, 2, 1),
            to: new DateOnly(2026, 1, 1));

        Assert.IsType<BadRequestObjectResult>(action.Result);
    }

    // Verifies that an unsupported sort direction returns a bad request.
    [Fact]
    public async Task GetBlockages_InvalidSortDirection_ReturnsBadRequest()
    {
        await using var db = CreateDatabase();

        var controller = new BlockagesController(db);
        var action = await controller.GetBlockages(
            null,
            sort: "random");

        Assert.IsType<BadRequestObjectResult>(action.Result);
    }

    // Verifies that an unsupported sort field returns a bad request.
    [Fact]
    public async Task GetBlockages_InvalidSortBy_ReturnsBadRequest()
    {
        await using var db = CreateDatabase();

        var controller = new BlockagesController(db);
        var action = await controller.GetBlockages(
            null,
            sortBy: "unknown");

        Assert.IsType<BadRequestObjectResult>(action.Result);
    }

    // Verifies that filtering, sorting and pagination work together.
    [Fact]
    public async Task GetBlockages_CombinesFiltersSortingAndPagination()
    {
        await using var db = CreateDatabase();

        db.BlockageNotifications.AddRange(
            NewBlockage(1, warehouseId: 1),
            NewBlockage(2, warehouseId: 1),
            NewBlockage(3, warehouseId: 1),
            NewBlockage(4, warehouseId: 2));

        await db.SaveChangesAsync();

        var controller = new BlockagesController(db);
        var action = await controller.GetBlockages(
            warehouseId: 1,
            page: 2,
            size: 1,
            from: new DateOnly(2026, 1, 1),
            to: new DateOnly(2026, 1, 3),
            sort: "desc",
            sortBy: "id");

        var result = Assert.IsType<OkObjectResult>(action.Result);
        var notifications =
            Assert.IsAssignableFrom<IReadOnlyList<BlockageResponse>>(result.Value);

        Assert.Equal(new[] { 2 }, notifications.Select(x => x.NotificationId));
    }
}
