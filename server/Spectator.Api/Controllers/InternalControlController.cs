using Microsoft.AspNetCore.Mvc;
using Spectator.Api.Engine;
using Spectator.Api.Services;
using Spectator.Shared;
using Spectator.Shared.Models;

namespace Spectator.Api.Controllers;

/// <summary>
/// Internal-only endpoints called by Spectator.Admin.Api over the private Docker/loopback network.
/// Blocked from public exposure by PublicProtectionMiddleware (returns 404).
/// </summary>
[ApiController]
[Route("internal")]
[ApiExplorerSettings(IgnoreApi = true)]
public sealed class InternalControlController(
    SystemInfoService systemInfo,
    ProtocolMessages protocol,
    SpectatorCatalog catalog,
    AccountPoolService pool,
    PolicyCacheService policies) : ControllerBase
{
    [HttpGet("diagnostics")]
    public ActionResult<RuntimeDiagnosticsDto> Diagnostics()
    {
        var sys = systemInfo.GetSnapshot();
        var block = pool.ResourceVersionBlock;
        return Ok(new RuntimeDiagnosticsDto(
            Service: sys.Service,
            Version: sys.Version,
            Framework: sys.Framework,
            Os: sys.Os,
            StartedAtUtc: sys.StartedAtUtc,
            UptimeSeconds: sys.UptimeSeconds,
            ProtocolLoaded: protocol.IsLoaded,
            ProtocolAssemblyVersion: protocol.AssemblyVersion,
            ProtocolMvid: protocol.AssemblyMvid,
            CardCount: catalog.CardCount,
            HeroCount: catalog.HeroCount,
            KeepAliveEnabled: pool.EffectiveKeepAliveEnabled,
            KeepAliveIdleSeconds: pool.EffectiveKeepAliveIdleSeconds,
            ActiveKeepAliveSessions: pool.ActiveKeepAliveCount,
            AvailableAccounts: pool.AvailableCount,
            TotalAccounts: pool.TotalCount,
            ObservedServerVersion1: block?.ServerVersion1 ?? 0,
            ObservedServerVersion2: block?.ServerVersion2 ?? 0));
    }

    [HttpGet("accounts")]
    public ActionResult<AccountPoolSummaryDto> GetAccounts() => Ok(pool.GetSummary());

    [HttpPost("accounts/reload")]
    public ActionResult<AccountPoolSummaryDto> ReloadAccounts()
    {
        policies.Invalidate();
        pool.ReloadFromDisk();
        return Ok(pool.GetSummary());
    }

    [HttpPost("accounts/{id}/test")]
    public async Task<ActionResult<AccountTestResultDto>> TestAccount(string id)
    {
        try
        {
            var result = await pool.TestAccountAsync(id, HttpContext.RequestAborted);
            return Ok(result);
        }
        catch (KeyNotFoundException)
        {
            return NotFound(new { error = "not_found" });
        }
    }

    [HttpPost("policies/reload")]
    public IActionResult ReloadPolicies()
    {
        policies.Invalidate();
        return Ok(new { ok = true });
    }
}
