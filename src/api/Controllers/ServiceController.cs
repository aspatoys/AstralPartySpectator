using Microsoft.AspNetCore.Mvc;
using StandaloneSpectator.Services;

namespace StandaloneSpectator.Controllers;

[ApiController]
public sealed class ServiceController : ControllerBase
{
    readonly AccessSettings access;
    readonly AuthSession auth;
    public ServiceController(AccessSettings access, AuthSession auth) { this.access = access; this.auth = auth; }

    [HttpGet("/ui/config")]
    public IActionResult Config() => new JsonResult(new { token = access.Token });

    [HttpGet("/health")]
    public IActionResult Health() => new JsonResult(new { status = "ok", implementation = "standalone_tcp", unityRuntimeLoaded = false });

    [HttpGet("/status")]
    public IActionResult Status() => new JsonResult(new
    {
        status = auth.Pool.AvailableCount == 0 ? "authentication_required" : "ready_for_query",
        authenticated = auth.LoadedAuth != null, connected = false, oneShot = true,
        accounts = new { total = auth.Pool.Count, available = auth.Pool.AvailableCount }
    });
}
