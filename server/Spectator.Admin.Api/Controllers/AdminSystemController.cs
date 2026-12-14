using Microsoft.AspNetCore.Mvc;
using Spectator.Admin.Api.Services;
using Spectator.Shared;
using Spectator.Shared.Analytics;
using Spectator.Shared.Models;

namespace Spectator.Admin.Api.Controllers;

[ApiController]
[Route("api/admin/system")]
[Tags("Admin System")]
public sealed class AdminSystemController(
    SystemInfoService systemInfo,
    AnalyticsStore analytics,
    PublicApiBridge bridge) : ControllerBase
{
    public sealed record AdminSystemOverviewDto(
        SystemInfoSnapshot Admin,
        RuntimeDiagnosticsDto? PublicApi,
        bool PublicApiOnline,
        AnalyticsHealthDto Analytics);

    [HttpGet]
    [ProducesResponseType<AdminSystemOverviewDto>(StatusCodes.Status200OK)]
    public async Task<ActionResult<AdminSystemOverviewDto>> Get()
    {
        var pub = await bridge.TryGetDiagnosticsAsync(HttpContext.RequestAborted);
        return Ok(new AdminSystemOverviewDto(
            Admin: systemInfo.GetSnapshot(),
            PublicApi: pub,
            PublicApiOnline: pub is not null,
            Analytics: analytics.GetHealth()));
    }
}
