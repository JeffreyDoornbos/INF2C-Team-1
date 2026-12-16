using CargoHub.Api.Controllers;
using CargoHub.Api.Data;
using CargoHub.Api.Domain;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace CargoHub.Api.Tests;

public class ClientsSuppliersTests
{
    private static CargoHubDbContext CreateDatabase()
    {
        var options = new DbContextOptionsBuilder<CargoHubDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;

        return new CargoHubDbContext(options);
    }

    private static Client NewClient(int id = 0) => new()
    {
        Id = id,
        Name = "Test Client",
        Address = "Teststraat 1",
        City = "Rotterdam",
        ZipCode = "3011AA",
        Province = "Zuid-Holland",
        Country = "Nederland",
        ContactName = "Testpersoon",
        ContactPhone = "0101234567",
        ContactEmail = "test@example.com"
    };

    private static Supplier NewSupplier(int id = 0) => new()
    {
        Id = id,
        Code = "SUP-001",
        Name = "Test Supplier",
        Address = "Leveranciersstraat 1",
        City = "Rotterdam",
        ZipCode = "3011AA",
        Province = "Zuid-Holland",
        Country = "Nederland",
        ContactName = "Contactpersoon",
        PhoneNumber = "0101234567",
        Reference = "REF-001"
    };

    [Fact]
    public async Task Clients_GetAll_EmptyDatabase_ReturnsEmptyList()
    {
        await using var db = CreateDatabase();
        var controller = new ClientsController(db);

        var result = Assert.IsType<OkObjectResult>(
            await controller.GetClients(ct: CancellationToken.None));

        var clients = Assert.IsAssignableFrom<IEnumerable<Client>>(result.Value);
        Assert.Empty(clients);
    }

    [Fact]
    public async Task Suppliers_GetAll_EmptyDatabase_ReturnsEmptyList()
    {
        await using var db = CreateDatabase();
        var controller = new SuppliersController(db);

        var result = Assert.IsType<OkObjectResult>(
            await controller.GetSuppliers(ct: CancellationToken.None));

        var suppliers = Assert.IsAssignableFrom<IEnumerable<Supplier>>(result.Value);
        Assert.Empty(suppliers);
    }

    [Fact]
    public async Task Clients_Post_CreatesRecordAndReturns201()
    {
        await using var db = CreateDatabase();
        var controller = new ClientsController(db);

        var result = await controller.AddClient(NewClient(), CancellationToken.None);

        Assert.Equal(201, Assert.IsType<StatusCodeResult>(result).StatusCode);
        Assert.Single(await db.Clients.ToListAsync());
        Assert.True((await db.Clients.SingleAsync()).CreatedAt > DateTimeOffset.MinValue);
    }

    [Fact]
    public async Task Suppliers_Post_CreatesRecordAndReturns201()
    {
        await using var db = CreateDatabase();
        var controller = new SuppliersController(db);

        var result = await controller.AddSupplier(NewSupplier(), CancellationToken.None);

        Assert.Equal(201, Assert.IsType<StatusCodeResult>(result).StatusCode);
        Assert.Single(await db.Suppliers.ToListAsync());
        Assert.True((await db.Suppliers.SingleAsync()).CreatedAt > DateTimeOffset.MinValue);
    }

    [Fact]
    public async Task Clients_GetById_ReturnsExistingClient()
    {
        await using var db = CreateDatabase();
        db.Clients.Add(NewClient(1));
        await db.SaveChangesAsync();

        var controller = new ClientsController(db);
        var result = Assert.IsType<JsonResult>(
            await controller.GetClient(1, CancellationToken.None));

        Assert.Equal(200, result.StatusCode);
        Assert.Equal("Test Client", Assert.IsType<Client>(result.Value).Name);
    }

    [Fact]
    public async Task Suppliers_GetById_ReturnsExistingSupplier()
    {
        await using var db = CreateDatabase();
        db.Suppliers.Add(NewSupplier(1));
        await db.SaveChangesAsync();

        var controller = new SuppliersController(db);
        var result = Assert.IsType<JsonResult>(
            await controller.GetSupplier(1, CancellationToken.None));

        Assert.Equal(200, result.StatusCode);
        Assert.Equal("Test Supplier", Assert.IsType<Supplier>(result.Value).Name);
    }

