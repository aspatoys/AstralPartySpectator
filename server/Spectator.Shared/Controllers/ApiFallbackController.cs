using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;

namespace Spectator.Shared.Controllers;

[ApiController]
[ApiExplorerSettings(IgnoreApi = true)]
public sealed class ApiFallbackController : ControllerBase
{
    [Route("/api/{**slug}")]
    public IActionResult NotFoundApi() => Problem(
        title: "Not Found",
        detail: $"No API endpoint matched '{Request.Path}'.",
        statusCode: StatusCodes.Status404NotFound);
}
