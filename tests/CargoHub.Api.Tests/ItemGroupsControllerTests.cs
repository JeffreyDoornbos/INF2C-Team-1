
using CargoHub.Api.Controllers;
using CargoHub.Api.Data;
using CargoHub.Api.Domain;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace CargoHub.Api.Tests;

public class ItemGroupsControllerTests
{
    // Creates a separate in-memory database for each test.
    private static CargoHubDbContext CreateDatabase()
    {
        var options = new DbContextOptionsBuilder<CargoHubDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;

        return new CargoHubDbContext(options);
    }

    // Creates an item group with predictable test values.
    private static ItemGroup NewItemGroup(
        int id = 1,
        string name = "Test Group",
        string description = "Test Description",
        DateTimeOffset? updatedAt = null)
    {
        var timestamp = updatedAt ?? DateTimeOffset.UtcNow;

        return new ItemGroup
        {
            Id = id,
            Name = name,
            Description = description,
            CreatedAt = timestamp,
            UpdatedAt = timestamp
        };
    }

    // Verifies that all item groups are returned.
    [Fact]
    public async Task GetItemGroups_ReturnsAllGroups()
    {
        await using var db = CreateDatabase();
        db.ItemGroups.AddRange(NewItemGroup(1), NewItemGroup(2));
        await db.SaveChangesAsync();

        var controller = new ItemGroupsController(db);
        var action = await controller.GetItemGroups();

        var result = Assert.IsType<OkObjectResult>(action.Result);
        var groups = Assert.IsAssignableFrom<IEnumerable<ItemGroup>>(result.Value);

        Assert.Equal(2, groups.Count());
    }

    // Verifies that pagination returns only the requested page.
    [Fact]
    public async Task GetItemGroups_ReturnsRequestedPage()
    {
        await using var db = CreateDatabase();
        db.ItemGroups.AddRange(
            NewItemGroup(1),
            NewItemGroup(2),
            NewItemGroup(3));
        await db.SaveChangesAsync();

        var controller = new ItemGroupsController(db);
        var action = await controller.GetItemGroups(page: 2, size: 1);

        var result = Assert.IsType<OkObjectResult>(action.Result);
        var groups = Assert.IsAssignableFrom<IEnumerable<ItemGroup>>(result.Value);

        Assert.Equal(new[] { 2 }, groups.Select(group => group.Id));
    }

    // Verifies that the from date includes groups updated on that date.
    [Fact]
    public async Task GetItemGroups_FiltersFromDate()
    {
        await using var db = CreateDatabase();
        db.ItemGroups.AddRange(
            NewItemGroup(1, updatedAt: new DateTimeOffset(2026, 1, 1, 12, 0, 0, TimeSpan.Zero)),
            NewItemGroup(2, updatedAt: new DateTimeOffset(2026, 1, 2, 12, 0, 0, TimeSpan.Zero)),
            NewItemGroup(3, updatedAt: new DateTimeOffset(2026, 1, 3, 12, 0, 0, TimeSpan.Zero)));
        await db.SaveChangesAsync();

        var controller = new ItemGroupsController(db);
        var action = await controller.GetItemGroups(from: new DateOnly(2026, 1, 2));

        var result = Assert.IsType<OkObjectResult>(action.Result);
        var groups = Assert.IsAssignableFrom<IEnumerable<ItemGroup>>(result.Value);

        Assert.Equal(new[] { 2, 3 }, groups.Select(group => group.Id));
    }

    // Verifies that the to date includes the entire specified day.
    [Fact]
    public async Task GetItemGroups_FiltersToDate()
    {
        await using var db = CreateDatabase();
        db.ItemGroups.AddRange(
            NewItemGroup(1, updatedAt: new DateTimeOffset(2026, 1, 1, 12, 0, 0, TimeSpan.Zero)),
            NewItemGroup(2, updatedAt: new DateTimeOffset(2026, 1, 2, 12, 0, 0, TimeSpan.Zero)),
            NewItemGroup(3, updatedAt: new DateTimeOffset(2026, 1, 3, 12, 0, 0, TimeSpan.Zero)));
        await db.SaveChangesAsync();

        var controller = new ItemGroupsController(db);
        var action = await controller.GetItemGroups(to: new DateOnly(2026, 1, 2));

        var result = Assert.IsType<OkObjectResult>(action.Result);
        var groups = Assert.IsAssignableFrom<IEnumerable<ItemGroup>>(result.Value);

        Assert.Equal(new[] { 1, 2 }, groups.Select(group => group.Id));
    }

