using Microsoft.AspNetCore.Mvc;
using Spectator.Admin.Api.Services;
using Spectator.Shared.Models;
using Spectator.Shared.Storage;

namespace Spectator.Admin.Api.Controllers;

[ApiController]
[Route("api/admin/policies")]
[Tags("Admin Policies")]
public sealed class AdminPoliciesController(SpectatorStore store, PublicApiBridge bridge) : ControllerBase
{
    public sealed record UpdateSwitchRequest(bool Enabled, int StatusCode, string Message);
    public sealed record UpsertClientPolicyRequest(
        string Client,
        string Version,
        bool Blocked,
        int? RateLimitPerMinute,
        string? UpgradeMessage,
        string? LatestVersion,
        string? UpgradeUrl);
    public sealed record RemoveClientPolicyRequest(string Client, string Version);

    [HttpGet("endpoints")]
    [ProducesResponseType<IReadOnlyList<EndpointSwitchDto>>(StatusCodes.Status200OK)]
    public ActionResult<IReadOnlyList<EndpointSwitchDto>> ListEndpoints() =>
        Ok(store.ListEndpointSwitches());

    [HttpPut("endpoints/{*key}")]
    [ProducesResponseType<EndpointSwitchDto>(StatusCodes.Status200OK)]
    public async Task<IActionResult> UpdateEndpoint(string key, [FromBody] UpdateSwitchRequest req)
    {
        try
        {
            var updated = store.UpsertEndpointSwitch(Uri.UnescapeDataString(key), req.Enabled, req.StatusCode, req.Message);
            await bridge.NotifyPoliciesReloadAsync(HttpContext.RequestAborted);
            return Ok(updated);
        }
        catch (ArgumentException ex)
        {
            return Problem(title: "Invalid endpoint switch", detail: ex.Message, statusCode: StatusCodes.Status400BadRequest);
        }
    }

    [HttpGet("clients")]
    [ProducesResponseType<IReadOnlyList<ClientPolicyDto>>(StatusCodes.Status200OK)]
    public ActionResult<IReadOnlyList<ClientPolicyDto>> ListClientPolicies() =>
        Ok(store.ListClientPolicies());

    [HttpPut("clients")]
    [ProducesResponseType<ClientPolicyDto>(StatusCodes.Status200OK)]
    public async Task<IActionResult> UpsertClientPolicy([FromBody] UpsertClientPolicyRequest req)
    {
        try
        {
            var saved = store.UpsertClientPolicy(
                req.Client, req.Version, req.Blocked, req.RateLimitPerMinute,
                req.UpgradeMessage, req.LatestVersion, req.UpgradeUrl);
            await bridge.NotifyPoliciesReloadAsync(HttpContext.RequestAborted);
            return Ok(saved);
        }
        catch (ArgumentException ex)
        {
            return Problem(title: "Invalid client policy", detail: ex.Message, statusCode: StatusCodes.Status400BadRequest);
        }
    }

    [HttpDelete("clients")]
    public async Task<IActionResult> RemoveClientPolicy([FromBody] RemoveClientPolicyRequest req)
    {
        try
        {
            var removed = store.RemoveClientPolicy(req.Client, req.Version);
            await bridge.NotifyPoliciesReloadAsync(HttpContext.RequestAborted);
            return Ok(new { removed });
        }
        catch (ArgumentException ex)
        {
            return Problem(title: "Invalid client policy", detail: ex.Message, statusCode: StatusCodes.Status400BadRequest);
        }
    }
}
