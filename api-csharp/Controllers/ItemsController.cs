using CargoHub.Api.Data;
using CargoHub.Api.Domain;
using CargoHub.Api.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace CargoHub.Api.Controllers;

// Handles items endpoints, inventory calculations per item, and item filtering
[ApiController]
public class ItemsController : ControllerBase
{
    private readonly CargoHubDbContext _context;

    // Database context is provided via dependency injection
    public ItemsController(CargoHubDbContext context)
    {
        _context = context;
    }

    /// <summary>
    /// Haalt artikelen op met optionele filters, paginering en sortering.
    /// </summary>
    /// <param name="itemLineId">Filter op artikelregel-ID.</param>
    /// <param name="itemGroupId">Filter op artikelgroep-ID.</param>
    /// <param name="itemTypeId">Filter op artikeltype-ID.</param>
    /// <param name="supplierId">Filter op leverancier-ID.</param>
    /// <param name="page">Paginanummer, begint bij 1. Standaard: 1.</param>
    /// <param name="size">Aantal resultaten per pagina (1 t/m 100). Standaard: 20.</param>
    /// <param name="from">Optionele begindatum (YYYY-MM-DD), inclusief. Filtert op updated_at.</param>
    /// <param name="to">Optionele einddatum (YYYY-MM-DD), inclusief. Filtert op updated_at.</param>
    /// <param name="sort">Sorteerrichting: asc of desc. Standaard: asc.</param>
    /// <param name="sortBy">Sorteerveld: id, code, createdAt of updatedAt. Standaard: id.</param>
    [HttpGet("api/v1/items")]
    public async Task<ActionResult<IEnumerable<Item>>> GetItems(
        [FromQuery(Name = "item_line")] int? itemLineId,
        [FromQuery(Name = "item_group")] int? itemGroupId,
        [FromQuery(Name = "item_type")] int? itemTypeId,
        [FromQuery(Name = "supplier")] int? supplierId,
        [FromQuery] int page = 1,
        [FromQuery] int size = 20,
        [FromQuery] DateOnly? from = null,
        [FromQuery] DateOnly? to = null,
        [FromQuery] string sort = "asc",
        [FromQuery] string sortBy = "id")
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

        var allowedSortFields = new[] { "id", "code", "createdAt", "updatedAt" };

        if (!allowedSortFields.Contains(sortBy, StringComparer.OrdinalIgnoreCase))
        {
            return BadRequest("Invalid sort field. Allowed fields are: id, code, createdAt, updatedAt.");
        }

        var query = _context.Items.AsNoTracking().AsQueryable();

        if (from.HasValue)
        {
            var fromDate = ListQueryOptions.StartOfUtcDay(from.Value);
            query = query.Where(item => item.UpdatedAt >= fromDate);
        }

        if (to.HasValue)
        {
            var toDateExclusive = ListQueryOptions.StartOfNextUtcDay(to.Value);
            query = query.Where(item => item.UpdatedAt < toDateExclusive);
        }

        if (itemLineId.HasValue)
        {
            query = query.Where(item => item.ItemLineId == itemLineId.Value);
        }

        if (itemGroupId.HasValue)
        {
            query = query.Where(item => item.ItemGroupId == itemGroupId.Value);
        }

        if (itemTypeId.HasValue)
        {
            query = query.Where(item => item.ItemTypeId == itemTypeId.Value);
        }

        if (supplierId.HasValue)
        {
            query = query.Where(item => item.SupplierId == supplierId.Value);
        }

        var descending = ListQueryOptions.IsDescending(sort);

        query = sortBy.ToLowerInvariant() switch
        {
            "id" => descending
                ? query.OrderByDescending(item => item.Id)
                : query.OrderBy(item => item.Id),

            "code" => descending
                ? query.OrderByDescending(item => item.Code).ThenBy(item => item.Id)
                : query.OrderBy(item => item.Code).ThenBy(item => item.Id),

            "createdat" => descending
                ? query.OrderByDescending(item => item.CreatedAt).ThenBy(item => item.Id)
                : query.OrderBy(item => item.CreatedAt).ThenBy(item => item.Id),

            "updatedat" => descending
                ? query.OrderByDescending(item => item.UpdatedAt).ThenBy(item => item.Id)
                : query.OrderBy(item => item.UpdatedAt).ThenBy(item => item.Id),

            _ => query.OrderBy(item => item.Id)
        };

