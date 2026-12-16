
using CargoHub.Api.Controllers;
using CargoHub.Api.Data;
using CargoHub.Api.Domain;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Xunit;

namespace CargoHub.Api.Tests;

public sealed class OrdersControllerTests
{
    // Maakt voor iedere test een aparte in-memory database.
    private static CargoHubDbContext CreateDatabase()
    {
        var options = new DbContextOptionsBuilder<CargoHubDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .ConfigureWarnings(w => w.Ignore(InMemoryEventId.TransactionIgnoredWarning))
            .Options;

        return new CargoHubDbContext(options);
    }

    // Maakt een order met herkenbare waarden voor de tests.
    private static Order NewOrder(int id, int clientId = 10) => new()
    {
        Id = id,
        ClientId = clientId,
        ShipToClientId = 20,
        BillToClientId = 30,
        WarehouseId = 1,
        OrderDate = new DateOnly(2026, 1, id),
        RequestDate = new DateOnly(2026, 1, id + 1),
        Reference = $"REF-{id}",
        CustomerPoNumber = $"PO-{id}",
        OrderStatus = id % 2 == 0 ? "Completed" : "Pending",
        CreatedAt = new DateTimeOffset(2026, 1, id, 10, 0, 0, TimeSpan.Zero),
        UpdatedAt = new DateTimeOffset(2026, 1, id, 12, 0, 0, TimeSpan.Zero),
        StatusChangedAt = DateTimeOffset.UtcNow
    };

    // Maakt een orderregel voor een specifieke order.
    private static OrderItem NewOrderItem(int id, int orderId, int itemId, int amount, decimal unitPrice = 5m) => new()
    {
        Id = id,
        OrderId = orderId,
        ItemId = itemId,
        Amount = amount,
        UnitPrice = unitPrice
    };

    // Controleert of een GET-request alle orders teruggeeft.
    [Fact]
    public async Task GetOrders_ReturnsAllOrders()
    {
        await using var db = CreateDatabase();
        db.Orders.AddRange(NewOrder(1), NewOrder(2), NewOrder(3));
        await db.SaveChangesAsync();

        var controller = new OrdersController(db);

        var result = await controller.GetOrders();

        var ok = Assert.IsType<OkObjectResult>(result);
        var orders = Assert.IsType<List<OrderResponse>>(ok.Value);
        Assert.Equal(3, orders.Count);
    }

    // Controleert of paginering de juiste pagina teruggeeft.
    [Fact]
    public async Task GetOrders_ReturnsRequestedPage()
    {
        await using var db = CreateDatabase();
        db.Orders.AddRange(NewOrder(1), NewOrder(2), NewOrder(3));
        await db.SaveChangesAsync();

        var controller = new OrdersController(db);

        var result = await controller.GetOrders(page: 2, size: 1);

        var ok = Assert.IsType<OkObjectResult>(result);
        var orders = Assert.IsType<List<OrderResponse>>(ok.Value);
        Assert.Single(orders);
        Assert.Equal(2, orders[0].Id);
    }

    // Controleert of de from-filter inclusief de opgegeven datum werkt.
    [Fact]
    public async Task GetOrders_FiltersFromDate()
    {
        await using var db = CreateDatabase();
        db.Orders.AddRange(NewOrder(1), NewOrder(2), NewOrder(3));
        await db.SaveChangesAsync();

        var controller = new OrdersController(db);

        var result = await controller.GetOrders(from: new DateOnly(2026, 1, 2));

        var ok = Assert.IsType<OkObjectResult>(result);
        var orders = Assert.IsType<List<OrderResponse>>(ok.Value);
        Assert.Equal(new[] { 2, 3 }, orders.Select(x => x.Id));
    }

    // Controleert of de to-filter inclusief de opgegeven datum werkt.
    [Fact]
    public async Task GetOrders_FiltersToDate()
    {
        await using var db = CreateDatabase();
        db.Orders.AddRange(NewOrder(1), NewOrder(2), NewOrder(3));
        await db.SaveChangesAsync();

        var controller = new OrdersController(db);

        var result = await controller.GetOrders(to: new DateOnly(2026, 1, 2));

        var ok = Assert.IsType<OkObjectResult>(result);
        var orders = Assert.IsType<List<OrderResponse>>(ok.Value);
        Assert.Equal(new[] { 1, 2 }, orders.Select(x => x.Id));
    }

