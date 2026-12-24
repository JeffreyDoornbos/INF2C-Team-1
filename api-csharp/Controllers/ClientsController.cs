using CargoHub.Api.Data;
using CargoHub.Api.Domain;
using CargoHub.Api.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace CargoHub.Api.Controllers;


[ApiController]
[Route("api/v1/clients")]
public sealed class ClientsController(CargoHubDbContext context) : ControllerBase
{
    
    // GET /api/v1/clients - Retrieve clients with pagination, filtering and sorting
    [HttpGet]
    public async Task<IActionResult> GetClients(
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
            return BadRequest(validationError);

        if (!ListQueryOptions.IsValidSortDirection(sort))
            return BadRequest("Sort must be either 'asc' or 'desc'.");

        var allowedSortFields = new[]
        {
            "id", "name", "city", "country", "createdAt", "updatedAt"
        };

        if (!allowedSortFields.Contains(sortBy, StringComparer.OrdinalIgnoreCase))
            return BadRequest("Invalid sort field.");

        var query = context.Clients
            .AsNoTracking()
            .AsQueryable();

        if (from.HasValue)
            query = query.Where(x => x.UpdatedAt >= ListQueryOptions.StartOfUtcDay(from.Value));

        if (to.HasValue)
            query = query.Where(x => x.UpdatedAt < ListQueryOptions.StartOfNextUtcDay(to.Value));

        var descending = ListQueryOptions.IsDescending(sort);
        var offset = ListQueryOptions.GetOffset(page, size);

        List<Client> clients;

        if (sortBy.Equals("name", StringComparison.OrdinalIgnoreCase)
            || sortBy.Equals("city", StringComparison.OrdinalIgnoreCase)
            || sortBy.Equals("country", StringComparison.OrdinalIgnoreCase))
        {
            // Eerst ophalen en ontsleutelen, daarna sorteren op de oorspronkelijke waarden.
            var filteredClients = await query.ToListAsync(ct);

            IEnumerable<Client> sortedClients = sortBy.ToLowerInvariant() switch
            {
                "name" => descending
                    ? filteredClients.OrderByDescending(x => x.Name, StringComparer.OrdinalIgnoreCase).ThenBy(x => x.Id)
                    : filteredClients.OrderBy(x => x.Name, StringComparer.OrdinalIgnoreCase).ThenBy(x => x.Id),

                "city" => descending
                    ? filteredClients.OrderByDescending(x => x.City, StringComparer.OrdinalIgnoreCase).ThenBy(x => x.Id)
                    : filteredClients.OrderBy(x => x.City, StringComparer.OrdinalIgnoreCase).ThenBy(x => x.Id),

                "country" => descending
                    ? filteredClients.OrderByDescending(x => x.Country, StringComparer.OrdinalIgnoreCase).ThenBy(x => x.Id)
                    : filteredClients.OrderBy(x => x.Country, StringComparer.OrdinalIgnoreCase).ThenBy(x => x.Id),

                _ => filteredClients.OrderBy(x => x.Id)
            };

            clients = sortedClients
                .Skip(offset)
                .Take(size)
                .ToList();
        }
        else
        {
            var sortedQuery = sortBy.ToLowerInvariant() switch
            {
                "createdat" => descending
                    ? query.OrderByDescending(x => x.CreatedAt).ThenBy(x => x.Id)
                    : query.OrderBy(x => x.CreatedAt).ThenBy(x => x.Id),

                "updatedat" => descending
                    ? query.OrderByDescending(x => x.UpdatedAt).ThenBy(x => x.Id)
                    : query.OrderBy(x => x.UpdatedAt).ThenBy(x => x.Id),

                _ => descending
                    ? query.OrderByDescending(x => x.Id)
                    : query.OrderBy(x => x.Id)
            };

            clients = await sortedQuery
                .Skip(offset)
                .Take(size)
                .ToListAsync(ct);
        }

        return Ok(clients); 
    }

    // GET /api/v1/clients/{id}, Python geeft 200 en JSON null bij onbekend ID.
    [HttpGet("{id:int}")]
    public async Task<IActionResult> GetClient(int id, CancellationToken ct)
    {
        var entity = await context.Clients.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id, ct);
        return new JsonResult(entity) { StatusCode = 200 };
    }

    // POST /api/v1/clients, Python retourneert 201 zonder response body.
    [HttpPost]
    public async Task<IActionResult> AddClient([FromBody] Client entity, CancellationToken ct)
    {
        var now = DateTimeOffset.UtcNow;
        entity.CreatedAt = now;
        entity.UpdatedAt = now;
        context.Clients.Add(entity);
        await context.SaveChangesAsync(ct);
        return StatusCode(201);
    }

    // PUT /api/v1/clients/{id}, Python retourneert 200 zonder response body.
    [HttpPut("{id:int}")]
    public async Task<IActionResult> UpdateClient(int id, [FromBody] Client updated, CancellationToken ct)
    {
        var existing = await context.Clients.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (existing is null)
            return Ok(); // Python werkt bij onbekend ID niets bij, maar geeft 200.

        // Kopieer de velden, zonder de primaire sleutel of created_at te wijzigen.
        existing.Name = updated.Name;
        existing.Address = updated.Address;
        existing.City = updated.City;
        existing.ZipCode = updated.ZipCode;
        existing.Province = updated.Province;
        existing.Country = updated.Country;
        existing.ContactName = updated.ContactName;
        existing.ContactPhone = updated.ContactPhone;
        existing.ContactEmail = updated.ContactEmail;
        existing.UpdatedAt = DateTimeOffset.UtcNow;
        await context.SaveChangesAsync(ct);
        return Ok();
    }

    // DELETE /api/v1/clients/{id}, Python retourneert 200, ook bij onbekend ID.
    [HttpDelete("{id:int}")]
    public async Task<IActionResult> RemoveClient(int id, CancellationToken ct)
    {
        var entity = await context.Clients.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (entity is not null)
        {
            context.Clients.Remove(entity);
            await context.SaveChangesAsync(ct);
        }
        return Ok();
    }
}
