
using CargoHub.Api.Auditing;
using Microsoft.AspNetCore.Mvc;

namespace CargoHub.Api.Controllers;

[ApiController]
[Route("api/v1/access/audits")]
public sealed class AccessAuditsController(AuditLogReader reader) : ControllerBase
{
    [HttpGet]
    [ProducesResponseType(typeof(AuditPage), 200)]
    [ProducesResponseType(400)]
    [ProducesResponseType(401)]
    [ProducesResponseType(403)]
    [ProducesResponseType(503)]
    public async Task<IActionResult> Get(
        CancellationToken ct,
        [FromQuery] string? from = null,
        [FromQuery] string? to = null,
        [FromQuery] string? page = null,
        [FromQuery] string? size = null,
        [FromQuery] string? sort = null,
        [FromQuery] string? sortBy = null)
    {
        Response.Headers.CacheControl = "no-store";

        var identity = User.Identities.FirstOrDefault(i => i.IsAuthenticated);
        if (identity is null) return StatusCode(401);

        // Evaluate roles on that same verified identity.
        if (!identity.HasClaim(identity.RoleClaimType, "root")) return StatusCode(403);

        var q = Request.Query;
        if (q.Any(pair =>
                pair.Value.Count != 1 ||
                pair.Key is not ("from" or "to" or "page" or "size" or "sort" or "sortBy"))
            || !AuditQuery.TryCreate(from, to, page, size, sort, sortBy, out var query))
        {
            return BadRequest(new ProblemDetails
            {
                Status = 400,
                Title = "Use explicit ISO 8601 offsets for from/to, a range up to 31 days, page >= 1, size 1..200, sort asc/desc and a supported sortBy field."
            });
        }

        try
        {
            return Ok(await reader.ReadAsync(query!, ct));
        }
        catch (AuditReadException)
        {
            return StatusCode(503, new ProblemDetails
            {
                Status = 503,
                Title = "Audit history is temporarily unavailable or exceeds the scan limit. Retry or select a smaller period."
            });
        }
    }
}