    // Controleert of datumfilter, sortering en paginering samenwerken.
    [Fact]
    public async Task GetOrders_CombinesDateFilterSortingAndPagination()
    {
        await using var db = CreateDatabase();

        db.Orders.AddRange(
            NewOrder(1),
            NewOrder(2),
            NewOrder(3),
            NewOrder(4));

        await db.SaveChangesAsync();

        var controller = new OrdersController(db);

        var result = await controller.GetOrders(
            page: 2,
            size: 1,
            from: new DateOnly(2026, 1, 2),
            to: new DateOnly(2026, 1, 3),
            sort: "desc",
            sortBy: "id");

        var ok = Assert.IsType<OkObjectResult>(result);
        var orders = Assert.IsType<List<OrderResponse>>(ok.Value);

        var order = Assert.Single(orders);
        Assert.Equal(2, order.Id);
    }

    // Controleert of orders oplopend op referentie worden gesorteerd.
    [Fact]
    public async Task GetOrders_SortsReferenceAscending()
    {
        await using var db = CreateDatabase();
        db.Orders.AddRange(NewOrder(3), NewOrder(1), NewOrder(2));
        await db.SaveChangesAsync();

        var controller = new OrdersController(db);

        var result = await controller.GetOrders(sort: "asc", sortBy: "reference");

        var ok = Assert.IsType<OkObjectResult>(result);
        var orders = Assert.IsType<List<OrderResponse>>(ok.Value);
        Assert.Equal(new[] { "REF-1", "REF-2", "REF-3" }, orders.Select(x => x.Reference));
    }

    // Controleert of orders aflopend op ID worden gesorteerd.
    [Fact]
    public async Task GetOrders_SortsIdDescending()
    {
        await using var db = CreateDatabase();
        db.Orders.AddRange(NewOrder(1), NewOrder(2), NewOrder(3));
        await db.SaveChangesAsync();

        var controller = new OrdersController(db);

        var result = await controller.GetOrders(sort: "desc", sortBy: "id");

        var ok = Assert.IsType<OkObjectResult>(result);
        var orders = Assert.IsType<List<OrderResponse>>(ok.Value);
        Assert.Equal(new[] { 3, 2, 1 }, orders.Select(x => x.Id));
    }

    // Controleert dat een ongeldige paginanummerwaarde een 400 geeft.
    [Theory]
    [InlineData(0, 20)]
    [InlineData(-1, 20)]
    [InlineData(1, 101)]
    public async Task GetOrders_InvalidPagination_ReturnsBadRequest(int page, int size)
    {
        await using var db = CreateDatabase();
        var controller = new OrdersController(db);

        var result = await controller.GetOrders(page: page, size: size);

        Assert.IsType<BadRequestObjectResult>(result);
    }

    // Controleert dat een omgekeerd datumbereik een 400 geeft.
    [Fact]
    public async Task GetOrders_InvalidDateRange_ReturnsBadRequest()
    {
        await using var db = CreateDatabase();
        var controller = new OrdersController(db);

        var result = await controller.GetOrders(
            from: new DateOnly(2026, 2, 1),
            to: new DateOnly(2026, 1, 1));

        Assert.IsType<BadRequestObjectResult>(result);
    }

    // Controleert dat een ongeldige sorteerrichting een 400 geeft.
    [Fact]
    public async Task GetOrders_InvalidSortDirection_ReturnsBadRequest()
    {
        await using var db = CreateDatabase();
        var controller = new OrdersController(db);

        var result = await controller.GetOrders(sort: "random");

        Assert.IsType<BadRequestObjectResult>(result);
    }

