using CargoHub.Api.Data;
using CargoHub.Api.Domain;
using CargoHub.Api.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace CargoHub.Api.Controllers;

[ApiController]
[Route("api/v1/item_groups")]
public class ItemGroupsController : ControllerBase
{
    private readonly CargoHubDbContext _context;

    public ItemGroupsController(CargoHubDbContext context)
    {
        _context = context;
    }

    
    /// <summary>
    /// Gets item groups with pagination, date filtering and sorting.
    /// </summary>
    [HttpGet]
    public async Task<ActionResult<IEnumerable<ItemGroup>>> GetItemGroups(
        int page = 1,
        int size = 20,
        DateOnly? from = null,
        DateOnly? to = null,
        string sort = "asc",
        string sortBy = "id",
        CancellationToken ct = default)
    {
        var validationError = ListQueryOptions.Validate(page, size, from, to);
        if (validationError is not null)
            return BadRequest(new { error = validationError });

        if (!ListQueryOptions.IsValidSortDirection(sort))
            return BadRequest(new { error = "The sort parameter must be 'asc' or 'desc'." });

        var query = _context.ItemGroups.AsNoTracking();

        if (from.HasValue)
        {
            var fromDate = ListQueryOptions.StartOfUtcDay(from.Value);
            query = query.Where(record => record.UpdatedAt >= fromDate);
        }

        if (to.HasValue)
        {
            var toDate = ListQueryOptions.StartOfNextUtcDay(to.Value);
            query = query.Where(record => record.UpdatedAt < toDate);
        }

        var descending = ListQueryOptions.IsDescending(sort);

        query = sortBy.ToLowerInvariant() switch
        {
            "id" => descending ? query.OrderByDescending(record => record.Id) : query.OrderBy(record => record.Id),
            "name" => descending ? query.OrderByDescending(record => record.Name).ThenBy(record => record.Id) : query.OrderBy(record => record.Name).ThenBy(record => record.Id),
            "description" => descending ? query.OrderByDescending(record => record.Description).ThenBy(record => record.Id) : query.OrderBy(record => record.Description).ThenBy(record => record.Id),
            "createdat" => descending ? query.OrderByDescending(record => record.CreatedAt).ThenBy(record => record.Id) : query.OrderBy(record => record.CreatedAt).ThenBy(record => record.Id),
            "updatedat" => descending ? query.OrderByDescending(record => record.UpdatedAt).ThenBy(record => record.Id) : query.OrderBy(record => record.UpdatedAt).ThenBy(record => record.Id),
            _ => null
        };

        if (query is null)
            return BadRequest(new { error = "The sortBy parameter is not supported." });

        var records = await query
            .Skip(ListQueryOptions.GetOffset(page, size))
            .Take(size)
            .ToListAsync(ct);

        return Ok(records);
    }

    [HttpGet("{id:int}")]
    public async Task<IActionResult> GetItemGroup(int id)
    {
        var record = await _context.ItemGroups
            .AsNoTracking()
            .SingleOrDefaultAsync(record => record.Id == id);

        // JsonResult preserves Python's 200 + null instead of MVC's automatic 204.
        return new JsonResult(record) { StatusCode = StatusCodes.Status200OK };
    }

    [HttpPost]
    public async Task<IActionResult> AddItemGroup([FromBody] ItemGroup record)
    {
        var now = DateTimeOffset.UtcNow;
        record.CreatedAt = now;
        record.UpdatedAt = now;

        _context.ItemGroups.Add(record);
        try
        {
            await _context.SaveChangesAsync();
        }
        catch (DbUpdateException exception) when (
            exception.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            return Problem(statusCode: StatusCodes.Status409Conflict,
                title: "A item group with this ID already exists.");
        }

        // The legacy POST response has no body.
        return StatusCode(StatusCodes.Status201Created);
    }

    [HttpPut("{id:int}")]
    public async Task<IActionResult> UpdateItemGroup(int id, [FromBody] ItemGroup updated)
    {
        var existing = await _context.ItemGroups.FindAsync(id);
        if (existing is null)
        {
            return Ok();
        }

        // The route identifies the record; preserve its ID and creation timestamp.
        existing.Name = updated.Name;
        existing.Description = updated.Description;
        existing.UpdatedAt = DateTimeOffset.UtcNow;
        await _context.SaveChangesAsync();

        return Ok();
    }

    [HttpDelete("{id:int}")]
    public async Task<IActionResult> DeleteItemGroup(int id)
    {
        var existing = await _context.ItemGroups.FindAsync(id);
        if (existing is null)
        {
            return Ok();
        }

        _context.ItemGroups.Remove(existing);
        try
        {
            await _context.SaveChangesAsync();
        }
        catch (DbUpdateException exception) when (
            exception.InnerException is PostgresException { SqlState: PostgresErrorCodes.ForeignKeyViolation })
        {
            return Problem(statusCode: StatusCodes.Status409Conflict,
                title: "This item group is still referenced by an item.");
        }

        return Ok();
    }
}
