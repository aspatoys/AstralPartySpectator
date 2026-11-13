using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using StandaloneSpectator.Services;

namespace StandaloneSpectator.Controllers;

[ApiController]
[Authorize(AuthenticationSchemes = AdminAuthentication.Scheme)]
[Route("api/admin")]
public sealed class AdminOverviewController : ControllerBase
{
    readonly SecurityManager security;
    readonly StatsCollector stats;
    readonly AccountPool pool;
    public AdminOverviewController(SecurityManager security, StatsCollector stats, AccountPool pool) { this.security = security; this.stats = stats; this.pool = pool; }

    [HttpGet("overview")]
    public IActionResult Overview() => Ok(new { stats = stats.Snapshot(), security = security.GetStatusSnapshot(), pool = pool.PoolSnapshot(), serverTimeUtc = DateTime.UtcNow });

    [HttpGet("health")]
    public IActionResult Health() => Ok(new { status = "ok", accounts = pool.PoolSnapshot(), serverTimeUtc = DateTime.UtcNow });

    [HttpGet("session")]
    public IActionResult Session() => Ok(new { user = "administrator", serverTimeUtc = DateTime.UtcNow });

    [HttpGet("requests")]
    public IActionResult Requests([FromQuery] string query = "", [FromQuery] string ip = "", [FromQuery] string ua = "",
        [FromQuery] string source = "all", [FromQuery] string status = "", [FromQuery] string path = "",
        [FromQuery] string method = "", [FromQuery] string sort = "time", [FromQuery] bool desc = true,
        [FromQuery] int page = 1, [FromQuery] int pageSize = 20)
    {
        try { return Ok(stats.SearchRequests(query ?? "", ip ?? "", ua ?? "", source ?? "all", status ?? "", path ?? "", method ?? "", sort ?? "time", desc, page, pageSize)); }
        catch (ArgumentException) { return BadRequest(new { error = "invalid_filters" }); }
    }
}
