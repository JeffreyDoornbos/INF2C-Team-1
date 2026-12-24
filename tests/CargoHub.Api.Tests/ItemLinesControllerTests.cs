
using CargoHub.Api.Controllers;
using CargoHub.Api.Data;
using CargoHub.Api.Domain;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace CargoHub.Api.Tests;

public class ItemLinesControllerTests
{
    // Creates a separate in-memory database for each test.
    private static CargoHubDbContext CreateDatabase()
    {
        var options = new DbContextOptionsBuilder<CargoHubDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;

        return new CargoHubDbContext(options);
    }

    // Creates an item line with predictable test values.
    private static ItemLine NewItemLine(
        int id = 1,
        string name = "Test Line",
        string description = "Test Description",
        DateTimeOffset? updatedAt = null)
    {
        var timestamp = updatedAt ?? DateTimeOffset.UtcNow;

        return new ItemLine
        {
            Id = id,
            Name = name,
            Description = description,
            CreatedAt = timestamp,
            UpdatedAt = timestamp
        };
    }

    // Verifies that all item lines are returned.
    [Fact]
    public async Task GetItemLines_ReturnsAllLines()
    {
        await using var db = CreateDatabase();
        db.ItemLines.AddRange(NewItemLine(1), NewItemLine(2));
        await db.SaveChangesAsync();

        var controller = new ItemLinesController(db);
        var action = await controller.GetItemLines();

        var result = Assert.IsType<OkObjectResult>(action.Result);
        var lines = Assert.IsAssignableFrom<IEnumerable<ItemLine>>(result.Value);

        Assert.Equal(2, lines.Count());
    }

    // Verifies that pagination returns only the requested page.
    [Fact]
    public async Task GetItemLines_ReturnsRequestedPage()
    {
        await using var db = CreateDatabase();
        db.ItemLines.AddRange(
            NewItemLine(1),
            NewItemLine(2),
            NewItemLine(3));
        await db.SaveChangesAsync();

        var controller = new ItemLinesController(db);
        var action = await controller.GetItemLines(page: 2, size: 1);

        var result = Assert.IsType<OkObjectResult>(action.Result);
        var lines = Assert.IsAssignableFrom<IEnumerable<ItemLine>>(result.Value);

        Assert.Equal(new[] { 2 }, lines.Select(line => line.Id));
    }

    // Verifies that the from date includes lines updated on that date.
    [Fact]
    public async Task GetItemLines_FiltersFromDate()
    {
        await using var db = CreateDatabase();
        db.ItemLines.AddRange(
            NewItemLine(1, updatedAt: new DateTimeOffset(2026, 1, 1, 12, 0, 0, TimeSpan.Zero)),
            NewItemLine(2, updatedAt: new DateTimeOffset(2026, 1, 2, 12, 0, 0, TimeSpan.Zero)),
            NewItemLine(3, updatedAt: new DateTimeOffset(2026, 1, 3, 12, 0, 0, TimeSpan.Zero)));
        await db.SaveChangesAsync();

        var controller = new ItemLinesController(db);
        var action = await controller.GetItemLines(from: new DateOnly(2026, 1, 2));

        var result = Assert.IsType<OkObjectResult>(action.Result);
        var lines = Assert.IsAssignableFrom<IEnumerable<ItemLine>>(result.Value);

        Assert.Equal(new[] { 2, 3 }, lines.Select(line => line.Id));
    }

    // Verifies that the to date includes the entire specified day.
    [Fact]
    public async Task GetItemLines_FiltersToDate()
    {
        await using var db = CreateDatabase();
        db.ItemLines.AddRange(
            NewItemLine(1, updatedAt: new DateTimeOffset(2026, 1, 1, 12, 0, 0, TimeSpan.Zero)),
            NewItemLine(2, updatedAt: new DateTimeOffset(2026, 1, 2, 12, 0, 0, TimeSpan.Zero)),
            NewItemLine(3, updatedAt: new DateTimeOffset(2026, 1, 3, 12, 0, 0, TimeSpan.Zero)));
        await db.SaveChangesAsync();

        var controller = new ItemLinesController(db);
        var action = await controller.GetItemLines(to: new DateOnly(2026, 1, 2));

        var result = Assert.IsType<OkObjectResult>(action.Result);
        var lines = Assert.IsAssignableFrom<IEnumerable<ItemLine>>(result.Value);

        Assert.Equal(new[] { 1, 2 }, lines.Select(line => line.Id));
    }

