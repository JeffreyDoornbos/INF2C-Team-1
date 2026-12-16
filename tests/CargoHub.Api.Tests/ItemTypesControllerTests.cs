
using CargoHub.Api.Controllers;
using CargoHub.Api.Data;
using CargoHub.Api.Domain;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace CargoHub.Api.Tests;

public class ItemTypesControllerTests
{
    // Creates a separate in-memory database for each test.
    private static CargoHubDbContext CreateDatabase()
    {
        var options = new DbContextOptionsBuilder<CargoHubDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;

        return new CargoHubDbContext(options);
    }

    // Creates an item type with predictable test values.
    private static ItemType NewItemType(
        int id = 1,
        string name = "Test Type",
        string description = "Test Description",
        DateTimeOffset? updatedAt = null)
    {
        var timestamp = updatedAt ?? DateTimeOffset.UtcNow;

        return new ItemType
        {
            Id = id,
            Name = name,
            Description = description,
            CreatedAt = timestamp,
            UpdatedAt = timestamp
        };
    }

    // Verifies that all item types are returned.
    [Fact]
    public async Task GetItemTypes_ReturnsAllTypes()
    {
        await using var db = CreateDatabase();
        db.ItemTypes.AddRange(NewItemType(1), NewItemType(2));
        await db.SaveChangesAsync();

        var controller = new ItemTypesController(db);
        var action = await controller.GetItemTypes();

        var result = Assert.IsType<OkObjectResult>(action.Result);
        var types = Assert.IsAssignableFrom<IEnumerable<ItemType>>(result.Value);

        Assert.Equal(2, types.Count());
    }

    // Verifies that pagination returns only the requested page.
    [Fact]
    public async Task GetItemTypes_ReturnsRequestedPage()
    {
        await using var db = CreateDatabase();
        db.ItemTypes.AddRange(
            NewItemType(1),
            NewItemType(2),
            NewItemType(3));
        await db.SaveChangesAsync();

        var controller = new ItemTypesController(db);
        var action = await controller.GetItemTypes(page: 2, size: 1);

        var result = Assert.IsType<OkObjectResult>(action.Result);
        var types = Assert.IsAssignableFrom<IEnumerable<ItemType>>(result.Value);

        Assert.Equal(new[] { 2 }, types.Select(type => type.Id));
    }

    // Verifies that the from date includes types updated on that date.
    [Fact]
    public async Task GetItemTypes_FiltersFromDate()
    {
        await using var db = CreateDatabase();
        db.ItemTypes.AddRange(
            NewItemType(1, updatedAt: new DateTimeOffset(2026, 1, 1, 12, 0, 0, TimeSpan.Zero)),
            NewItemType(2, updatedAt: new DateTimeOffset(2026, 1, 2, 12, 0, 0, TimeSpan.Zero)),
            NewItemType(3, updatedAt: new DateTimeOffset(2026, 1, 3, 12, 0, 0, TimeSpan.Zero)));
        await db.SaveChangesAsync();

        var controller = new ItemTypesController(db);
        var action = await controller.GetItemTypes(from: new DateOnly(2026, 1, 2));

        var result = Assert.IsType<OkObjectResult>(action.Result);
        var types = Assert.IsAssignableFrom<IEnumerable<ItemType>>(result.Value);

        Assert.Equal(new[] { 2, 3 }, types.Select(type => type.Id));
    }

    // Verifies that the to date includes the entire specified day.
    [Fact]
    public async Task GetItemTypes_FiltersToDate()
    {
        await using var db = CreateDatabase();
        db.ItemTypes.AddRange(
            NewItemType(1, updatedAt: new DateTimeOffset(2026, 1, 1, 12, 0, 0, TimeSpan.Zero)),
            NewItemType(2, updatedAt: new DateTimeOffset(2026, 1, 2, 12, 0, 0, TimeSpan.Zero)),
            NewItemType(3, updatedAt: new DateTimeOffset(2026, 1, 3, 12, 0, 0, TimeSpan.Zero)));
        await db.SaveChangesAsync();

        var controller = new ItemTypesController(db);
        var action = await controller.GetItemTypes(to: new DateOnly(2026, 1, 2));

        var result = Assert.IsType<OkObjectResult>(action.Result);
        var types = Assert.IsAssignableFrom<IEnumerable<ItemType>>(result.Value);

        Assert.Equal(new[] { 1, 2 }, types.Select(type => type.Id));
    }

