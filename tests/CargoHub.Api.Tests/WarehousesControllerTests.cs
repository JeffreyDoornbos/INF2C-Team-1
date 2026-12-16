using CargoHub.Api.Controllers;
using CargoHub.Api.Data;
using CargoHub.Api.Domain;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace CargoHub.Api.Tests;

public class WarehousesControllerTests
{
    // Creates a new in-memory database for each test.
    private static CargoHubDbContext CreateDatabase()
    {
        var options = new DbContextOptionsBuilder<CargoHubDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;

        return new CargoHubDbContext(options);
    }

    // Creates a warehouse with default test values.
    private static Warehouse NewWarehouse(int id = 1) => new()
    {
        Id = id,
        Code = "WH-001",
        Name = "Test Warehouse",
        Address = "Test Street 1",
        City = "Rotterdam",
        ZipCode = "3000AA",
        Province = "South Holland",
        Country = "Netherlands",
        ContactName = "Test Contact",
        ContactPhone = "0101234567",
        ContactEmail = "test@example.com"
    };

    // Creates a location linked to a warehouse.
    private static Location NewLocation(int id, int warehouseId) => new()
    {
        Id = id,
        WarehouseId = warehouseId,
        Code = $"LOC-{id:000}",
        Name = $"Test Location {id}"
    };

    // Tests if all warehouses are returned.
    [Fact]
    public async Task GetWarehouses_ReturnsAllWarehouses()
    {
        await using var db = CreateDatabase();

        // Add two warehouses to the database.
        db.Warehouses.AddRange(NewWarehouse(1), NewWarehouse(2));
        await db.SaveChangesAsync();

        var controller = new WarehousesController(db);
        var action = await controller.GetWarehouses();

        // Check if both warehouses are returned.
        var result = Assert.IsType<OkObjectResult>(action.Result);
        var warehouses = Assert.IsAssignableFrom<IEnumerable<Warehouse>>(result.Value);

        Assert.Equal(2, warehouses.Count());
    }


    // Tests if warehouse pagination returns only the requested page.
    [Fact]
    public async Task GetWarehouses_ReturnsRequestedPage()
    {
        await using var db = CreateDatabase();

        db.Warehouses.AddRange(
            NewWarehouse(1),
            NewWarehouse(2),
            NewWarehouse(3));

        await db.SaveChangesAsync();

        var controller = new WarehousesController(db);
        var action = await controller.GetWarehouses(page: 2, size: 1);

        var result = Assert.IsType<OkObjectResult>(action.Result);
        var warehouses = Assert.IsAssignableFrom<IEnumerable<Warehouse>>(result.Value);

        var warehouse = Assert.Single(warehouses);
        Assert.Equal(2, warehouse.Id);
    }

    // Tests if warehouses can be filtered by an inclusive UpdatedAt date range.
    [Fact]
    public async Task GetWarehouses_DateFilter_ReturnsMatchingRecords()
    {
        await using var db = CreateDatabase();

        var first = NewWarehouse(1);
        first.UpdatedAt = new DateTimeOffset(2025, 1, 1, 12, 0, 0, TimeSpan.Zero);

        var second = NewWarehouse(2);
        second.UpdatedAt = new DateTimeOffset(2025, 1, 2, 12, 0, 0, TimeSpan.Zero);

        var third = NewWarehouse(3);
        third.UpdatedAt = new DateTimeOffset(2025, 1, 3, 12, 0, 0, TimeSpan.Zero);

        db.Warehouses.AddRange(first, second, third);
        await db.SaveChangesAsync();

        var controller = new WarehousesController(db);
        var action = await controller.GetWarehouses(
            from: new DateOnly(2025, 1, 2),
            to: new DateOnly(2025, 1, 2));

        var result = Assert.IsType<OkObjectResult>(action.Result);
        var warehouses = Assert.IsAssignableFrom<IEnumerable<Warehouse>>(result.Value);

        var warehouse = Assert.Single(warehouses);
        Assert.Equal(2, warehouse.Id);
    }