    // Verifies that date filtering, sorting and pagination work together.
    [Fact]
    public async Task GetItemLines_CombinesDateFilterSortingAndPagination()
    {
        await using var db = CreateDatabase();

        db.ItemLines.AddRange(
            NewItemLine(1, name: "Alpha",
                updatedAt: new DateTimeOffset(2026, 1, 1, 12, 0, 0, TimeSpan.Zero)),
            NewItemLine(2, name: "Bravo",
                updatedAt: new DateTimeOffset(2026, 1, 2, 12, 0, 0, TimeSpan.Zero)),
            NewItemLine(3, name: "Charlie",
                updatedAt: new DateTimeOffset(2026, 1, 2, 13, 0, 0, TimeSpan.Zero)),
            NewItemLine(4, name: "Delta",
                updatedAt: new DateTimeOffset(2026, 1, 3, 12, 0, 0, TimeSpan.Zero)));

        await db.SaveChangesAsync();

        var controller = new ItemLinesController(db);
        var action = await controller.GetItemLines(
            page: 2,
            size: 1,
            from: new DateOnly(2026, 1, 2),
            to: new DateOnly(2026, 1, 2),
            sort: "desc",
            sortBy: "name");

        var result = Assert.IsType<OkObjectResult>(action.Result);
        var lines = Assert.IsAssignableFrom<IEnumerable<ItemLine>>(result.Value);

        Assert.Equal(2, Assert.Single(lines).Id);
    }

    // Verifies that item lines can be sorted by name in ascending order.
    [Fact]
    public async Task GetItemLines_SortsByNameAscending()
    {
        await using var db = CreateDatabase();
        db.ItemLines.AddRange(
            NewItemLine(1, name: "Zebra"),
            NewItemLine(2, name: "Apple"),
            NewItemLine(3, name: "Mango"));
        await db.SaveChangesAsync();

        var controller = new ItemLinesController(db);
        var action = await controller.GetItemLines(sortBy: "name", sort: "asc");

        var result = Assert.IsType<OkObjectResult>(action.Result);
        var lines = Assert.IsAssignableFrom<IEnumerable<ItemLine>>(result.Value);

        Assert.Equal(new[] { 2, 3, 1 }, lines.Select(line => line.Id));
    }

    // Verifies that item lines can be sorted by name in descending order.
    [Fact]
    public async Task GetItemLines_SortsByNameDescending()
    {
        await using var db = CreateDatabase();
        db.ItemLines.AddRange(
            NewItemLine(1, name: "Zebra"),
            NewItemLine(2, name: "Apple"),
            NewItemLine(3, name: "Mango"));
        await db.SaveChangesAsync();

        var controller = new ItemLinesController(db);
        var action = await controller.GetItemLines(sortBy: "name", sort: "desc");

        var result = Assert.IsType<OkObjectResult>(action.Result);
        var lines = Assert.IsAssignableFrom<IEnumerable<ItemLine>>(result.Value);

        Assert.Equal(new[] { 1, 3, 2 }, lines.Select(line => line.Id));
    }

    // Verifies that invalid page and size values are rejected.
    [Theory]
    [InlineData(0, 20)]
    [InlineData(1, 101)]
    public async Task GetItemLines_InvalidPagination_ReturnsBadRequest(
        int page,
        int size)
    {
        await using var db = CreateDatabase();
        var controller = new ItemLinesController(db);

        var action = await controller.GetItemLines(page: page, size: size);

        Assert.IsType<BadRequestObjectResult>(action.Result);
    }

    // Verifies that a date range with from later than to is rejected.
    [Fact]
    public async Task GetItemLines_InvalidDateRange_ReturnsBadRequest()
    {
        await using var db = CreateDatabase();
        var controller = new ItemLinesController(db);

        var action = await controller.GetItemLines(
            from: new DateOnly(2026, 1, 3),
            to: new DateOnly(2026, 1, 2));

        Assert.IsType<BadRequestObjectResult>(action.Result);
    }

    // Verifies that unsupported sort directions are rejected.
    [Fact]
    public async Task GetItemLines_InvalidSortDirection_ReturnsBadRequest()
    {
        await using var db = CreateDatabase();
        var controller = new ItemLinesController(db);

        var action = await controller.GetItemLines(sort: "random");

        Assert.IsType<BadRequestObjectResult>(action.Result);
    }

    // Verifies that unsupported sort fields are rejected.
    [Fact]
    public async Task GetItemLines_InvalidSortField_ReturnsBadRequest()
    {
        await using var db = CreateDatabase();
        var controller = new ItemLinesController(db);

        var action = await controller.GetItemLines(sortBy: "password");

        Assert.IsType<BadRequestObjectResult>(action.Result);
    }
}