        var items = await query
            .Skip(ListQueryOptions.GetOffset(page, size))
            .Take(size)
            .ToListAsync();

        return Ok(items);
    }

    // GET /api/v1/items/{id} - Retrieve a single item by ID
    [HttpGet("api/v1/items/{id:int}")]
    public async Task<ActionResult<Item>> GetItem(int id)
    {
        var item = await _context.Items.FindAsync(id);

        if (item == null)
        {
            return NotFound();
        }

        return Ok(item);
    }

    // GET /api/v1/items/{id}/inventory - Retrieve paginated and sorted inventory rows for a specific item
    [HttpGet("api/v1/items/{id:int}/inventory")]
    public async Task<ActionResult<IEnumerable<Inventory>>> GetInventoriesForItem(
        int id,
        [FromQuery] int page = 1,
        [FromQuery] int size = 20,
        [FromQuery] string sort = "asc",
        [FromQuery] string sortBy = "id")
    {
        var validationError = ListQueryOptions.Validate(page, size);

        if (validationError is not null)
        {
            return BadRequest(validationError);
        }

        if (!ListQueryOptions.IsValidSortDirection(sort))
        {
            return BadRequest("Sort must be either 'asc' or 'desc'.");
        }

        var allowedSortFields = new[] { "id", "itemId", "locationId" };

        if (!allowedSortFields.Contains(sortBy, StringComparer.OrdinalIgnoreCase))
        {
            return BadRequest("Invalid sort field. Allowed fields are: id, itemId, locationId.");
        }

        var itemExists = await _context.Items.AnyAsync(i => i.Id == id);

        if (!itemExists)
        {
            return NotFound();
        }

        var query = _context.Inventories
            .Where(inv => inv.ItemId == id)
            .AsNoTracking();

        var descending = ListQueryOptions.IsDescending(sort);

        query = sortBy.ToLowerInvariant() switch
        {
            "id" => descending
                ? query.OrderByDescending(inv => inv.ItemId).ThenBy(inv => inv.LocationId)
                : query.OrderBy(inv => inv.ItemId).ThenBy(inv => inv.LocationId),

            "itemid" => descending
                ? query.OrderByDescending(inv => inv.ItemId).ThenBy(inv => inv.LocationId)
                : query.OrderBy(inv => inv.ItemId).ThenBy(inv => inv.LocationId),

            "locationid" => descending
                ? query.OrderByDescending(inv => inv.LocationId).ThenBy(inv => inv.ItemId)
                : query.OrderBy(inv => inv.LocationId).ThenBy(inv => inv.ItemId),

            _ => query.OrderBy(inv => inv.ItemId).ThenBy(inv => inv.LocationId)
        };

        var inventories = await query
            .Skip(ListQueryOptions.GetOffset(page, size))
            .Take(size)
            .ToListAsync();

        return Ok(inventories);
    }

    // GET /api/v1/items/{id}/inventory/totals - Calculate aggregated stock totals for an item
    [HttpGet("api/v1/items/{id:int}/inventory/totals")]
    public async Task<IActionResult> GetInventoryTotalsForItem(int id)
    {
        var itemExists = await _context.Items.AnyAsync(i => i.Id == id);

        if (!itemExists)
        {
            return NotFound();
        }

        var inventories = await _context.Inventories
            .Where(inv => inv.ItemId == id)
            .AsNoTracking()
            .ToListAsync();

        int totalExpected = 0;
        int totalOrdered = 0;
        int totalAllocated = 0;
        int totalAvailable = 0;

        foreach (var inv in inventories)
        {
            totalExpected += inv.QuantityExpected;
            totalOrdered += inv.QuantityOrdered;
            totalAllocated += inv.QuantityAllocated;
            totalAvailable += inv.QuantityOnHand - inv.QuantityAllocated;
        }

        return Ok(new
        {
            total_expected = totalExpected,
            total_ordered = totalOrdered,
            total_allocated = totalAllocated,
            total_available = totalAvailable
        });
    }

    // GET /api/v1/item_lines/{id}/items - Retrieve paginated and sorted item IDs for a given item line
    [HttpGet("api/v1/item_lines/{id:int}/items")]
    public async Task<ActionResult<IEnumerable<int>>> GetItemsForItemLine(
        int id,
        [FromQuery] int page = 1,
        [FromQuery] int size = 20,
        [FromQuery] string sort = "asc",
        [FromQuery] string sortBy = "id")
    {
        var validationError = ListQueryOptions.Validate(page, size);

        if (validationError is not null)
        {
            return BadRequest(validationError);
        }

        if (!ListQueryOptions.IsValidSortDirection(sort))
        {
            return BadRequest("Sort must be either 'asc' or 'desc'.");
        }

        if (!string.Equals(sortBy, "id", StringComparison.OrdinalIgnoreCase))
        {
            return BadRequest("Invalid sort field. Allowed field is: id.");
        }

        var query = _context.Items
            .Where(i => i.ItemLineId == id)
            .AsNoTracking();

        query = ListQueryOptions.IsDescending(sort)
            ? query.OrderByDescending(i => i.Id)
            : query.OrderBy(i => i.Id);

        var itemIds = await query
            .Select(i => i.Id)
            .Skip(ListQueryOptions.GetOffset(page, size))
            .Take(size)
            .ToListAsync();

        return Ok(itemIds);
    }

    // GET /api/v1/item_groups/{id}/items - Retrieve paginated and sorted item IDs for a given item group
    [HttpGet("api/v1/item_groups/{id:int}/items")]
    public async Task<ActionResult<IEnumerable<int>>> GetItemsItemGroup(
        int id,
        [FromQuery] int page = 1,
        [FromQuery] int size = 20,
        [FromQuery] string sort = "asc",
        [FromQuery] string sortBy = "id")
    {
        var validationError = ListQueryOptions.Validate(page, size);

        if (validationError is not null)
        {
            return BadRequest(validationError);
        }

        if (!ListQueryOptions.IsValidSortDirection(sort))
        {
            return BadRequest("Sort must be either 'asc' or 'desc'.");
        }

        if (!string.Equals(sortBy, "id", StringComparison.OrdinalIgnoreCase))
        {
            return BadRequest("Invalid sort field. Allowed field is: id.");
        }

        var query = _context.Items
            .Where(i => i.ItemGroupId == id)
            .AsNoTracking();

        query = ListQueryOptions.IsDescending(sort)
            ? query.OrderByDescending(i => i.Id)
            : query.OrderBy(i => i.Id);

        var itemIds = await query
            .Select(i => i.Id)
            .Skip(ListQueryOptions.GetOffset(page, size))
            .Take(size)
            .ToListAsync();

        return Ok(itemIds);
    }

    // GET /api/v1/item_types/{id}/items - Retrieve paginated and sorted item IDs for a given item type
    [HttpGet("api/v1/item_types/{id:int}/items")]
    public async Task<ActionResult<IEnumerable<int>>> GetItemsForItemType(
        int id,
        [FromQuery] int page = 1,
        [FromQuery] int size = 20,
        [FromQuery] string sort = "asc",
        [FromQuery] string sortBy = "id")
    {
        var validationError = ListQueryOptions.Validate(page, size);

        if (validationError is not null)
        {
            return BadRequest(validationError);
        }

        if (!ListQueryOptions.IsValidSortDirection(sort))
        {
            return BadRequest("Sort must be either 'asc' or 'desc'.");
        }

        if (!string.Equals(sortBy, "id", StringComparison.OrdinalIgnoreCase))
        {
            return BadRequest("Invalid sort field. Allowed field is: id.");
        }

        var query = _context.Items
            .Where(i => i.ItemTypeId == id)
            .AsNoTracking();

        query = ListQueryOptions.IsDescending(sort)
            ? query.OrderByDescending(i => i.Id)
            : query.OrderBy(i => i.Id);

        var itemIds = await query
            .Select(i => i.Id)
            .Skip(ListQueryOptions.GetOffset(page, size))
            .Take(size)
            .ToListAsync();

        return Ok(itemIds);
    }

    // GET /api/v1/suppliers/{id}/items - Retrieve paginated and sorted item objects for a given supplier
    [HttpGet("api/v1/suppliers/{id:int}/items")]
    public async Task<ActionResult<IEnumerable<Item>>> GetItemsForSupplier(
        int id,
        [FromQuery] int page = 1,
        [FromQuery] int size = 20,
        [FromQuery] string sort = "asc",
        [FromQuery] string sortBy = "id")
    {
        var validationError = ListQueryOptions.Validate(page, size);

        if (validationError is not null)
        {
            return BadRequest(validationError);
        }

        if (!ListQueryOptions.IsValidSortDirection(sort))
        {
            return BadRequest("Sort must be either 'asc' or 'desc'.");
        }

        var allowedSortFields = new[] { "id", "code", "createdAt", "updatedAt" };

        if (!allowedSortFields.Contains(sortBy, StringComparer.OrdinalIgnoreCase))
        {
            return BadRequest("Invalid sort field. Allowed fields are: id, code, createdAt, updatedAt.");
        }

        var query = _context.Items
            .Where(i => i.SupplierId == id)
            .AsNoTracking();

        var descending = ListQueryOptions.IsDescending(sort);

        query = sortBy.ToLowerInvariant() switch
        {
            "id" => descending
                ? query.OrderByDescending(i => i.Id)
                : query.OrderBy(i => i.Id),

            "code" => descending
                ? query.OrderByDescending(i => i.Code).ThenBy(i => i.Id)
                : query.OrderBy(i => i.Code).ThenBy(i => i.Id),

            "createdat" => descending
                ? query.OrderByDescending(i => i.CreatedAt).ThenBy(i => i.Id)
                : query.OrderBy(i => i.CreatedAt).ThenBy(i => i.Id),

            "updatedat" => descending
                ? query.OrderByDescending(i => i.UpdatedAt).ThenBy(i => i.Id)
                : query.OrderBy(i => i.UpdatedAt).ThenBy(i => i.Id),

            _ => query.OrderBy(i => i.Id)
        };

        var items = await query
            .Skip(ListQueryOptions.GetOffset(page, size))
            .Take(size)
            .ToListAsync();

        return Ok(items);
    }

    // POST /api/v1/items - Create a new item
    [HttpPost("api/v1/items")]
    public async Task<ActionResult<Item>> AddItem([FromBody] Item item)
    {
        item.CreatedAt = DateTimeOffset.UtcNow;
        item.UpdatedAt = DateTimeOffset.UtcNow;

        _context.Items.Add(item);
        await _context.SaveChangesAsync();

        return StatusCode(201, item);
    }

    // PUT /api/v1/items/{id} - Update an existing item by ID
    [HttpPut("api/v1/items/{id:int}")]
    public async Task<IActionResult> UpdateItem(int id, [FromBody] Item updatedItem)
    {
        var existingItem = await _context.Items.FindAsync(id);

        if (existingItem == null)
        {
            return NotFound();
        }

        existingItem.Code = updatedItem.Code;
        existingItem.Description = updatedItem.Description;
        existingItem.Barcode = updatedItem.Barcode;
        existingItem.ModelNumber = updatedItem.ModelNumber;
        existingItem.CommodityCode = updatedItem.CommodityCode;
        existingItem.UnitWeight = updatedItem.UnitWeight;
        existingItem.ItemLineId = updatedItem.ItemLineId;
        existingItem.ItemGroupId = updatedItem.ItemGroupId;
        existingItem.ItemTypeId = updatedItem.ItemTypeId;
        existingItem.MinPurchaseQty = updatedItem.MinPurchaseQty;
        existingItem.CaseSize = updatedItem.CaseSize;
        existingItem.PackagingType = updatedItem.PackagingType;
        existingItem.OrderMultiple = updatedItem.OrderMultiple;
        existingItem.SupplierId = updatedItem.SupplierId;
        existingItem.SupplierSku = updatedItem.SupplierSku;
        existingItem.UpdatedAt = DateTimeOffset.UtcNow;

        await _context.SaveChangesAsync();

        return Ok(existingItem);
    }

    // DELETE /api/v1/items/{id} - Remove an item by ID
    [HttpDelete("api/v1/items/{id:int}")]
    public async Task<IActionResult> DeleteItem(int id)
    {
        var item = await _context.Items.FindAsync(id);

        if (item == null)
        {
            return NotFound();
        }

        _context.Items.Remove(item);
        await _context.SaveChangesAsync();

        return Ok();
    }
}