    // Tests whether date filtering, sorting and pagination work together.
    [Fact]
    public async Task GetWarehouses_CombinesDateFilterSortingAndPagination()
    {
        await using var db = CreateDatabase();

        var first = NewWarehouse(1);
        first.UpdatedAt = new DateTimeOffset(2025, 1, 1, 12, 0, 0, TimeSpan.Zero);

        var second = NewWarehouse(2);
        second.UpdatedAt = new DateTimeOffset(2025, 1, 2, 12, 0, 0, TimeSpan.Zero);

        var third = NewWarehouse(3);
        third.UpdatedAt = new DateTimeOffset(2025, 1, 2, 13, 0, 0, TimeSpan.Zero);

        var fourth = NewWarehouse(4);
        fourth.UpdatedAt = new DateTimeOffset(2025, 1, 3, 12, 0, 0, TimeSpan.Zero);

        db.Warehouses.AddRange(first, second, third, fourth);
        await db.SaveChangesAsync();

        var controller = new WarehousesController(db);

        var action = await controller.GetWarehouses(
            page: 2,
            size: 1,
            from: new DateOnly(2025, 1, 2),
            to: new DateOnly(2025, 1, 2),
            sort: "desc",
            sortBy: "id");

        var result = Assert.IsType<OkObjectResult>(action.Result);
        var warehouses = Assert.IsAssignableFrom<IEnumerable<Warehouse>>(result.Value);

        var warehouse = Assert.Single(warehouses);
        Assert.Equal(2, warehouse.Id);
    }

    // Tests if warehouses can be sorted by ID in ascending order.
    [Fact]
    public async Task GetWarehouses_SortsByIdAscending()
    {
        await using var db = CreateDatabase();

        db.Warehouses.AddRange(
            NewWarehouse(3),
            NewWarehouse(1),
            NewWarehouse(2));

        await db.SaveChangesAsync();

        var controller = new WarehousesController(db);
        var action = await controller.GetWarehouses(sort: "asc", sortBy: "id");

        var result = Assert.IsType<OkObjectResult>(action.Result);
        var warehouses = Assert.IsAssignableFrom<IEnumerable<Warehouse>>(result.Value);

        Assert.Equal(new[] { 1, 2, 3 }, warehouses.Select(x => x.Id));
    }

    // Tests if warehouses can be sorted by ID in descending order.
    [Fact]
    public async Task GetWarehouses_SortsByIdDescending()
    {
        await using var db = CreateDatabase();

        db.Warehouses.AddRange(
            NewWarehouse(1),
            NewWarehouse(3),
            NewWarehouse(2));

        await db.SaveChangesAsync();

        var controller = new WarehousesController(db);
        var action = await controller.GetWarehouses(sort: "desc", sortBy: "id");

        var result = Assert.IsType<OkObjectResult>(action.Result);
        var warehouses = Assert.IsAssignableFrom<IEnumerable<Warehouse>>(result.Value);

        Assert.Equal(new[] { 3, 2, 1 }, warehouses.Select(x => x.Id));
    }

    // Tests if invalid pagination parameters return HTTP 400.
    [Theory]
    [InlineData(0, 20)]
    [InlineData(1, 101)]
    public async Task GetWarehouses_InvalidPagination_ReturnsBadRequest(int page, int size)
    {
        await using var db = CreateDatabase();

        var controller = new WarehousesController(db);
        var action = await controller.GetWarehouses(page: page, size: size);

        Assert.IsType<BadRequestObjectResult>(action.Result);
    }

    // Tests if an invalid date range returns HTTP 400.
    [Fact]
    public async Task GetWarehouses_InvalidDateRange_ReturnsBadRequest()
    {
        await using var db = CreateDatabase();

        var controller = new WarehousesController(db);
        var action = await controller.GetWarehouses(
            from: new DateOnly(2025, 2, 1),
            to: new DateOnly(2025, 1, 1));

        Assert.IsType<BadRequestObjectResult>(action.Result);
    }

    // Tests if an invalid sort direction returns HTTP 400.
    [Fact]
    public async Task GetWarehouses_InvalidSortDirection_ReturnsBadRequest()
    {
        await using var db = CreateDatabase();

        var controller = new WarehousesController(db);
        var action = await controller.GetWarehouses(sort: "random");

        Assert.IsType<BadRequestObjectResult>(action.Result);
    }

    // Tests if an unsupported sort field returns HTTP 400.
    [Fact]
    public async Task GetWarehouses_InvalidSortField_ReturnsBadRequest()
    {
        await using var db = CreateDatabase();

        var controller = new WarehousesController(db);
        var action = await controller.GetWarehouses(sortBy: "password");

        Assert.IsType<BadRequestObjectResult>(action.Result);
    }


    // Tests if an existing warehouse can be found by ID.
    [Fact]
    public async Task GetWarehouse_ReturnsExistingWarehouse()
    {
        await using var db = CreateDatabase();
        db.Warehouses.Add(NewWarehouse(1));
        await db.SaveChangesAsync();

        var controller = new WarehousesController(db);
        var action = await controller.GetWarehouse(1);

        // Check if the correct warehouse is returned.
        var result = Assert.IsType<OkObjectResult>(action.Result);
        var warehouse = Assert.IsType<Warehouse>(result.Value);

        Assert.Equal(1, warehouse.Id);
        Assert.Equal("WH-001", warehouse.Code);
        Assert.Equal("Test Warehouse", warehouse.Name);
    }

