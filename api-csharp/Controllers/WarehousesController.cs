using CargoHub.Api.Data;
using CargoHub.Api.Domain;
using CargoHub.Api.Security;
using CargoHub.Api.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using System.Security.Claims;

namespace CargoHub.Api.Controllers;

public sealed class UpdateBlockageSettingsRequest
{
    public int OrderBlockageThresholdMinutes { get; set; }
    public int ShipmentBlockageThresholdMinutes { get; set; }
    public int TransferBlockageThresholdMinutes { get; set; }
}

// Base route for warehouse endpoints
[ApiController]
[Route("api/v1/warehouses")]
public class WarehousesController : ControllerBase
{
    private readonly CargoHubDbContext _context;

    public WarehousesController(CargoHubDbContext context)
    {
        _context = context;
    }

    // GET /api/v1/warehouses - Retrieve warehouses with pagination, filtering and sorting
    [HttpGet]
    public async Task<ActionResult<IEnumerable<Warehouse>>> GetWarehouses(
        [FromQuery] int page = 1,
        [FromQuery] int size = 20,
        [FromQuery] DateOnly? from = null,
        [FromQuery] DateOnly? to = null,
        [FromQuery] string sort = "asc",
        [FromQuery] string sortBy = "id",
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
            "id", "code", "name", "city", "country", "createdAt", "updatedAt"
        };

        if (!allowedSortFields.Contains(sortBy, StringComparer.OrdinalIgnoreCase))
        {
            return BadRequest("Invalid sort field. Allowed fields are: id, code, name, city, country, createdAt, updatedAt.");
        }

        var query = _context.Warehouses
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
            "id" => descending
                ? query.OrderByDescending(x => x.Id)
                : query.OrderBy(x => x.Id),

            "code" => descending
                ? query.OrderByDescending(x => x.Code).ThenBy(x => x.Id)
                : query.OrderBy(x => x.Code).ThenBy(x => x.Id),

            "name" => descending
                ? query.OrderByDescending(x => x.Name).ThenBy(x => x.Id)
                : query.OrderBy(x => x.Name).ThenBy(x => x.Id),

            "city" => descending
                ? query.OrderByDescending(x => x.City).ThenBy(x => x.Id)
                : query.OrderBy(x => x.City).ThenBy(x => x.Id),

            "country" => descending
                ? query.OrderByDescending(x => x.Country).ThenBy(x => x.Id)
                : query.OrderBy(x => x.Country).ThenBy(x => x.Id),

            "createdat" => descending
                ? query.OrderByDescending(x => x.CreatedAt).ThenBy(x => x.Id)
                : query.OrderBy(x => x.CreatedAt).ThenBy(x => x.Id),

            "updatedat" => descending
                ? query.OrderByDescending(x => x.UpdatedAt).ThenBy(x => x.Id)
                : query.OrderBy(x => x.UpdatedAt).ThenBy(x => x.Id),

