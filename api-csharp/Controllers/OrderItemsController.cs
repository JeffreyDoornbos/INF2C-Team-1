using CargoHub.Api.Data;
using CargoHub.Api.Services;
using Microsoft.AspNetCore.Mvc;

namespace CargoHub.Api.Controllers;

// Endpoints for order lines
[ApiController]
[Route("api/v1/orders/{id:int}/items")]
public sealed class OrderItemsController(CargoHubDbContext context) : ControllerBase
{
    private readonly OrderService service = new(context);

    /// <summary>
    /// Gets a paginated list of items for an order with optional sorting.
    /// </summary>
    [HttpGet]
    public async Task<IActionResult> GetItems(
        int id,
        [FromQuery] int page = ListQueryOptions.DefaultPage,
        [FromQuery] int size = ListQueryOptions.DefaultSize,
        [FromQuery] string sort = "asc",
        [FromQuery] string sortBy = "id",
        CancellationToken ct = default)
    {
        var validationError = ListQueryOptions.Validate(page, size);
        if (validationError is not null)
            return BadRequest(new { message = validationError });

        if (!ListQueryOptions.IsValidSortDirection(sort))
            return BadRequest(new { message = "The sort parameter must be 'asc' or 'desc'." });

        if (!IsValidSortBy(sortBy))
            return BadRequest(new { message = "Invalid sortBy parameter." });

        return Ok(await service.GetItemsAsync(id, ct, page, size, sort, sortBy));
    }

    private static bool IsValidSortBy(string? sortBy) =>
        sortBy?.ToLowerInvariant() is "id" or "itemid" or "amount" or "unitprice";

    [HttpPut]
    public async Task<IActionResult> ReplaceItems(
        int id,
        [FromBody] List<OrderItemWriteRequest> items,
        CancellationToken ct)
    {
        await service.ReplaceItemsAsync(id, items, ct);
        return Ok();
    }
}