    // Verifies that date filtering, sorting and pagination work together.
    [Fact]
    public async Task GetItemTypes_CombinesDateFilterSortingAndPagination()
    {
        await using var db = CreateDatabase();

        db.ItemTypes.AddRange(
            NewItemType(1, name: "Alpha",
                updatedAt: new DateTimeOffset(2026, 1, 1, 12, 0, 0, TimeSpan.Zero)),
            NewItemType(2, name: "Bravo",
                updatedAt: new DateTimeOffset(2026, 1, 2, 12, 0, 0, TimeSpan.Zero)),
            NewItemType(3, name: "Charlie",
                updatedAt: new DateTimeOffset(2026, 1, 2, 13, 0, 0, TimeSpan.Zero)),
            NewItemType(4, name: "Delta",
                updatedAt: new DateTimeOffset(2026, 1, 3, 12, 0, 0, TimeSpan.Zero)));

        await db.SaveChangesAsync();

        var controller = new ItemTypesController(db);
        var action = await controller.GetItemTypes(
            page: 2,
            size: 1,
            from: new DateOnly(2026, 1, 2),
            to: new DateOnly(2026, 1, 2),
            sort: "desc",
            sortBy: "name");

        var result = Assert.IsType<OkObjectResult>(action.Result);
        var types = Assert.IsAssignableFrom<IEnumerable<ItemType>>(result.Value);

        Assert.Equal(2, Assert.Single(types).Id);
    }

    // Verifies that item types can be sorted by name in ascending order.
    [Fact]
    public async Task GetItemTypes_SortsByNameAscending()
    {
        await using var db = CreateDatabase();
        db.ItemTypes.AddRange(
            NewItemType(1, name: "Zebra"),
            NewItemType(2, name: "Apple"),
            NewItemType(3, name: "Mango"));
        await db.SaveChangesAsync();

        var controller = new ItemTypesController(db);
        var action = await controller.GetItemTypes(sortBy: "name", sort: "asc");

        var result = Assert.IsType<OkObjectResult>(action.Result);
        var types = Assert.IsAssignableFrom<IEnumerable<ItemType>>(result.Value);

        Assert.Equal(new[] { 2, 3, 1 }, types.Select(type => type.Id));
    }

    // Verifies that item types can be sorted by name in descending order.
    [Fact]
    public async Task GetItemTypes_SortsByNameDescending()
    {
        await using var db = CreateDatabase();
        db.ItemTypes.AddRange(
            NewItemType(1, name: "Zebra"),
            NewItemType(2, name: "Apple"),
            NewItemType(3, name: "Mango"));
        await db.SaveChangesAsync();

        var controller = new ItemTypesController(db);
        var action = await controller.GetItemTypes(sortBy: "name", sort: "desc");

        var result = Assert.IsType<OkObjectResult>(action.Result);
        var types = Assert.IsAssignableFrom<IEnumerable<ItemType>>(result.Value);

        Assert.Equal(new[] { 1, 3, 2 }, types.Select(type => type.Id));
    }

    // Verifies that invalid page and size values are rejected.
    [Theory]
    [InlineData(0, 20)]
    [InlineData(1, 101)]
    public async Task GetItemTypes_InvalidPagination_ReturnsBadRequest(
        int page,
        int size)
    {
        await using var db = CreateDatabase();
        var controller = new ItemTypesController(db);

        var action = await controller.GetItemTypes(page: page, size: size);

        Assert.IsType<BadRequestObjectResult>(action.Result);
    }

    // Verifies that a date range with from later than to is rejected.
    [Fact]
    public async Task GetItemTypes_InvalidDateRange_ReturnsBadRequest()
    {
        await using var db = CreateDatabase();
        var controller = new ItemTypesController(db);

        var action = await controller.GetItemTypes(
            from: new DateOnly(2026, 1, 3),
            to: new DateOnly(2026, 1, 2));

        Assert.IsType<BadRequestObjectResult>(action.Result);
    }

    // Verifies that unsupported sort directions are rejected.
    [Fact]
    public async Task GetItemTypes_InvalidSortDirection_ReturnsBadRequest()
    {
        await using var db = CreateDatabase();
        var controller = new ItemTypesController(db);

        var action = await controller.GetItemTypes(sort: "random");

        Assert.IsType<BadRequestObjectResult>(action.Result);
    }

    // Verifies that unsupported sort fields are rejected.
    [Fact]
    public async Task GetItemTypes_InvalidSortField_ReturnsBadRequest()
    {
        await using var db = CreateDatabase();
        var controller = new ItemTypesController(db);

        var action = await controller.GetItemTypes(sortBy: "password");

        Assert.IsType<BadRequestObjectResult>(action.Result);
    }
}
