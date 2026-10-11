using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using StandaloneSpectator.Services;

namespace StandaloneSpectator.Controllers;

[ApiController]
[Authorize(AuthenticationSchemes = AdminAuthentication.Scheme)]
public sealed class ClientActivityController(StatsCollector stats) : ControllerBase
{
    [HttpGet("/api/client-activity")]
    public IActionResult Get(int minutes = 60, string client = "", string version = "", string ip = "", int page = 1, int pageSize = 20)
    {
        try { return Ok(stats.QueryActivity(minutes, client ?? "", version ?? "", ip ?? "", page, pageSize)); }
        catch (ArgumentException e) { return BadRequest(new { error = "invalid_filters", message = e.Message }); }
    }
}