    // Tests if an unknown warehouse ID returns 404.
    [Fact]
    public async Task GetWarehouse_UnknownId_ReturnsNotFound()
    {
        await using var db = CreateDatabase();
        var controller = new WarehousesController(db);

        var action = await controller.GetWarehouse(999);

        // Check if the controller returns NotFound.
        Assert.IsType<NotFoundResult>(action.Result);
    }

    // Tests if locations for a warehouse are returned.
    [Fact]
    public async Task GetLocationsInWarehouse_ReturnsMatchingLocations()
    {
        await using var db = CreateDatabase();

        // Add two warehouses and locations for both.
        db.Warehouses.AddRange(NewWarehouse(1), NewWarehouse(2));
        db.Locations.AddRange(
            NewLocation(1, 1),
            NewLocation(2, 1),
            NewLocation(3, 2));

        await db.SaveChangesAsync();

        var controller = new WarehousesController(db);
        var action = await controller.GetLocationsInWarehouse(1);

        // Check if only locations for warehouse 1 are returned.
        var result = Assert.IsType<OkObjectResult>(action.Result);
        var locations = Assert.IsAssignableFrom<IEnumerable<Location>>(result.Value);

        Assert.Equal(2, locations.Count());
        Assert.All(locations, location => Assert.Equal(1, location.WarehouseId));
    }


    // Tests if pagination returns only the requested locations of a warehouse.
    [Fact]
    public async Task GetLocationsInWarehouse_ReturnsRequestedPage()
    {
        await using var db = CreateDatabase();

        db.Warehouses.Add(NewWarehouse(1));
        db.Locations.AddRange(
            NewLocation(1, 1),
            NewLocation(2, 1),
            NewLocation(3, 1));

        await db.SaveChangesAsync();

        var controller = new WarehousesController(db);
        var action = await controller.GetLocationsInWarehouse(1, page: 2, size: 1);

        var result = Assert.IsType<OkObjectResult>(action.Result);
        var locations = Assert.IsAssignableFrom<IEnumerable<Location>>(result.Value);

        var location = Assert.Single(locations);
        Assert.Equal(2, location.Id);
        Assert.Equal(1, location.WarehouseId);
    }

    // Tests if locations in a warehouse can be sorted in descending order.
    [Fact]
    public async Task GetLocationsInWarehouse_SortsByIdDescending()
    {
        await using var db = CreateDatabase();

        db.Warehouses.Add(NewWarehouse(1));
        db.Locations.AddRange(
            NewLocation(1, 1),
            NewLocation(3, 1),
            NewLocation(2, 1));

        await db.SaveChangesAsync();

        var controller = new WarehousesController(db);
        var action = await controller.GetLocationsInWarehouse(1, sort: "desc", sortBy: "id");

        var result = Assert.IsType<OkObjectResult>(action.Result);
        var locations = Assert.IsAssignableFrom<IEnumerable<Location>>(result.Value);

        Assert.Equal(new[] { 3, 2, 1 }, locations.Select(x => x.Id));
    }

    // Tests if invalid pagination parameters return HTTP 400 for warehouse locations.
    [Theory]
    [InlineData(0, 20)]
    [InlineData(1, 101)]
    public async Task GetLocationsInWarehouse_InvalidPagination_ReturnsBadRequest(int page, int size)
    {
        await using var db = CreateDatabase();

        db.Warehouses.Add(NewWarehouse(1));
        await db.SaveChangesAsync();

        var controller = new WarehousesController(db);
        var action = await controller.GetLocationsInWarehouse(1, page: page, size: size);

        Assert.IsType<BadRequestObjectResult>(action.Result);
    }

    // Tests if an invalid sort direction returns HTTP 400 for warehouse locations.
    [Fact]
    public async Task GetLocationsInWarehouse_InvalidSortDirection_ReturnsBadRequest()
    {
        await using var db = CreateDatabase();

        db.Warehouses.Add(NewWarehouse(1));
        await db.SaveChangesAsync();

        var controller = new WarehousesController(db);
        var action = await controller.GetLocationsInWarehouse(1, sort: "random");

        Assert.IsType<BadRequestObjectResult>(action.Result);
    }

    // Tests if an unsupported sort field returns HTTP 400 for warehouse locations.
    [Fact]
    public async Task GetLocationsInWarehouse_InvalidSortField_ReturnsBadRequest()
    {
        await using var db = CreateDatabase();

        db.Warehouses.Add(NewWarehouse(1));
        await db.SaveChangesAsync();

        var controller = new WarehousesController(db);
        var action = await controller.GetLocationsInWarehouse(1, sortBy: "password");

        Assert.IsType<BadRequestObjectResult>(action.Result);
    }


