using CargoHub.Api.Data;
using CargoHub.Api.Domain;
using CargoHub.Api.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace CargoHub.Api.Controllers;

// Base route for location endpoints, matching /api/v1/locations
[ApiController]
[Route("api/v1/locations")]
public class LocationsController : ControllerBase
{
    private readonly CargoHubDbContext _context;

    // Database context is injected via dependency injection
    public LocationsController(CargoHubDbContext context)
    {
        _context = context;
    }

    // GET /api/v1/locations - Retrieve locations with pagination, filtering and sorting
    [HttpGet]
    public async Task<ActionResult<IEnumerable<Location>>> GetLocations(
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
            "id", "warehouseId", "code", "name", "createdAt", "updatedAt"
        };

        if (!allowedSortFields.Contains(sortBy, StringComparer.OrdinalIgnoreCase))
        {
            return BadRequest("Invalid sort field. Allowed fields are: id, warehouseId, code, name, createdAt, updatedAt.");
        }

        var query = _context.Locations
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

            "warehouseid" => descending
                ? query.OrderByDescending(x => x.WarehouseId).ThenBy(x => x.Id)
                : query.OrderBy(x => x.WarehouseId).ThenBy(x => x.Id),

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

    // GET /api/v1/locations/{id} - Retrieve a single location by ID
    [HttpGet("{id:int}")]
    public async Task<ActionResult<Location>> GetLocation(int id)
    {
        var location = await _context.Locations.FindAsync(id);
        if (location == null)
        {
            return NotFound();
        }

        return Ok(location);
    }

    // POST /api/v1/locations - Create a new location
    [HttpPost]
    public async Task<ActionResult<Location>> AddLocation([FromBody] Location location)
    {
        // Set creation and modification timestamps
        location.CreatedAt = DateTimeOffset.UtcNow;
        location.UpdatedAt = DateTimeOffset.UtcNow;

        _context.Locations.Add(location);
        await _context.SaveChangesAsync();

        // Return HTTP 201 Created to match Python route behavior
        return StatusCode(201, location);
    }

    // PUT /api/v1/locations/{id} - Update an existing location by ID
    [HttpPut("{id:int}")]
    public async Task<IActionResult> UpdateLocation(int id, [FromBody] Location updatedLocation)
    {
        var existingLocation = await _context.Locations.FindAsync(id);
        if (existingLocation == null)
        {
            return NotFound();
        }

        // Apply updated field values
        existingLocation.WarehouseId = updatedLocation.WarehouseId;
        existingLocation.Code = updatedLocation.Code;
        existingLocation.Name = updatedLocation.Name;
        existingLocation.UpdatedAt = DateTimeOffset.UtcNow;

        await _context.SaveChangesAsync();

        return Ok(existingLocation);
    }

    // DELETE /api/v1/locations/{id} - Remove a location by ID
    [HttpDelete("{id:int}")]
    public async Task<IActionResult> DeleteLocation(int id)
    {
        var location = await _context.Locations.FindAsync(id);
        if (location == null)
        {
            return NotFound();
        }

        _context.Locations.Remove(location);
        await _context.SaveChangesAsync();

        return Ok();
    }
}