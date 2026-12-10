
using CargoHub.Api.Data;
using CargoHub.Api.Domain;
using CargoHub.Api.Security;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using System.ComponentModel.DataAnnotations;

namespace CargoHub.Api.Controllers;

public sealed class UpdateBlockageEmailSettingsRequest
{
    public bool Enabled { get; set; }

    [EmailAddress]
    [System.Text.Json.Serialization.JsonPropertyName("floor_manager_email")]
    public string? FloorManagerEmail { get; set; }
}

[ApiController]
[Route("api/v1/blockage-email-settings")]
[Authorize(Policy = AccessRules.Policy)]
public class BlockageEmailSettingsController : ControllerBase
{
    private readonly CargoHubDbContext _context;

    public BlockageEmailSettingsController(
        CargoHubDbContext context)
    {
        _context = context;
    }

    // GET /api/v1/blockage-email-settings
    // Centrale autorisatie: alleen root met de juiste API-key-scope.
    [HttpGet]
    public async Task<IActionResult> GetSettings()
    {
        var settings = await _context.BlockageEmailSettings
            .AsNoTracking()
            .SingleOrDefaultAsync(x => x.Id == 1);

        if (settings == null)
        {
            return StatusCode(
                500,
                "Blockage email settings are not initialized.");
        }

        return Ok(settings);
    }

    // PUT /api/v1/blockage-email-settings
    // Centrale autorisatie: alleen root met de juiste API-key-scope.
    [HttpPut]
    public async Task<IActionResult> UpdateSettings(
        [FromBody] UpdateBlockageEmailSettingsRequest request)
    {
        var settings = await _context.BlockageEmailSettings
            .SingleOrDefaultAsync(x => x.Id == 1);

        if (settings == null)
        {
            return StatusCode(
                500,
                "Blockage email settings are not initialized.");
        }

        // Alleen bij het inschakelen een nieuw startmoment opslaan.
        if (request.Enabled && !settings.Enabled)
        {
            settings.EnabledAt = DateTimeOffset.UtcNow;
        }

        settings.Enabled = request.Enabled;

        // E-mailadres van de floormanager opslaan.
        settings.FloorManagerEmail =
            string.IsNullOrWhiteSpace(request.FloorManagerEmail)
                ? null
                : request.FloorManagerEmail.Trim();

        // Bij uitschakelen blijft EnabledAt bewaard.
        // Bij opnieuw inschakelen wordt EnabledAt opnieuw ingesteld.

        await _context.SaveChangesAsync();

        return Ok(settings);
    }
}