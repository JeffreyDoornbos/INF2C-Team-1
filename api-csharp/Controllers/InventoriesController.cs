using CargoHub.Api.Data;
using CargoHub.Api.Domain;
using CargoHub.Api.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace CargoHub.Api.Controllers;

// Base route for inventory endpoints, matching /api/v1/inventories
[ApiController]
[Route("api/v1/inventories")]
public class InventoriesController : ControllerBase
{
    private readonly CargoHubDbContext _context;

    // Database context is provided via dependency injection
    public InventoriesController(CargoHubDbContext context)
    {
        _context = context;
    }

    // GET /api/v1/inventories - Retrieve inventory rows with pagination, filtering and sorting
    [HttpGet]
    public async Task<ActionResult<IEnumerable<Inventory>>> GetInventories(
        [FromQuery] int page = 1,
        [FromQuery] int size = 20,
        [FromQuery] DateOnly? from = null,
        [FromQuery] DateOnly? to = null,
        [FromQuery] string sort = "asc",
        [FromQuery] string sortBy = "itemId",
        CancellationToken ct = default)
    {
        var validationError = ListQueryOptions.Validate(page, size, from, to);
        if (validationError is not null)
        {
            return BadRequest(validationError);
        }

        if (!ListQueryOptions.IsValidSortDirection(sort))
        {
            return BadRequest("Sort must be either 'asc' or 'desc'.");
        }

        var allowedSortFields = new[]
        {
            "itemId", "locationId", "createdAt", "updatedAt"
        };

        if (!allowedSortFields.Contains(sortBy, StringComparer.OrdinalIgnoreCase))
        {
            return BadRequest("Invalid sort field. Allowed fields are: itemId, locationId, createdAt, updatedAt.");
        }

        var query = _context.Inventories
            .AsNoTracking()
            .AsQueryable();

        if (from.HasValue)
        {
            var fromDate = ListQueryOptions.StartOfUtcDay(from.Value);
            query = query.Where(x => x.UpdatedAt >= fromDate);
        }

        if (to.HasValue)
        {
            var toDateExclusive = ListQueryOptions.StartOfNextUtcDay(to.Value);
            query = query.Where(x => x.UpdatedAt < toDateExclusive);
        }

        var descending = ListQueryOptions.IsDescending(sort);

        query = sortBy.ToLowerInvariant() switch
        {
            "itemid" => descending
                ? query.OrderByDescending(x => x.ItemId).ThenBy(x => x.LocationId)
                : query.OrderBy(x => x.ItemId).ThenBy(x => x.LocationId),

            "locationid" => descending
                ? query.OrderByDescending(x => x.LocationId).ThenBy(x => x.ItemId)
                : query.OrderBy(x => x.LocationId).ThenBy(x => x.ItemId),

            "createdat" => descending
                ? query.OrderByDescending(x => x.CreatedAt)
                    .ThenBy(x => x.ItemId).ThenBy(x => x.LocationId)
                : query.OrderBy(x => x.CreatedAt)
                    .ThenBy(x => x.ItemId).ThenBy(x => x.LocationId),

            "updatedat" => descending
                ? query.OrderByDescending(x => x.UpdatedAt)
                    .ThenBy(x => x.ItemId).ThenBy(x => x.LocationId)
                : query.OrderBy(x => x.UpdatedAt)
                    .ThenBy(x => x.ItemId).ThenBy(x => x.LocationId),

            _ => query.OrderBy(x => x.ItemId).ThenBy(x => x.LocationId)
        };

        var inventories = await query
            .Skip(ListQueryOptions.GetOffset(page, size))
            .Take(size)
            .ToListAsync(ct);

        return Ok(inventories);
    }

    // GET /api/v1/inventories/{id} - Single ID lookup returns 404 matching Python legacy behavior
    [HttpGet("{id:int}")]
    public IActionResult GetInventoryById(int id)
    {
        // Inventory rows use a composite key (item_id, location_id); single surrogate id is not valid
        return NotFound();
    }

    // GET /api/v1/inventories/{itemId:int}/{locationId:int} - Retrieve specific inventory by composite key
    [HttpGet("{itemId:int}/{locationId:int}")]
    public async Task<ActionResult<Inventory>> GetInventory(int itemId, int locationId)
    {
        var inventory = await _context.Inventories.FindAsync(itemId, locationId);
        if (inventory == null)
        {
            return NotFound();
        }

        return Ok(inventory);
    }

    // POST /api/v1/inventories - Upsert inventory row based on composite key (item_id, location_id)
    [HttpPost]
    public async Task<ActionResult<Inventory>> AddInventory([FromBody] Inventory inventory)
    {
        var existing = await _context.Inventories.FindAsync(inventory.ItemId, inventory.LocationId);

        if (existing != null)
        {
            // Update existing stock quantities
            existing.QuantityOnHand = inventory.QuantityOnHand;
            existing.QuantityExpected = inventory.QuantityExpected;
            existing.QuantityOrdered = inventory.QuantityOrdered;
            existing.QuantityAllocated = inventory.QuantityAllocated;
            existing.UpdatedAt = DateTimeOffset.UtcNow;
        }
        else
        {
            // Populate timestamps and insert new inventory record
            inventory.CreatedAt = DateTimeOffset.UtcNow;
            inventory.UpdatedAt = DateTimeOffset.UtcNow;
            _context.Inventories.Add(inventory);
        }

        await _context.SaveChangesAsync();

        // Return HTTP 201 Created to match Python route behavior
        return StatusCode(201, existing ?? inventory);
    }

    // PUT /api/v1/inventories/{itemId:int}/{locationId:int} - Update inventory row by composite key
    [HttpPut("{itemId:int}/{locationId:int}")]
    public async Task<IActionResult> UpdateInventory(int itemId, int locationId, [FromBody] Inventory updatedInventory)
    {
        var existing = await _context.Inventories.FindAsync(itemId, locationId);
        if (existing == null)
        {
            return NotFound();
        }

        // Apply updated quantity values
        existing.QuantityOnHand = updatedInventory.QuantityOnHand;
        existing.QuantityExpected = updatedInventory.QuantityExpected;
        existing.QuantityOrdered = updatedInventory.QuantityOrdered;
        existing.QuantityAllocated = updatedInventory.QuantityAllocated;
        existing.UpdatedAt = DateTimeOffset.UtcNow;

        await _context.SaveChangesAsync();

        return Ok(existing);
    }

    // DELETE /api/v1/inventories/{itemId:int}/{locationId:int} - Remove inventory row by composite key
    [HttpDelete("{itemId:int}/{locationId:int}")]
    public async Task<IActionResult> DeleteInventory(int itemId, int locationId)
    {
        var inventory = await _context.Inventories.FindAsync(itemId, locationId);
        if (inventory == null)
        {
            return NotFound();
        }

        _context.Inventories.Remove(inventory);
        await _context.SaveChangesAsync();

        return Ok();
    }
}