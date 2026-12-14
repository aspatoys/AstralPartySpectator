using Microsoft.AspNetCore.Mvc;
using Spectator.Admin.Api.Services;
using Spectator.Shared.Models;
using Spectator.Shared.Storage;

namespace Spectator.Admin.Api.Controllers;

[ApiController]
[Route("api/admin/security")]
[Tags("Admin Security")]
public sealed class AdminSecurityController(SpectatorStore store, PublicApiBridge bridge) : ControllerBase
{
    public sealed record UpdateSecurityRequest(
        bool RateLimitEnabled,
        int RateLimitPerMinute,
        bool BlockEmptyUa,
        bool UaFilterEnabled,
        bool? KeepAliveEnabledOverride,
        int? KeepAliveIdleSecondsOverride);

    public sealed record UpsertIpRuleRequest(
        string Ip,
        string Kind,
        string? Reason,
        int? DurationHours);

    [HttpGet]
    [ProducesResponseType<SecurityConfigDto>(StatusCodes.Status200OK)]
    public ActionResult<SecurityConfigDto> GetConfig() => Ok(store.GetSecurityConfig());

    [HttpPut]
    [ProducesResponseType<SecurityConfigDto>(StatusCodes.Status200OK)]
    public async Task<ActionResult<SecurityConfigDto>> UpdateConfig([FromBody] UpdateSecurityRequest req)
    {
        var updated = store.UpdateSecurityConfig(
            req.RateLimitEnabled,
            req.RateLimitPerMinute,
            req.BlockEmptyUa,
            req.UaFilterEnabled,
            req.KeepAliveEnabledOverride,
            req.KeepAliveIdleSecondsOverride);
        await bridge.NotifyPoliciesReloadAsync(HttpContext.RequestAborted);
        return Ok(updated);
    }

    [HttpGet("ip-rules")]
    [ProducesResponseType<IReadOnlyList<IpRuleDto>>(StatusCodes.Status200OK)]
    public ActionResult<IReadOnlyList<IpRuleDto>> ListIpRules([FromQuery] string? kind = null) =>
        Ok(store.ListIpRules(kind));

    [HttpPost("ip-rules")]
    [ProducesResponseType<IpRuleDto>(StatusCodes.Status200OK)]
    public async Task<IActionResult> UpsertIpRule([FromBody] UpsertIpRuleRequest req)
    {
        try
        {
            var rule = store.UpsertIpRule(req.Ip, req.Kind, req.Reason, req.DurationHours);
            await bridge.NotifyPoliciesReloadAsync(HttpContext.RequestAborted);
            return Ok(rule);
        }
        catch (ArgumentException ex)
        {
            return Problem(title: "Invalid IP rule", detail: ex.Message, statusCode: StatusCodes.Status400BadRequest);
        }
    }

    [HttpDelete("ip-rules/{ip}")]
    public async Task<IActionResult> RemoveIpRule(string ip)
    {
        var removed = store.RemoveIpRule(Uri.UnescapeDataString(ip));
        await bridge.NotifyPoliciesReloadAsync(HttpContext.RequestAborted);
        return Ok(new { removed });
    }
}
