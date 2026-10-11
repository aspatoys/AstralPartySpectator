using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using StandaloneSpectator.Services;

namespace StandaloneSpectator.Controllers;

[ApiController]
[Authorize(AuthenticationSchemes = AdminAuthentication.Scheme)]
[Route("auth")]
public sealed class AuthController : ControllerBase
{
    private readonly AuthSession authSession;

    public AuthController(AuthSession authSession) => this.authSession = authSession;

    [HttpPost("import")]
    public async Task<IActionResult> Import()
    {
        await authSession.ImportAsync(HttpContext.RequestAborted);
        return Ok(new { status = "authentication_loaded", next = "Close the game to avoid concurrent account sessions." });
    }
}