    // Verifies that date filtering, sorting and pagination work together.
    [Fact]
    public async Task GetItemGroups_CombinesDateFilterSortingAndPagination()
    {
        await using var db = CreateDatabase();

        db.ItemGroups.AddRange(
            NewItemGroup(1, name: "Alpha",
                updatedAt: new DateTimeOffset(2026, 1, 1, 12, 0, 0, TimeSpan.Zero)),
            NewItemGroup(2, name: "Bravo",
                updatedAt: new DateTimeOffset(2026, 1, 2, 12, 0, 0, TimeSpan.Zero)),
            NewItemGroup(3, name: "Charlie",
                updatedAt: new DateTimeOffset(2026, 1, 2, 13, 0, 0, TimeSpan.Zero)),
            NewItemGroup(4, name: "Delta",
                updatedAt: new DateTimeOffset(2026, 1, 3, 12, 0, 0, TimeSpan.Zero)));

        await db.SaveChangesAsync();

        var controller = new ItemGroupsController(db);
        var action = await controller.GetItemGroups(
            page: 2,
            size: 1,
            from: new DateOnly(2026, 1, 2),
            to: new DateOnly(2026, 1, 2),
            sort: "desc",
            sortBy: "name");

        var result = Assert.IsType<OkObjectResult>(action.Result);
        var groups = Assert.IsAssignableFrom<IEnumerable<ItemGroup>>(result.Value);

        Assert.Equal(2, Assert.Single(groups).Id);
    }

    // Verifies that groups can be sorted by name in ascending order.
    [Fact]
    public async Task GetItemGroups_SortsByNameAscending()
    {
        await using var db = CreateDatabase();
        db.ItemGroups.AddRange(
            NewItemGroup(1, name: "Zebra"),
            NewItemGroup(2, name: "Apple"),
            NewItemGroup(3, name: "Mango"));
        await db.SaveChangesAsync();

        var controller = new ItemGroupsController(db);
        var action = await controller.GetItemGroups(sortBy: "name", sort: "asc");

        var result = Assert.IsType<OkObjectResult>(action.Result);
        var groups = Assert.IsAssignableFrom<IEnumerable<ItemGroup>>(result.Value);

        Assert.Equal(new[] { 2, 3, 1 }, groups.Select(group => group.Id));
    }

    // Verifies that groups can be sorted by name in descending order.
    [Fact]
    public async Task GetItemGroups_SortsByNameDescending()
    {
        await using var db = CreateDatabase();
        db.ItemGroups.AddRange(
            NewItemGroup(1, name: "Zebra"),
            NewItemGroup(2, name: "Apple"),
            NewItemGroup(3, name: "Mango"));
        await db.SaveChangesAsync();

        var controller = new ItemGroupsController(db);
        var action = await controller.GetItemGroups(sortBy: "name", sort: "desc");

        var result = Assert.IsType<OkObjectResult>(action.Result);
        var groups = Assert.IsAssignableFrom<IEnumerable<ItemGroup>>(result.Value);

        Assert.Equal(new[] { 1, 3, 2 }, groups.Select(group => group.Id));
    }

    // Verifies that invalid page and size values are rejected.
    [Theory]
    [InlineData(0, 20)]
    [InlineData(1, 101)]
    public async Task GetItemGroups_InvalidPagination_ReturnsBadRequest(
        int page,
        int size)
    {
        await using var db = CreateDatabase();
        var controller = new ItemGroupsController(db);

        var action = await controller.GetItemGroups(page: page, size: size);

        Assert.IsType<BadRequestObjectResult>(action.Result);
    }

    // Verifies that a date range with from later than to is rejected.
    [Fact]
    public async Task GetItemGroups_InvalidDateRange_ReturnsBadRequest()
    {
        await using var db = CreateDatabase();
        var controller = new ItemGroupsController(db);

        var action = await controller.GetItemGroups(
            from: new DateOnly(2026, 1, 3),
            to: new DateOnly(2026, 1, 2));

        Assert.IsType<BadRequestObjectResult>(action.Result);
    }

    // Verifies that unsupported sort directions are rejected.
    [Fact]
    public async Task GetItemGroups_InvalidSortDirection_ReturnsBadRequest()
    {
        await using var db = CreateDatabase();
        var controller = new ItemGroupsController(db);

        var action = await controller.GetItemGroups(sort: "random");

        Assert.IsType<BadRequestObjectResult>(action.Result);
    }

    // Verifies that unsupported sort fields are rejected.
    [Fact]
    public async Task GetItemGroups_InvalidSortField_ReturnsBadRequest()
    {
        await using var db = CreateDatabase();
        var controller = new ItemGroupsController(db);

        var action = await controller.GetItemGroups(sortBy: "password");

        Assert.IsType<BadRequestObjectResult>(action.Result);
    }
}
