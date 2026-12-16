
using System.Security.Claims;
using CargoHub.Api.Contracts;
using CargoHub.Api.Controllers;
using CargoHub.Api.Data;
using CargoHub.Api.Domain;
using CargoHub.Api.Services;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace CargoHub.Api.Tests;

public class AccountsControllerTests
{
    // Creates a separate in-memory database for each test.
    private static CargoHubDbContext CreateDatabase()
    {
        var options = new DbContextOptionsBuilder<CargoHubDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;

        return new CargoHubDbContext(options);
    }

    // Creates an account with test values and a specific creation date.
    private static Account NewAccount(
        int id,
        string name,
        string email,
        string role,
        DateTimeOffset createdAt)
    {
        return new Account
        {
            Id = id,
            Name = name,
            Email = email,
            Role = role,
            IsActive = true,
            CreatedAt = createdAt
        };
    }

    // Creates the controller with the role of the requesting user.
    private static AccountsController CreateController(
        CargoHubDbContext db,
        string role)
    {
        var controller = new AccountsController(
            db,
            new AccountManagementService(db));

        controller.ControllerContext = new ControllerContext
        {
            HttpContext = new DefaultHttpContext
            {
                User = new ClaimsPrincipal(
                    new ClaimsIdentity(
                    [
                        new Claim(ClaimTypes.Role, role)
                    ],
                    "TestAuthentication"))
            }
        };

        return controller;
    }

    // Adds test accounts for both managed roles.
    private static async Task SeedAccounts(CargoHubDbContext db)
    {
        db.Accounts.AddRange(
            NewAccount(1, "Admin Alpha", "alpha@example.com", "admin",
                new DateTimeOffset(2025, 1, 1, 12, 0, 0, TimeSpan.Zero)),
            NewAccount(2, "Admin Bravo", "bravo@example.com", "admin",
                new DateTimeOffset(2025, 1, 2, 12, 0, 0, TimeSpan.Zero)),
            NewAccount(3, "User Charlie", "charlie@example.com", "user",
                new DateTimeOffset(2025, 1, 3, 12, 0, 0, TimeSpan.Zero)),
            NewAccount(4, "User Delta", "delta@example.com", "user",
                new DateTimeOffset(2025, 1, 4, 12, 0, 0, TimeSpan.Zero)),
            NewAccount(5, "Root Account", "root@example.com", "root",
                new DateTimeOffset(2025, 1, 5, 12, 0, 0, TimeSpan.Zero))
        );

        await db.SaveChangesAsync();
    }

    // Tests whether a root account only sees admin accounts.
    [Fact]
    public async Task List_RootRole_ReturnsOnlyAdminAccounts()
    {
        await using var db = CreateDatabase();
        await SeedAccounts(db);

        var controller = CreateController(db, "root");

        var action = await controller.List();

        var result = Assert.IsType<OkObjectResult>(action.Result);
        var accounts = Assert.IsAssignableFrom<IEnumerable<AccountResponse>>(
            result.Value);

        Assert.Equal(2, accounts.Count());
        Assert.All(accounts, account => Assert.Equal("admin", account.Role));
    }

    // Tests whether an admin account only sees user accounts.
    [Fact]
    public async Task List_AdminRole_ReturnsOnlyUserAccounts()
    {
        await using var db = CreateDatabase();
        await SeedAccounts(db);

        var controller = CreateController(db, "admin");

        var action = await controller.List();

        var result = Assert.IsType<OkObjectResult>(action.Result);
        var accounts = Assert.IsAssignableFrom<IEnumerable<AccountResponse>>(
            result.Value);

        Assert.Equal(2, accounts.Count());
        Assert.All(accounts, account => Assert.Equal("user", account.Role));
    }

    // Tests whether a user without management permissions sees no accounts.
    [Fact]
    public async Task List_UserRole_ReturnsEmptyList()
    {
        await using var db = CreateDatabase();
        await SeedAccounts(db);

        var controller = CreateController(db, "user");

        var action = await controller.List();

        var result = Assert.IsType<OkObjectResult>(action.Result);
        var accounts = Assert.IsAssignableFrom<IEnumerable<AccountResponse>>(
            result.Value);

        Assert.Empty(accounts);
    }

    // Tests whether pagination returns only the requested page.
    [Fact]
    public async Task List_ReturnsRequestedPage()
    {
        await using var db = CreateDatabase();
        await SeedAccounts(db);

        var controller = CreateController(db, "root");

        var action = await controller.List(page: 2, size: 1);

        var result = Assert.IsType<OkObjectResult>(action.Result);
        var accounts = Assert.IsAssignableFrom<IEnumerable<AccountResponse>>(
            result.Value);

        var account = Assert.Single(accounts);
        Assert.Equal(2, account.Id);
    }

