
using CargoHub.Api.Data;
using CargoHub.Api.Security;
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
    [HttpGet]
    public async Task<ActionResult<IReadOnlyList<BlockageResponse>>> GetBlockages(
        [FromQuery(Name = "warehouse_id")] int? warehouseId,
        CancellationToken cancellationToken)
    {
        var query = context.BlockageNotifications
            .AsNoTracking()
            .AsQueryable();

        if (warehouseId.HasValue)
        {
            query = query.Where(x => x.WarehouseId == warehouseId.Value);
        }

        var notifications = await query
            .OrderByDescending(x => x.NotifiedAt)
            .ThenBy(x => x.WarehouseId)
            .ThenBy(x => x.ProcessType)
            .ThenBy(x => x.ProcessId)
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
}
