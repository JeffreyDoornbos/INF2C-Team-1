using CargoHub.Api.Data;
using CargoHub.Api.Security;
using CargoHub.Api.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace CargoHub.Api.Controllers;

public sealed class BlockageResponse
{
    public int NotificationId { get; set; }
    public int WarehouseId { get; set; }
    public string ProcessType { get; set; } = string.Empty;
    public int ProcessId { get; set; }
    public string Status { get; set; } = string.Empty;
    public DateTimeOffset StatusChangedAt { get; set; }
    public DateTimeOffset DetectedAt { get; set; }
    public double DurationMinutes { get; set; }
    public DateTimeOffset? EmailSentAt { get; set; }
}

[ApiController]
[Route("api/v1/blockages")]
[Authorize(Policy = AccessRules.Policy)]
public sealed class BlockagesController(CargoHubDbContext context) : ControllerBase
{
    /// <summary>
    /// Gets a paginated list of blockages with optional warehouse and date filtering and sorting.
    /// </summary>
    [HttpGet]
    public async Task<ActionResult<IReadOnlyList<BlockageResponse>>> GetBlockages(
        [FromQuery(Name = "warehouse_id")] int? warehouseId,
        [FromQuery] int page = ListQueryOptions.DefaultPage,
        [FromQuery] int size = ListQueryOptions.DefaultSize,
        [FromQuery] DateOnly? from = null,
        [FromQuery] DateOnly? to = null,
        [FromQuery] string sort = "desc",
        [FromQuery] string sortBy = "notifiedAt",
        CancellationToken cancellationToken = default)
    {
        var error = ListQueryOptions.Validate(page, size, from, to);
        if (error is not null)
            return BadRequest(new { message = error });

        if (!ListQueryOptions.IsValidSortDirection(sort))
            return BadRequest(new { message = "The sort parameter must be 'asc' or 'desc'." });

        if (!IsValidSortBy(sortBy))
            return BadRequest(new { message = "Unsupported sortBy parameter." });

        var query = context.BlockageNotifications
            .AsNoTracking()
            .AsQueryable();

        if (warehouseId.HasValue)
            query = query.Where(x => x.WarehouseId == warehouseId.Value);

        if (from.HasValue)
        {
            var start = ListQueryOptions.StartOfUtcDay(from.Value);
            query = query.Where(x => x.NotifiedAt >= start);
        }

        if (to.HasValue)
        {
            var end = ListQueryOptions.StartOfNextUtcDay(to.Value);
            query = query.Where(x => x.NotifiedAt < end);
        }

        query = sortBy.ToLowerInvariant() switch
        {
            "id" => ListQueryOptions.IsDescending(sort)
                ? query.OrderByDescending(x => x.Id)
                : query.OrderBy(x => x.Id),

            "warehouseid" => ListQueryOptions.IsDescending(sort)
                ? query.OrderByDescending(x => x.WarehouseId).ThenBy(x => x.Id)
                : query.OrderBy(x => x.WarehouseId).ThenBy(x => x.Id),

            "processtype" => ListQueryOptions.IsDescending(sort)
                ? query.OrderByDescending(x => x.ProcessType).ThenBy(x => x.Id)
                : query.OrderBy(x => x.ProcessType).ThenBy(x => x.Id),

            "processid" => ListQueryOptions.IsDescending(sort)
                ? query.OrderByDescending(x => x.ProcessId).ThenBy(x => x.Id)
                : query.OrderBy(x => x.ProcessId).ThenBy(x => x.Id),

            "statuschangedat" => ListQueryOptions.IsDescending(sort)
                ? query.OrderByDescending(x => x.StatusChangedAt).ThenBy(x => x.Id)
                : query.OrderBy(x => x.StatusChangedAt).ThenBy(x => x.Id),

            "notifiedat" => ListQueryOptions.IsDescending(sort)
                ? query.OrderByDescending(x => x.NotifiedAt).ThenBy(x => x.Id)
                : query.OrderBy(x => x.NotifiedAt).ThenBy(x => x.Id),

            "emailsentat" => ListQueryOptions.IsDescending(sort)
                ? query.OrderByDescending(x => x.EmailSentAt).ThenBy(x => x.Id)
                : query.OrderBy(x => x.EmailSentAt).ThenBy(x => x.Id),

            _ => throw new ArgumentException("Unsupported sortBy parameter.")
        };

        var notifications = await query
            .Skip(ListQueryOptions.GetOffset(page, size))
            .Take(size)
            .ToListAsync(cancellationToken);

        var results = notifications.Select(notification =>
        {
            var status = notification.ProcessType switch
            {
                "Order" => "Pending",
                "Shipment" => "Scheduled",
                "Transfer" => "Scheduled",
                _ => "Unknown"
            };

            return new BlockageResponse
            {
                NotificationId = notification.Id,
                WarehouseId = notification.WarehouseId,
                ProcessType = notification.ProcessType.ToLowerInvariant(),
                ProcessId = notification.ProcessId,
                Status = status,
                StatusChangedAt = notification.StatusChangedAt,
                DetectedAt = notification.NotifiedAt,
                DurationMinutes = Math.Max(
                    0,
                    Math.Round(
                        (notification.NotifiedAt - notification.StatusChangedAt)
                        .TotalMinutes, 1)),
                EmailSentAt = notification.EmailSentAt
            };
        }).ToList();

        return Ok(results);
    }

    private static bool IsValidSortBy(string? sortBy) =>
        sortBy?.ToLowerInvariant() is
            "id" or
            "warehouseid" or
            "processtype" or
            "processid" or
            "statuschangedat" or
            "notifiedat" or
            "emailsentat";
}