    [Fact]
    public async Task Clients_GetUnknownId_Returns200WithNull()
    {
        await using var db = CreateDatabase();
        var controller = new ClientsController(db);

        var result = Assert.IsType<JsonResult>(
            await controller.GetClient(99999, CancellationToken.None));

        Assert.Equal(200, result.StatusCode);
        Assert.Null(result.Value);
    }

    [Fact]
    public async Task Suppliers_GetUnknownId_Returns200WithNull()
    {
        await using var db = CreateDatabase();
        var controller = new SuppliersController(db);

        var result = Assert.IsType<JsonResult>(
            await controller.GetSupplier(99999, CancellationToken.None));

        Assert.Equal(200, result.StatusCode);
        Assert.Null(result.Value);
    }

    [Fact]
    public async Task Clients_Put_UpdatesRecord()
    {
        await using var db = CreateDatabase();
        db.Clients.Add(NewClient(1));
        await db.SaveChangesAsync();

        var controller = new ClientsController(db);
        var updated = NewClient(1);
        updated.Name = "Updated Client";

        var result = await controller.UpdateClient(
            1, updated, CancellationToken.None);

        Assert.IsType<OkResult>(result);
        Assert.Equal("Updated Client", (await db.Clients.SingleAsync()).Name);
    }

    [Fact]
    public async Task Suppliers_Put_UpdatesRecord()
    {
        await using var db = CreateDatabase();
        db.Suppliers.Add(NewSupplier(1));
        await db.SaveChangesAsync();

        var controller = new SuppliersController(db);
        var updated = NewSupplier(1);
        updated.Name = "Updated Supplier";

        var result = await controller.UpdateSupplier(
            1, updated, CancellationToken.None);

        Assert.IsType<OkResult>(result);
        Assert.Equal("Updated Supplier", (await db.Suppliers.SingleAsync()).Name);
    }

    [Fact]
    public async Task Clients_PutUnknownId_Returns200WithoutCreatingRecord()
    {
        await using var db = CreateDatabase();
        var controller = new ClientsController(db);

        var result = await controller.UpdateClient(
            99999, NewClient(), CancellationToken.None);

        Assert.IsType<OkResult>(result);
        Assert.Empty(await db.Clients.ToListAsync());
    }

    [Fact]
    public async Task Suppliers_PutUnknownId_Returns200WithoutCreatingRecord()
    {
        await using var db = CreateDatabase();
        var controller = new SuppliersController(db);

        var result = await controller.UpdateSupplier(
            99999, NewSupplier(), CancellationToken.None);

        Assert.IsType<OkResult>(result);
        Assert.Empty(await db.Suppliers.ToListAsync());
    }

    [Fact]
    public async Task Clients_Delete_RemovesRecord()
    {
        await using var db = CreateDatabase();
        db.Clients.Add(NewClient(1));
        await db.SaveChangesAsync();

        var controller = new ClientsController(db);
        var result = await controller.RemoveClient(1, CancellationToken.None);

        Assert.IsType<OkResult>(result);
        Assert.Empty(await db.Clients.ToListAsync());
    }

    [Fact]
    public async Task Suppliers_Delete_RemovesRecord()
    {
        await using var db = CreateDatabase();
        db.Suppliers.Add(NewSupplier(1));
        await db.SaveChangesAsync();

        var controller = new SuppliersController(db);
        var result = await controller.RemoveSupplier(1, CancellationToken.None);

        Assert.IsType<OkResult>(result);
        Assert.Empty(await db.Suppliers.ToListAsync());
    }

    [Fact]
    public async Task Clients_DeleteUnknownId_Returns200()
    {
        await using var db = CreateDatabase();
        var controller = new ClientsController(db);

        var result = await controller.RemoveClient(99999, CancellationToken.None);

        Assert.IsType<OkResult>(result);
    }

    [Fact]
    public async Task Suppliers_DeleteUnknownId_Returns200()
    {
        await using var db = CreateDatabase();
        var controller = new SuppliersController(db);

        var result = await controller.RemoveSupplier(99999, CancellationToken.None);

        Assert.IsType<OkResult>(result);
    }