    // Tests if location lookup for an unknown warehouse returns 404.
    [Fact]
    public async Task GetLocationsInWarehouse_UnknownId_ReturnsNotFound()
    {
        await using var db = CreateDatabase();
        var controller = new WarehousesController(db);

        var action = await controller.GetLocationsInWarehouse(999);

        // Check if the controller returns NotFound.
        Assert.IsType<NotFoundResult>(action.Result);
    }

    // Tests if a new warehouse can be created.
    [Fact]
    public async Task AddWarehouse_CreatesRecordAndReturns201()
    {
        await using var db = CreateDatabase();
        var controller = new WarehousesController(db);

        var result = await controller.AddWarehouse(NewWarehouse());

        // Check if the controller returns HTTP 201 Created.
        var created = Assert.IsType<ObjectResult>(result.Result);
        Assert.Equal(201, created.StatusCode);

        // Check if the warehouse was saved with timestamps.
        var warehouse = await db.Warehouses.SingleAsync();

        Assert.Equal(1, warehouse.Id);
        Assert.Equal("WH-001", warehouse.Code);
        Assert.Equal("Test Warehouse", warehouse.Name);
        Assert.True(warehouse.CreatedAt > DateTimeOffset.MinValue);
        Assert.True(warehouse.UpdatedAt > DateTimeOffset.MinValue);
    }

    // Tests if an existing warehouse can be updated.
    [Fact]
    public async Task UpdateWarehouse_UpdatesExistingRecord()
    {
        await using var db = CreateDatabase();
        db.Warehouses.Add(NewWarehouse(1));
        await db.SaveChangesAsync();

        var controller = new WarehousesController(db);

        // Change the warehouse properties.
        var updated = NewWarehouse(1);
        updated.Code = "WH-UPDATED";
        updated.Name = "Updated Warehouse";
        updated.Address = "New Street 2";
        updated.City = "Amsterdam";
        updated.ZipCode = "1000AA";
        updated.Province = "North Holland";
        updated.Country = "Netherlands";
        updated.ContactName = "New Contact";
        updated.ContactPhone = "0209876543";
        updated.ContactEmail = "new@example.com";

        var result = await controller.UpdateWarehouse(1, updated);

        // Check if the updated warehouse is returned.
        var response = Assert.IsType<OkObjectResult>(result);
        var warehouse = Assert.IsType<Warehouse>(response.Value);

        Assert.Equal("WH-UPDATED", warehouse.Code);
        Assert.Equal("Updated Warehouse", warehouse.Name);
        Assert.Equal("New Street 2", warehouse.Address);
        Assert.Equal("Amsterdam", warehouse.City);
        Assert.Equal("1000AA", warehouse.ZipCode);
        Assert.Equal("North Holland", warehouse.Province);
        Assert.Equal("Netherlands", warehouse.Country);
        Assert.Equal("New Contact", warehouse.ContactName);
        Assert.Equal("0209876543", warehouse.ContactPhone);
        Assert.Equal("new@example.com", warehouse.ContactEmail);
        Assert.True(warehouse.UpdatedAt > DateTimeOffset.MinValue);
    }

    // Tests if updating an unknown warehouse returns 404.
    [Fact]
    public async Task UpdateWarehouse_UnknownId_ReturnsNotFound()
    {
        await using var db = CreateDatabase();
        var controller = new WarehousesController(db);

        var result = await controller.UpdateWarehouse(999, NewWarehouse(999));

        // Check if no warehouse was created.
        Assert.IsType<NotFoundResult>(result);
        Assert.Empty(await db.Warehouses.ToListAsync());
    }

    // Tests if an existing warehouse can be deleted.
    [Fact]
    public async Task DeleteWarehouse_RemovesRecord()
    {
        await using var db = CreateDatabase();
        db.Warehouses.Add(NewWarehouse(1));
        await db.SaveChangesAsync();

        var controller = new WarehousesController(db);
        var result = await controller.DeleteWarehouse(1);

        // Check if the warehouse was deleted successfully.
        Assert.IsType<OkResult>(result);
        Assert.Empty(await db.Warehouses.ToListAsync());
    }

    // Tests if deleting an unknown warehouse returns 404.
    [Fact]
    public async Task DeleteWarehouse_UnknownId_ReturnsNotFound()
    {
        await using var db = CreateDatabase();
        var controller = new WarehousesController(db);

        var result = await controller.DeleteWarehouse(999);

        // Check if the controller returns NotFound.
        Assert.IsType<NotFoundResult>(result);
    }
}