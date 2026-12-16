
using CargoHub.Api.Contracts;
using CargoHub.Api.Controllers;
using CargoHub.Api.Data;
using CargoHub.Api.Domain;
using CargoHub.Api.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;

namespace CargoHub.Api.Tests;

public class TransfersControllerTests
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
    private static TransfersController CreateController(CargoHubDbContext db)
    {
        var store = new TransferItemStore(db);
        var service = new TransferService(
            db,
            store,
            NullLogger<TransferService>.Instance);

        return new TransfersController(service);
    }

    // Creates a transfer with default test values.
    private static Transfer NewTransfer(int id = 1) => new()
    {
        Id = id,
        Reference = $"TRF-{id:D3}",
        FromLocationId = 1,
        ToLocationId = 2,
        TransferStatus = "Scheduled",
        StatusChangedAt = DateTimeOffset.UtcNow,
        CreatedAt = new DateTimeOffset(2026, 1, id, 10, 0, 0, TimeSpan.Zero),
        UpdatedAt = DateTimeOffset.UtcNow
    };

    // Tests if all transfers are returned.
    [Fact]
    public async Task GetTransfers_ReturnsAllTransfers()
    {
        await using var db = CreateDatabase();

        db.Set<Transfer>().AddRange(
            NewTransfer(1),
            NewTransfer(2));

        await db.SaveChangesAsync();

        var controller = CreateController(db);
        var action = await controller.GetTransfers();

        var result = Assert.IsType<OkObjectResult>(action);
        var transfers = Assert.IsAssignableFrom<IEnumerable<TransferResponse>>(result.Value);

        Assert.Equal(2, transfers.Count());
    }

    // Verifies that the first page returns only the requested number of transfers.
    [Fact]
    public async Task GetTransfers_ReturnsFirstPage()
    {
        await using var db = CreateDatabase();

        db.Set<Transfer>().AddRange(
            NewTransfer(1),
            NewTransfer(2),
            NewTransfer(3));

        await db.SaveChangesAsync();

        var controller = CreateController(db);
        var action = await controller.GetTransfers(page: 1, size: 2);

        var result = Assert.IsType<OkObjectResult>(action);
        var transfers = Assert.IsAssignableFrom<IEnumerable<TransferResponse>>(result.Value);

        Assert.Equal(new[] { 1, 2 }, transfers.Select(x => x.Id));
    }

    // Verifies that the second page returns the remaining transfers.
    [Fact]
    public async Task GetTransfers_ReturnsSecondPage()
    {
        await using var db = CreateDatabase();

        db.Set<Transfer>().AddRange(
            NewTransfer(1),
            NewTransfer(2),
            NewTransfer(3));

        await db.SaveChangesAsync();

        var controller = CreateController(db);
        var action = await controller.GetTransfers(page: 2, size: 2);

        var result = Assert.IsType<OkObjectResult>(action);
        var transfers = Assert.IsAssignableFrom<IEnumerable<TransferResponse>>(result.Value);

        Assert.Equal(new[] { 3 }, transfers.Select(x => x.Id));
    }

    // Verifies that an invalid page returns a bad request.
    [Theory]
    [InlineData(0)]
    [InlineData(1_000_001)]
    public async Task GetTransfers_InvalidPage_ReturnsBadRequest(int page)
    {
        await using var db = CreateDatabase();
        var controller = CreateController(db);

        var action = await controller.GetTransfers(page: page);

        Assert.IsType<BadRequestObjectResult>(action);
    }

    // Verifies that an invalid page size returns a bad request.
    [Theory]
    [InlineData(0)]
    [InlineData(101)]
    public async Task GetTransfers_InvalidSize_ReturnsBadRequest(int size)
    {
        await using var db = CreateDatabase();
        var controller = CreateController(db);

        var action = await controller.GetTransfers(size: size);

        Assert.IsType<BadRequestObjectResult>(action);
    }

    // Verifies that an invalid date range returns a bad request.
    [Fact]
    public async Task GetTransfers_InvalidDateRange_ReturnsBadRequest()
    {
        await using var db = CreateDatabase();
        var controller = CreateController(db);

        var action = await controller.GetTransfers(
            from: new DateOnly(2026, 2, 1),
            to: new DateOnly(2026, 1, 1));

        Assert.IsType<BadRequestObjectResult>(action);
    }

    // Verifies that date filtering uses the transfer creation date.
    [Fact]
    public async Task GetTransfers_DateRangeWithoutMatches_ReturnsEmptyList()
    {
        await using var db = CreateDatabase();

        var transfer = NewTransfer(1);
        transfer.CreatedAt = new DateTimeOffset(2025, 1, 1, 0, 0, 0, TimeSpan.Zero);

        db.Set<Transfer>().Add(transfer);
        await db.SaveChangesAsync();

        var controller = CreateController(db);

        var action = await controller.GetTransfers(
            from: new DateOnly(2026, 1, 1),
            to: new DateOnly(2026, 1, 31));

        var result = Assert.IsType<OkObjectResult>(action);
        var transfers = Assert.IsAssignableFrom<IEnumerable<TransferResponse>>(result.Value);

        Assert.Empty(transfers);
    }

    // Verifies that transfers are returned in ascending order.
    [Fact]
    public async Task GetTransfers_SortAscending_ReturnsTransfersInAscendingOrder()
    {
        await using var db = CreateDatabase();

        db.Set<Transfer>().AddRange(
            NewTransfer(3),
            NewTransfer(1),
            NewTransfer(2));

        await db.SaveChangesAsync();

        var controller = CreateController(db);
        var action = await controller.GetTransfers(sort: "asc", sortBy: "id");

        var result = Assert.IsType<OkObjectResult>(action);
        var transfers = Assert.IsAssignableFrom<IEnumerable<TransferResponse>>(result.Value);

        Assert.Equal(new[] { 1, 2, 3 }, transfers.Select(x => x.Id));
    }

    // Verifies that transfers are returned in descending order.
    [Fact]
    public async Task GetTransfers_SortDescending_ReturnsTransfersInDescendingOrder()
    {
        await using var db = CreateDatabase();

        db.Set<Transfer>().AddRange(
            NewTransfer(1),
            NewTransfer(2),
            NewTransfer(3));

        await db.SaveChangesAsync();

        var controller = CreateController(db);
        var action = await controller.GetTransfers(sort: "desc", sortBy: "id");

        var result = Assert.IsType<OkObjectResult>(action);
        var transfers = Assert.IsAssignableFrom<IEnumerable<TransferResponse>>(result.Value);

        Assert.Equal(new[] { 3, 2, 1 }, transfers.Select(x => x.Id));
    }

    // Verifies that an invalid sort direction returns a bad request.
    [Theory]
    [InlineData("random")]
    [InlineData("ascending")]
    public async Task GetTransfers_InvalidSortDirection_ReturnsBadRequest(string sort)
    {
        await using var db = CreateDatabase();
        var controller = CreateController(db);

        var action = await controller.GetTransfers(sort: sort);

        Assert.IsType<BadRequestObjectResult>(action);
    }

    // Verifies that an unsupported sort field returns a bad request.
    [Fact]
    public async Task GetTransfers_InvalidSortField_ReturnsBadRequest()
    {
        await using var db = CreateDatabase();
        var controller = CreateController(db);

        var action = await controller.GetTransfers(sortBy: "unknown");

        Assert.IsType<BadRequestObjectResult>(action);
    }

    // Verifies that filtering, sorting and pagination work together.
    [Fact]
    public async Task GetTransfers_CombinedFiltersAndSorting_ReturnsCorrectPage()
    {
        await using var db = CreateDatabase();

        var first = NewTransfer(1);
        first.CreatedAt = new DateTimeOffset(2026, 1, 5, 0, 0, 0, TimeSpan.Zero);

        var second = NewTransfer(2);
        second.CreatedAt = new DateTimeOffset(2026, 1, 10, 0, 0, 0, TimeSpan.Zero);

        var third = NewTransfer(3);
        third.CreatedAt = new DateTimeOffset(2026, 1, 15, 0, 0, 0, TimeSpan.Zero);

        var fourth = NewTransfer(4);
        fourth.CreatedAt = new DateTimeOffset(2026, 2, 1, 0, 0, 0, TimeSpan.Zero);

        db.Set<Transfer>().AddRange(first, second, third, fourth);
        await db.SaveChangesAsync();

        var controller = CreateController(db);

        var action = await controller.GetTransfers(
            page: 2,
            size: 1,
            from: new DateOnly(2026, 1, 1),
            to: new DateOnly(2026, 1, 31),
            sort: "desc",
            sortBy: "createdAt");

        var result = Assert.IsType<OkObjectResult>(action);
        var transfers = Assert.IsAssignableFrom<IEnumerable<TransferResponse>>(result.Value);

        Assert.Equal(new[] { 2 }, transfers.Select(x => x.Id));
    }

    // Verifies that transfer items are paginated.
    [Fact]
    public async Task GetItems_ReturnsRequestedPage()
    {
        await using var db = CreateDatabase();

        db.Set<Transfer>().Add(NewTransfer(1));

        db.Set<TransferItem>().AddRange(
            new TransferItem { Id = 1, TransferId = 1, ItemId = 10, Amount = 2 },
            new TransferItem { Id = 2, TransferId = 1, ItemId = 20, Amount = 4 },
            new TransferItem { Id = 3, TransferId = 1, ItemId = 30, Amount = 6 });

        await db.SaveChangesAsync();

        var controller = CreateController(db);
        var action = await controller.GetItems(1, page: 2, size: 2);

        var result = Assert.IsType<OkObjectResult>(action);
        var items = Assert.IsAssignableFrom<IEnumerable<TransferLineResponse>>(result.Value);

        Assert.Equal(new[] { 30 }, items.Select(x => x.ItemId));
    }

    // Verifies that transfer items can be sorted by amount.
    [Fact]
    public async Task GetItems_SortDescending_ReturnsItemsInDescendingOrder()
    {
        await using var db = CreateDatabase();

        db.Set<Transfer>().Add(NewTransfer(1));

        db.Set<TransferItem>().AddRange(
            new TransferItem { Id = 1, TransferId = 1, ItemId = 10, Amount = 2 },
            new TransferItem { Id = 2, TransferId = 1, ItemId = 20, Amount = 4 },
            new TransferItem { Id = 3, TransferId = 1, ItemId = 30, Amount = 6 });

        await db.SaveChangesAsync();

        var controller = CreateController(db);
        var action = await controller.GetItems(1, sort: "desc", sortBy: "amount");

        var result = Assert.IsType<OkObjectResult>(action);
        var items = Assert.IsAssignableFrom<IEnumerable<TransferLineResponse>>(result.Value);

        Assert.Equal(new[] { 30, 20, 10 }, items.Select(x => x.ItemId));
    }

    // Verifies that invalid transfer item pagination returns a bad request.
    [Fact]
    public async Task GetItems_InvalidPage_ReturnsBadRequest()
    {
        await using var db = CreateDatabase();
        var controller = CreateController(db);

        var action = await controller.GetItems(1, page: 0);

        Assert.IsType<BadRequestObjectResult>(action);
    }

    // Verifies that an invalid transfer item page size returns a bad request.
    [Fact]
    public async Task GetItems_InvalidSize_ReturnsBadRequest()
    {
        await using var db = CreateDatabase();
        var controller = CreateController(db);

        var action = await controller.GetItems(1, size: 101);

        Assert.IsType<BadRequestObjectResult>(action);
    }

    // Verifies that an invalid transfer item sort direction returns a bad request.
    [Fact]
    public async Task GetItems_InvalidSortDirection_ReturnsBadRequest()
    {
        await using var db = CreateDatabase();
        var controller = CreateController(db);

        var action = await controller.GetItems(1, sort: "random");

        Assert.IsType<BadRequestObjectResult>(action);
    }

    // Verifies that an invalid transfer item sort field returns a bad request.
    [Fact]
    public async Task GetItems_InvalidSortField_ReturnsBadRequest()
    {
        await using var db = CreateDatabase();
        var controller = CreateController(db);

        var action = await controller.GetItems(1, sortBy: "unknown");

        Assert.IsType<BadRequestObjectResult>(action);
    }
}
