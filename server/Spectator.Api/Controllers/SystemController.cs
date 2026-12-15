using Microsoft.AspNetCore.Mvc;
using Spectator.Api.Services;
using Spectator.Shared;
using Spectator.Shared.Models;

namespace Spectator.Api.Controllers;

[ApiController]
[Route("api/system")]
[Tags("System")]
public sealed class SystemController(SystemInfoService systemInfo, AccountPoolService pool) : ControllerBase
{
    [HttpGet]
    [ProducesResponseType<PublicSystemStatusDto>(StatusCodes.Status200OK)]
    public ActionResult<PublicSystemStatusDto> Get()
    {
        var snap = systemInfo.GetSnapshot();
        var regions = pool.GetRegionStatuses();
        var available = pool.AvailableCount;
        return Ok(new PublicSystemStatusDto(
            Service: snap.Service,
            Version: snap.Version,
            Ready: regions.Values.Any(r => r.Ready),
            AvailableAccounts: available,
            TotalAccounts: pool.TotalCount,
            KeepAliveEnabled: pool.EffectiveKeepAliveEnabled,
            UptimeSeconds: snap.UptimeSeconds,
            TimestampUtc: snap.TimestampUtc,
            Regions: regions));
    }
}