    // Controleert dat een niet-toegestaan sorteerveld een 400 geeft.
    [Fact]
    public async Task GetOrders_InvalidSortBy_ReturnsBadRequest()
    {
        await using var db = CreateDatabase();
        var controller = new OrdersController(db);

        var result = await controller.GetOrders(sortBy: "password");

        Assert.IsType<BadRequestObjectResult>(result);
    }

    // Controleert dat orders voor een client worden gefilterd.
    [Fact]
    public async Task GetOrdersForClient_ReturnsOnlyMatchingOrders()
    {
        await using var db = CreateDatabase();
        db.Orders.AddRange(
            NewOrder(1, clientId: 10),
            NewOrder(2, clientId: 20),
            NewOrder(3, clientId: 99));
        await db.SaveChangesAsync();

        var controller = new OrdersController(db);

        var result = await controller.GetOrdersForClient(10);

        var ok = Assert.IsType<OkObjectResult>(result);
        var orders = Assert.IsType<List<OrderResponse>>(ok.Value);
        Assert.Single(orders);
        Assert.Equal(1, orders[0].Id);
    }

    // Controleert dat paginering ook bij orders van een client werkt.
    [Fact]
    public async Task GetOrdersForClient_ReturnsRequestedPage()
    {
        await using var db = CreateDatabase();
        db.Orders.AddRange(
            NewOrder(1, clientId: 10),
            NewOrder(2, clientId: 10),
            NewOrder(3, clientId: 10));
        await db.SaveChangesAsync();

        var controller = new OrdersController(db);

        var result = await controller.GetOrdersForClient(10, page: 2, size: 1);

        var ok = Assert.IsType<OkObjectResult>(result);
        var orders = Assert.IsType<List<OrderResponse>>(ok.Value);
        Assert.Single(orders);
        Assert.Equal(2, orders[0].Id);
    }

    // Controleert dat de clientfilter ook ShipToClientId gebruikt.
    [Fact]
    public async Task GetOrdersForClient_MatchesShipToClient()
    {
        await using var db = CreateDatabase();
        db.Orders.Add(NewOrder(1, clientId: 99));
        await db.SaveChangesAsync();

        var controller = new OrdersController(db);

        var result = await controller.GetOrdersForClient(20);

        var ok = Assert.IsType<OkObjectResult>(result);
        var orders = Assert.IsType<List<OrderResponse>>(ok.Value);
        Assert.Single(orders);
    }

    // Controleert dat de clientfilter ook BillToClientId gebruikt.
    [Fact]
    public async Task GetOrdersForClient_MatchesBillToClient()
    {
        await using var db = CreateDatabase();
        db.Orders.Add(NewOrder(1, clientId: 99));
        await db.SaveChangesAsync();

        var controller = new OrdersController(db);

        var result = await controller.GetOrdersForClient(30);

        var ok = Assert.IsType<OkObjectResult>(result);
        var orders = Assert.IsType<List<OrderResponse>>(ok.Value);
        Assert.Single(orders);
    }

    // Controleert dat ongeldige queryparameters bij de clientroute een 400 geven.
    [Fact]
    public async Task GetOrdersForClient_InvalidSortBy_ReturnsBadRequest()
    {
        await using var db = CreateDatabase();
        var controller = new OrdersController(db);

        var result = await controller.GetOrdersForClient(10, sortBy: "unknown");

        Assert.IsType<BadRequestObjectResult>(result);
    }

    // Controleert of de items-endpoint alle regels van de gekozen order teruggeeft.
    [Fact]
    public async Task GetItems_ReturnsItemsForOrder()
    {
        await using var db = CreateDatabase();
        db.OrderItems.AddRange(
            NewOrderItem(1, 10, 100, 2),
            NewOrderItem(2, 10, 200, 3),
            NewOrderItem(3, 20, 300, 4));
        await db.SaveChangesAsync();

        var controller = new OrderItemsController(db);

        var result = await controller.GetItems(10);

        var ok = Assert.IsType<OkObjectResult>(result);
        var items = Assert.IsType<List<OrderItemResponse>>(ok.Value);
        Assert.Equal(2, items.Count);
        Assert.Equal(new[] { 100, 200 }, items.Select(x => x.ItemId));
    }

