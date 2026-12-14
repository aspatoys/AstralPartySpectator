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
        var available = pool.AvailableCount;
        return Ok(new PublicSystemStatusDto(
            Service: snap.Service,
            Version: snap.Version,
            Ready: available > 0 && pool.ResourceVersionBlock is null,
            AvailableAccounts: available,
            TotalAccounts: pool.TotalCount,
            KeepAliveEnabled: pool.EffectiveKeepAliveEnabled,
            UptimeSeconds: snap.UptimeSeconds,
            TimestampUtc: snap.TimestampUtc));
    }
}
