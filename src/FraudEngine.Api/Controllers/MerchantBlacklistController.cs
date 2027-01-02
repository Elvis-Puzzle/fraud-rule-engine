using System.ComponentModel.DataAnnotations;
using FraudEngine.Api.Common;
using FraudEngine.Application.Abstractions;
using FraudEngine.Application.Models;
using FraudEngine.Application.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace FraudEngine.Api.Controllers;

[ApiController]
[Authorize]
[Route("api/v1/merchant-blacklist")]
[Produces("application/json")]
public sealed class MerchantBlacklistController(MerchantBlacklistService service, IMerchantBlacklistRepository repository) : ControllerBase
{
    /// <summary>Active entries in alphabetical order, optionally only those containing some text.</summary>
    [HttpGet]
    [ProducesResponseType(typeof(IReadOnlyList<BlacklistEntry>), StatusCodes.Status200OK)]
    public async Task<ActionResult<IReadOnlyList<BlacklistEntry>>> Search(
        [FromQuery] string? search, [FromQuery, Range(1, 500)] int limit = 100, CancellationToken cancellationToken = default) =>
        Ok(await repository.SearchAsync(search, limit, cancellationToken));

    [HttpPost]
    [Authorize(Roles = Roles.FraudRiskManager)]
    [ProducesResponseType(typeof(BlacklistEntry), StatusCodes.Status201Created)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public async Task<ActionResult<BlacklistEntry>> Add(AddBlacklistEntryRequest request, CancellationToken cancellationToken)
    {
        var entry = await service.AddAsync(request.Kind, request.Value, request.Reason, User.AuditName(), cancellationToken);
        return StatusCode(StatusCodes.Status201Created, entry);
    }

    /// <summary>Takes an entry off the blacklist. It stays in the database with who removed it and when.</summary>
    [HttpDelete("{id:guid}")]
    [Authorize(Roles = Roles.FraudRiskManager)]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> Remove(Guid id, CancellationToken cancellationToken) =>
        await service.RemoveAsync(id, User.AuditName(), cancellationToken) ? NoContent() : NotFound();
}

public sealed record AddBlacklistEntryRequest
{
    public required BlacklistKind Kind { get; init; }

    [Required, StringLength(200)]
    public required string Value { get; init; }

    [Required, StringLength(400, MinimumLength = 5)]
    public required string Reason { get; init; }
}
