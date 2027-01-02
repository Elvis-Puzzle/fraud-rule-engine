using System.ComponentModel.DataAnnotations;
using System.Text.Json;
using FraudEngine.Api.Common;
using FraudEngine.Api.Common.Exceptions;
using FraudEngine.Application.Abstractions;
using FraudEngine.Application.Models;
using FraudEngine.Application.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace FraudEngine.Api.Controllers;

[ApiController]
[Authorize]
[Route("api/v1/rule-settings")]
[Produces("application/json")]
public sealed class RuleSettingsController(RuleSettingsService service, IRuleSettingsRepository repository) : ControllerBase
{
    /// <summary>The settings in use.</summary>
    [HttpGet]
    [ProducesResponseType(typeof(RuleSettingsVersion), StatusCodes.Status200OK)]
    public async Task<ActionResult<RuleSettingsVersion>> GetActive(CancellationToken cancellationToken) =>
        Ok(await repository.GetActiveAsync(cancellationToken) ?? throw new NotFoundException("No rule settings have been saved yet."));

    /// <summary>Who changed what, when and why, newest first.</summary>
    [HttpGet("versions")]
    [ProducesResponseType(typeof(IReadOnlyList<RuleSettingsVersion>), StatusCodes.Status200OK)]
    public async Task<ActionResult<IReadOnlyList<RuleSettingsVersion>>> List(
        [FromQuery, Range(1, 100)] int limit = 20, CancellationToken cancellationToken = default) =>
        Ok(await repository.ListAsync(limit, cancellationToken));

    /// <summary>One version, for example the one recorded on a fraud case.</summary>
    [HttpGet("versions/{version:int}")]
    [ProducesResponseType(typeof(RuleSettingsVersion), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<RuleSettingsVersion>> Get(int version, CancellationToken cancellationToken) =>
        Ok(await repository.GetAsync(version, cancellationToken) ?? throw VersionNotFound(version));

    /// <summary>Changes one or more settings by saving a new version. Send only what changes.</summary>
    [HttpPost("versions")]
    [Authorize(Roles = Roles.FraudRiskManager)]
    [ProducesResponseType(typeof(RuleSettingsVersion), StatusCodes.Status201Created)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public async Task<ActionResult<RuleSettingsVersion>> Change(ChangeRuleSettingsRequest request, CancellationToken cancellationToken)
    {
        var saved = await service.ChangeAsync(
            request.BasedOnVersion, request.Changes, request.Reason, User.AuditName(), cancellationToken);
        return CreatedAtAction(nameof(Get), new { version = saved.Version }, saved);
    }

    /// <summary>Undoes changes by saving an older version's settings as a new version.</summary>
    [HttpPost("versions/{version:int}/restore")]
    [Authorize(Roles = Roles.FraudRiskManager)]
    [ProducesResponseType(typeof(RuleSettingsVersion), StatusCodes.Status201Created)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public async Task<ActionResult<RuleSettingsVersion>> Restore(
        int version, RestoreRuleSettingsRequest request, CancellationToken cancellationToken)
    {
        var saved = await service.RestoreAsync(version, request.BasedOnVersion, request.Reason, User.AuditName(), cancellationToken)
            ?? throw VersionNotFound(version);
        return CreatedAtAction(nameof(Get), new { version = saved.Version }, saved);
    }

    private static NotFoundException VersionNotFound(int version) => new($"Rule settings version {version} was not found.");
}

public sealed record ChangeRuleSettingsRequest
{
    /// <summary>The version you were looking at. If it is no longer the current one, the change is refused (409).</summary>
    public required int BasedOnVersion { get; init; }

    [Required, StringLength(400, MinimumLength = 5)]
    public required string Reason { get; init; }

    /// <summary>For example { "highValueThreshold": 40000 }.</summary>
    [Required]
    public required Dictionary<string, JsonElement> Changes { get; init; }
}

public sealed record RestoreRuleSettingsRequest
{
    public required int BasedOnVersion { get; init; }

    [Required, StringLength(400, MinimumLength = 5)]
    public required string Reason { get; init; }
}