    // Maakt drie clients aan met verschillende namen en wijzigingsdatums.
    private static async Task SeedClientsForListTests(CargoHubDbContext db)
    {
        var clients = new[]
        {
            NewClient(1),
            NewClient(2),
            NewClient(3)
        };

        clients[0].Name = "Alpha";
        clients[1].Name = "Bravo";
        clients[2].Name = "Charlie";

        for (var i = 0; i < clients.Length; i++)
        {
            clients[i].UpdatedAt = new DateTimeOffset(
                2025, 1, i + 1, 12, 0, 0, TimeSpan.Zero);
        }

        db.Clients.AddRange(clients);
        await db.SaveChangesAsync();
    }

    // Maakt drie suppliers aan met verschillende namen en wijzigingsdatums.
    private static async Task SeedSuppliersForListTests(CargoHubDbContext db)
    {
        var suppliers = new[]
        {
            NewSupplier(1),
            NewSupplier(2),
            NewSupplier(3)
        };

        suppliers[0].Name = "Alpha";
        suppliers[1].Name = "Bravo";
        suppliers[2].Name = "Charlie";

        for (var i = 0; i < suppliers.Length; i++)
        {
            suppliers[i].UpdatedAt = new DateTimeOffset(
                2025, 1, i + 1, 12, 0, 0, TimeSpan.Zero);
        }

        db.Suppliers.AddRange(suppliers);
        await db.SaveChangesAsync();
    }

    // Controleert of de tweede pagina alleen het tweede client-record teruggeeft.
    [Fact]
    public async Task Clients_GetClients_SecondPageReturnsNextRecord()
    {
        await using var db = CreateDatabase();
        await SeedClientsForListTests(db);
        var controller = new ClientsController(db);

        var result = Assert.IsType<OkObjectResult>(
            await controller.GetClients(page: 2, size: 1, ct: CancellationToken.None));

        var clients = Assert.IsAssignableFrom<IEnumerable<Client>>(result.Value);
        Assert.Equal(2, Assert.Single(clients).Id);
    }

    // Controleert of het datumfilter clients binnen de opgegeven periode teruggeeft.
    [Fact]
    public async Task Clients_GetClients_DateFilterReturnsMatchingRecords()
    {
        await using var db = CreateDatabase();
        await SeedClientsForListTests(db);
        var controller = new ClientsController(db);

        var result = Assert.IsType<OkObjectResult>(
            await controller.GetClients(
                from: new DateOnly(2025, 1, 2),
                to: new DateOnly(2025, 1, 3),
                ct: CancellationToken.None));

        var clients = Assert.IsAssignableFrom<IEnumerable<Client>>(result.Value);
        Assert.Equal(new[] { 2, 3 }, clients.Select(x => x.Id).ToArray());
    }

    // Controleert of datumfilter, sortering en paginering voor clients samenwerken.
    [Fact]
    public async Task Clients_GetClients_CombinesFilteringSortingAndPagination()
    {
        await using var db = CreateDatabase();
        await SeedClientsForListTests(db);
        var controller = new ClientsController(db);

        var result = Assert.IsType<OkObjectResult>(
            await controller.GetClients(
                page: 2,
                size: 1,
                from: new DateOnly(2025, 1, 1),
                to: new DateOnly(2025, 1, 3),
                sort: "desc",
                sortBy: "name",
                ct: CancellationToken.None));

        var clients = Assert.IsAssignableFrom<IEnumerable<Client>>(result.Value);
        Assert.Equal(2, Assert.Single(clients).Id);
    }

    // Controleert of clients correct oplopend en aflopend op naam worden gesorteerd.
    [Theory]
    [InlineData("asc", 1, 2, 3)]
    [InlineData("desc", 3, 2, 1)]
    public async Task Clients_GetClients_SortsByName(
        string sort, int firstId, int secondId, int thirdId)
    {
        await using var db = CreateDatabase();
        await SeedClientsForListTests(db);
        var controller = new ClientsController(db);

        var result = Assert.IsType<OkObjectResult>(
            await controller.GetClients(
                sort: sort, sortBy: "name", ct: CancellationToken.None));

        var clients = Assert.IsAssignableFrom<IEnumerable<Client>>(result.Value);
        Assert.Equal(new[] { firstId, secondId, thirdId }, clients.Select(x => x.Id));
    }

