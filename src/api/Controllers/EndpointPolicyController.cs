using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using StandaloneSpectator.Services;
namespace StandaloneSpectator.Controllers;

[ApiController]
[Authorize(AuthenticationSchemes = AdminAuthentication.Scheme)]
public sealed class EndpointPolicyController(EndpointPolicyService policies) : ControllerBase
{
    [HttpGet("/api/endpoint-policies")]
    public IActionResult Get() => Ok(new { policies = policies.GetAll() });
    [HttpPost("/api/endpoint-policies")]
    public IActionResult Save([FromBody] EndpointPolicy rule)
    {
        try { policies.Save(rule); return Get(); }
        catch (ArgumentException e) { return BadRequest(new { error = "invalid_policy", message = e.Message }); }
    }
}