    // Controleert of paginering bij orderregels werkt.
    [Fact]
    public async Task GetItems_ReturnsRequestedPage()
    {
        await using var db = CreateDatabase();
        db.OrderItems.AddRange(
            NewOrderItem(1, 10, 100, 2),
            NewOrderItem(2, 10, 200, 3),
            NewOrderItem(3, 10, 300, 4));
        await db.SaveChangesAsync();

        var controller = new OrderItemsController(db);

        var result = await controller.GetItems(10, page: 2, size: 1);

        var ok = Assert.IsType<OkObjectResult>(result);
        var items = Assert.IsType<List<OrderItemResponse>>(ok.Value);
        Assert.Single(items);
        Assert.Equal(200, items[0].ItemId);
    }

    // Controleert of orderregels aflopend op hoeveelheid worden gesorteerd.
    [Fact]
    public async Task GetItems_SortsAmountDescending()
    {
        await using var db = CreateDatabase();
        db.OrderItems.AddRange(
            NewOrderItem(1, 10, 100, 2),
            NewOrderItem(2, 10, 200, 5),
            NewOrderItem(3, 10, 300, 3));
        await db.SaveChangesAsync();

        var controller = new OrderItemsController(db);

        var result = await controller.GetItems(10, sort: "desc", sortBy: "amount");

        var ok = Assert.IsType<OkObjectResult>(result);
        var items = Assert.IsType<List<OrderItemResponse>>(ok.Value);
        Assert.Equal(new[] { 200, 300, 100 }, items.Select(x => x.ItemId));
    }

    // Controleert of orderregels oplopend op item-ID worden gesorteerd.
    [Fact]
    public async Task GetItems_SortsItemIdAscending()
    {
        await using var db = CreateDatabase();
        db.OrderItems.AddRange(
            NewOrderItem(1, 10, 300, 2),
            NewOrderItem(2, 10, 100, 3),
            NewOrderItem(3, 10, 200, 4));
        await db.SaveChangesAsync();

        var controller = new OrderItemsController(db);

        var result = await controller.GetItems(10, sortBy: "itemId");

        var ok = Assert.IsType<OkObjectResult>(result);
        var items = Assert.IsType<List<OrderItemResponse>>(ok.Value);
        Assert.Equal(new[] { 100, 200, 300 }, items.Select(x => x.ItemId));
    }

    // Controleert dat een onbekende order een lege lijst oplevert.
    [Fact]
    public async Task GetItems_UnknownOrder_ReturnsEmptyList()
    {
        await using var db = CreateDatabase();
        var controller = new OrderItemsController(db);

        var result = await controller.GetItems(999);

        var ok = Assert.IsType<OkObjectResult>(result);
        var items = Assert.IsType<List<OrderItemResponse>>(ok.Value);
        Assert.Empty(items);
    }

    // Controleert dat ongeldige paginering bij orderregels een 400 geeft.
    [Theory]
    [InlineData(0, 20)]
    [InlineData(1, 101)]
    public async Task GetItems_InvalidPagination_ReturnsBadRequest(int page, int size)
    {
        await using var db = CreateDatabase();
        var controller = new OrderItemsController(db);

        var result = await controller.GetItems(10, page: page, size: size);

        Assert.IsType<BadRequestObjectResult>(result);
    }

    // Controleert dat een ongeldige sorteerrichting bij orderregels een 400 geeft.
    [Fact]
    public async Task GetItems_InvalidSortDirection_ReturnsBadRequest()
    {
        await using var db = CreateDatabase();
        var controller = new OrderItemsController(db);

        var result = await controller.GetItems(10, sort: "random");

        Assert.IsType<BadRequestObjectResult>(result);
    }

    // Controleert dat een niet-toegestaan sorteerveld bij orderregels een 400 geeft.
    [Fact]
    public async Task GetItems_InvalidSortBy_ReturnsBadRequest()
    {
        await using var db = CreateDatabase();
        var controller = new OrderItemsController(db);

        var result = await controller.GetItems(10, sortBy: "unknown");

        Assert.IsType<BadRequestObjectResult>(result);
    }
}
