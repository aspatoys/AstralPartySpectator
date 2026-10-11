using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using StandaloneSpectator.Services;

namespace StandaloneSpectator.Controllers;

[ApiController]
[Authorize(AuthenticationSchemes = AdminAuthentication.Scheme)]
public sealed class ClientPolicyController(ClientVersionPolicyService policies) : ControllerBase
{
    [HttpGet("/api/client-policies")]
    public IActionResult Get() => Ok(new { policies = policies.GetPolicies() });
    [HttpPost("/api/client-policies")]
    public IActionResult Save([FromBody] ClientVersionPolicyRule rule)
    {
        try { policies.Upsert(rule); return Get(); }
        catch (ArgumentException e) { return BadRequest(new { error = "invalid_policy", message = e.Message }); }
    }
    public sealed record RemoveRequest(string Client, string Version);
    [HttpPost("/api/client-policies/remove")]
    public IActionResult Remove([FromBody] RemoveRequest request)
    {
        try { policies.Remove(request.Client, request.Version); return Get(); }
        catch (ArgumentException e) { return BadRequest(new { error = "invalid_policy", message = e.Message }); }
    }
}