    // Controleert of ongeldige queryparameters voor clients een Bad Request opleveren.
    [Theory]
    [InlineData(0, 20, "asc", "id")]
    [InlineData(1, 101, "asc", "id")]
    [InlineData(1, 20, "sideways", "id")]
    [InlineData(1, 20, "asc", "password")]
    public async Task Clients_GetClients_InvalidQueryReturnsBadRequest(
        int page, int size, string sort, string sortBy)
    {
        await using var db = CreateDatabase();
        var controller = new ClientsController(db);

        var result = await controller.GetClients(
            page: page, size: size, sort: sort, sortBy: sortBy,
            ct: CancellationToken.None);

        Assert.IsType<BadRequestObjectResult>(result);
    }

    // Controleert of de tweede pagina alleen het tweede supplier-record teruggeeft.
    [Fact]
    public async Task Suppliers_GetSuppliers_SecondPageReturnsNextRecord()
    {
        await using var db = CreateDatabase();
        await SeedSuppliersForListTests(db);
        var controller = new SuppliersController(db);

        var result = Assert.IsType<OkObjectResult>(
            await controller.GetSuppliers(page: 2, size: 1, ct: CancellationToken.None));

        var suppliers = Assert.IsAssignableFrom<IEnumerable<Supplier>>(result.Value);
        Assert.Equal(2, Assert.Single(suppliers).Id);
    }

    // Controleert of het datumfilter suppliers binnen de opgegeven periode teruggeeft.
    [Fact]
    public async Task Suppliers_GetSuppliers_DateFilterReturnsMatchingRecords()
    {
        await using var db = CreateDatabase();
        await SeedSuppliersForListTests(db);
        var controller = new SuppliersController(db);

        var result = Assert.IsType<OkObjectResult>(
            await controller.GetSuppliers(
                from: new DateOnly(2025, 1, 2),
                to: new DateOnly(2025, 1, 3),
                ct: CancellationToken.None));

        var suppliers = Assert.IsAssignableFrom<IEnumerable<Supplier>>(result.Value);
        Assert.Equal(new[] { 2, 3 }, suppliers.Select(x => x.Id).ToArray());
    }

    // Controleert of datumfilter, sortering en paginering voor suppliers samenwerken.
    [Fact]
    public async Task Suppliers_GetSuppliers_CombinesFilteringSortingAndPagination()
    {
        await using var db = CreateDatabase();
        await SeedSuppliersForListTests(db);
        var controller = new SuppliersController(db);

        var result = Assert.IsType<OkObjectResult>(
            await controller.GetSuppliers(
                page: 2,
                size: 1,
                from: new DateOnly(2025, 1, 1),
                to: new DateOnly(2025, 1, 3),
                sort: "desc",
                sortBy: "name",
                ct: CancellationToken.None));

        var suppliers = Assert.IsAssignableFrom<IEnumerable<Supplier>>(result.Value);
        Assert.Equal(2, Assert.Single(suppliers).Id);
    }

    // Controleert of suppliers correct oplopend en aflopend op naam worden gesorteerd.
    [Theory]
    [InlineData("asc", 1, 2, 3)]
    [InlineData("desc", 3, 2, 1)]
    public async Task Suppliers_GetSuppliers_SortsByName(
        string sort, int firstId, int secondId, int thirdId)
    {
        await using var db = CreateDatabase();
        await SeedSuppliersForListTests(db);
        var controller = new SuppliersController(db);

        var result = Assert.IsType<OkObjectResult>(
            await controller.GetSuppliers(
                sort: sort, sortBy: "name", ct: CancellationToken.None));

        var suppliers = Assert.IsAssignableFrom<IEnumerable<Supplier>>(result.Value);
        Assert.Equal(new[] { firstId, secondId, thirdId }, suppliers.Select(x => x.Id));
    }

    // Controleert of ongeldige queryparameters voor suppliers een Bad Request opleveren.
    [Theory]
    [InlineData(0, 20, "asc", "id")]
    [InlineData(1, 101, "asc", "id")]
    [InlineData(1, 20, "sideways", "id")]
    [InlineData(1, 20, "asc", "password")]
    public async Task Suppliers_GetSuppliers_InvalidQueryReturnsBadRequest(
        int page, int size, string sort, string sortBy)
    {
        await using var db = CreateDatabase();
        var controller = new SuppliersController(db);

        var result = await controller.GetSuppliers(
            page: page, size: size, sort: sort, sortBy: sortBy,
            ct: CancellationToken.None);

        Assert.IsType<BadRequestObjectResult>(result);
    }

}