            _ => query.OrderBy(x => x.Id)
        };

        var warehouses = await query
            .Skip(ListQueryOptions.GetOffset(page, size))
            .Take(size)
            .ToListAsync(ct);

        return Ok(warehouses);
    }

    // GET /api/v1/warehouses/{id}
    [HttpGet("{id:int}")]
    public async Task<ActionResult<Warehouse>> GetWarehouse(int id)
    {
        var warehouse = await _context.Warehouses.FindAsync(id);

        if (warehouse == null)
        {
            return NotFound();
        }

        return Ok(warehouse);
    }

        // GET /api/v1/warehouses/{id}/locations
    [HttpGet("{id:int}/locations")]
    public async Task<ActionResult<IEnumerable<Location>>> GetLocationsInWarehouse(
        int id,
        [FromQuery] int page = 1,
        [FromQuery] int size = 20,
        [FromQuery] string sort = "asc",
        [FromQuery] string sortBy = "id",
        CancellationToken ct = default)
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

        var allowedSortFields = new[]
        {
            "id", "code", "name", "createdAt", "updatedAt"
        };

        if (!allowedSortFields.Contains(sortBy, StringComparer.OrdinalIgnoreCase))
        {
            return BadRequest("Invalid sort field. Allowed fields are: id, code, name, createdAt, updatedAt.");
        }

        var warehouseExists = await _context.Warehouses
            .AnyAsync(w => w.Id == id, ct);

        if (!warehouseExists)
        {
            return NotFound();
        }

        var query = _context.Locations
            .Where(l => l.WarehouseId == id)
            .AsNoTracking()
            .AsQueryable();

        var descending = ListQueryOptions.IsDescending(sort);

        query = sortBy.ToLowerInvariant() switch
        {
            "id" => descending
                ? query.OrderByDescending(x => x.Id)
                : query.OrderBy(x => x.Id),

            "code" => descending
                ? query.OrderByDescending(x => x.Code).ThenBy(x => x.Id)
                : query.OrderBy(x => x.Code).ThenBy(x => x.Id),

            "name" => descending
                ? query.OrderByDescending(x => x.Name).ThenBy(x => x.Id)
                : query.OrderBy(x => x.Name).ThenBy(x => x.Id),

            "createdat" => descending
                ? query.OrderByDescending(x => x.CreatedAt).ThenBy(x => x.Id)
                : query.OrderBy(x => x.CreatedAt).ThenBy(x => x.Id),

            "updatedat" => descending
                ? query.OrderByDescending(x => x.UpdatedAt).ThenBy(x => x.Id)
                : query.OrderBy(x => x.UpdatedAt).ThenBy(x => x.Id),

            _ => query.OrderBy(x => x.Id)
        };

        var locations = await query
            .Skip(ListQueryOptions.GetOffset(page, size))
            .Take(size)
            .ToListAsync(ct);

        return Ok(locations);
    }

    // POST /api/v1/warehouses
    [HttpPost]
    public async Task<ActionResult<Warehouse>> AddWarehouse(
        [FromBody] Warehouse warehouse)
    {
        if (warehouse.BlockageCheckIntervalMinutes < 1)
        {
            return BadRequest(
                "BlockageCheckIntervalMinutes must be at least 1.");
        }

        if (warehouse.OrderBlockageThresholdMinutes < 1 ||
            warehouse.ShipmentBlockageThresholdMinutes < 1 ||
            warehouse.TransferBlockageThresholdMinutes < 1)
        {
            return BadRequest(
                "All blockage thresholds must be at least 1 minute.");
        }

        warehouse.CreatedAt = DateTimeOffset.UtcNow;
        warehouse.UpdatedAt = DateTimeOffset.UtcNow;

        _context.Warehouses.Add(warehouse);
        await _context.SaveChangesAsync();

        return StatusCode(201, warehouse);
    }

    // PUT /api/v1/warehouses/{id}
    [HttpPut("{id:int}")]
    public async Task<IActionResult> UpdateWarehouse(
        int id,
        [FromBody] Warehouse updatedWarehouse)
    {
        var existingWarehouse = await _context.Warehouses.FindAsync(id);

        if (existingWarehouse == null)
        {
            return NotFound();
        }

        if (updatedWarehouse.BlockageCheckIntervalMinutes < 1)
        {
            return BadRequest(
                "BlockageCheckIntervalMinutes must be at least 1.");
        }

        existingWarehouse.Code = updatedWarehouse.Code;
        existingWarehouse.Name = updatedWarehouse.Name;
        existingWarehouse.Address = updatedWarehouse.Address;
        existingWarehouse.City = updatedWarehouse.City;
        existingWarehouse.ZipCode = updatedWarehouse.ZipCode;
        existingWarehouse.Province = updatedWarehouse.Province;
        existingWarehouse.Country = updatedWarehouse.Country;
        existingWarehouse.ContactName = updatedWarehouse.ContactName;
        existingWarehouse.ContactPhone = updatedWarehouse.ContactPhone;
        existingWarehouse.ContactEmail = updatedWarehouse.ContactEmail;
        existingWarehouse.UpdatedAt = DateTimeOffset.UtcNow;
        existingWarehouse.BlockageCheckIntervalMinutes =
            updatedWarehouse.BlockageCheckIntervalMinutes;

        await _context.SaveChangesAsync();

        return Ok(existingWarehouse);
    }

    // PUT /api/v1/warehouses/{id}/blockage-settings
    // Alleen root mag de blokkadedrempels aanpassen.
    [HttpPut("{id:int}/blockage-settings")]
    public async Task<IActionResult> UpdateBlockageSettings(
        int id,
        [FromBody] UpdateBlockageSettingsRequest settings)
    {
        var role = User.FindFirstValue(ClaimTypes.Role);

        if (role != AccessRules.Root)
        {
            return Forbid();
        }

        if (settings.OrderBlockageThresholdMinutes < 1 ||
            settings.ShipmentBlockageThresholdMinutes < 1 ||
            settings.TransferBlockageThresholdMinutes < 1)
        {
            return BadRequest(
                "All blockage thresholds must be at least 1 minute.");
        }

        var warehouse = await _context.Warehouses.FindAsync(id);

        if (warehouse == null)
        {
            return NotFound();
        }

        warehouse.OrderBlockageThresholdMinutes =
            settings.OrderBlockageThresholdMinutes;

        warehouse.ShipmentBlockageThresholdMinutes =
            settings.ShipmentBlockageThresholdMinutes;

        warehouse.TransferBlockageThresholdMinutes =
            settings.TransferBlockageThresholdMinutes;

        warehouse.UpdatedAt = DateTimeOffset.UtcNow;

        await _context.SaveChangesAsync();

        return Ok(warehouse);
    }

    // DELETE /api/v1/warehouses/{id}
    [HttpDelete("{id:int}")]
    public async Task<IActionResult> DeleteWarehouse(int id)
    {
        var warehouse = await _context.Warehouses.FindAsync(id);

        if (warehouse == null)
        {
            return NotFound();
        }

        _context.Warehouses.Remove(warehouse);
        await _context.SaveChangesAsync();

        return Ok();
    }
}