    // Tests whether the date filter includes both boundary dates.
    [Fact]
    public async Task List_DateFilter_ReturnsAccountsWithinRange()
    {
        await using var db = CreateDatabase();
        await SeedAccounts(db);

        var controller = CreateController(db, "root");

        var action = await controller.List(
            from: new DateOnly(2025, 1, 1),
            to: new DateOnly(2025, 1, 2));

        var result = Assert.IsType<OkObjectResult>(action.Result);
        var accounts = Assert.IsAssignableFrom<IEnumerable<AccountResponse>>(
            result.Value);

        Assert.Equal(2, accounts.Count());
        Assert.Contains(accounts, account => account.Id == 1);
        Assert.Contains(accounts, account => account.Id == 2);
    }

    // Tests whether date filtering, sorting and pagination work together.
    [Fact]
    public async Task List_CombinesDateFilterSortingAndPagination()
    {
        await using var db = CreateDatabase();
        await SeedAccounts(db);

        var controller = CreateController(db, "root");

        var action = await controller.List(
            page: 2,
            size: 1,
            from: new DateOnly(2025, 1, 1),
            to: new DateOnly(2025, 1, 2),
            sort: "desc",
            sortBy: "name");

        var result = Assert.IsType<OkObjectResult>(action.Result);
        var accounts = Assert.IsAssignableFrom<IEnumerable<AccountResponse>>(
            result.Value);

        var account = Assert.Single(accounts);
        Assert.Equal("Admin Alpha", account.Name);
    }

    // Tests whether sorting by name in ascending order works.
    [Fact]
    public async Task List_SortsByNameAscending()
    {
        await using var db = CreateDatabase();
        await SeedAccounts(db);

        var controller = CreateController(db, "root");

        var action = await controller.List(
            sort: "asc",
            sortBy: "name");

        var result = Assert.IsType<OkObjectResult>(action.Result);
        var accounts = Assert.IsAssignableFrom<IEnumerable<AccountResponse>>(
            result.Value).ToList();

        Assert.Equal(
            new[] { "Admin Alpha", "Admin Bravo" },
            accounts.Select(account => account.Name));
    }

    // Tests whether sorting by name in descending order works.
    [Fact]
    public async Task List_SortsByNameDescending()
    {
        await using var db = CreateDatabase();
        await SeedAccounts(db);

        var controller = CreateController(db, "root");

        var action = await controller.List(
            sort: "desc",
            sortBy: "name");

        var result = Assert.IsType<OkObjectResult>(action.Result);
        var accounts = Assert.IsAssignableFrom<IEnumerable<AccountResponse>>(
            result.Value).ToList();

        Assert.Equal(
            new[] { "Admin Bravo", "Admin Alpha" },
            accounts.Select(account => account.Name));
    }

    // Tests whether an invalid page number returns HTTP 400.
    [Fact]
    public async Task List_InvalidPage_ReturnsBadRequest()
    {
        await using var db = CreateDatabase();
        var controller = CreateController(db, "root");

        var action = await controller.List(page: 0);

        Assert.IsType<BadRequestObjectResult>(action.Result);
    }

    // Tests whether an invalid page size returns HTTP 400.
    [Fact]
    public async Task List_InvalidSize_ReturnsBadRequest()
    {
        await using var db = CreateDatabase();
        var controller = CreateController(db, "root");

        var action = await controller.List(size: 101);

        Assert.IsType<BadRequestObjectResult>(action.Result);
    }

    // Tests whether an invalid date range returns HTTP 400.
    [Fact]
    public async Task List_InvalidDateRange_ReturnsBadRequest()
    {
        await using var db = CreateDatabase();
        var controller = CreateController(db, "root");

        var action = await controller.List(
            from: new DateOnly(2025, 2, 1),
            to: new DateOnly(2025, 1, 1));

        Assert.IsType<BadRequestObjectResult>(action.Result);
    }

    // Tests whether an unsupported sort direction returns HTTP 400.
    [Fact]
    public async Task List_InvalidSortDirection_ReturnsBadRequest()
    {
        await using var db = CreateDatabase();
        var controller = CreateController(db, "root");

        var action = await controller.List(sort: "sideways");

        Assert.IsType<BadRequestObjectResult>(action.Result);
    }

    // Tests whether an unsupported sort field returns HTTP 400.
    [Fact]
    public async Task List_InvalidSortField_ReturnsBadRequest()
    {
        await using var db = CreateDatabase();
        var controller = CreateController(db, "root");

        var action = await controller.List(sortBy: "password");

        Assert.IsType<BadRequestObjectResult>(action.Result);
    }
}
