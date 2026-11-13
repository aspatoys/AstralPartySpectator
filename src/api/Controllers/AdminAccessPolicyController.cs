using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using StandaloneSpectator.Services;

namespace StandaloneSpectator.Controllers;

/// <summary>Unified v2 access policy: one interest-rate/WAF form + one IP rule table (no block/whitelist verbs).</summary>
[ApiController]
[Authorize(AuthenticationSchemes = AdminAuthentication.Scheme)]
[Route("api/admin")]
public sealed class AdminAccessPolicyController : ControllerBase
{
    readonly SecurityManager security;
    readonly ClientVersionPolicyService clientPolicies;
    readonly EndpointPolicyService endpointPolicies;
    public AdminAccessPolicyController(SecurityManager security, ClientVersionPolicyService clientPolicies, EndpointPolicyService endpointPolicies) { this.security = security; this.clientPolicies = clientPolicies; this.endpointPolicies = endpointPolicies; }

    public sealed record AccessPolicy(
        bool? RateLimitEnabled, int? RateLimitPerMinute, bool? AutoJailEnabled, int? AutoJailMinutes, int? AutoJailThreshold,
        bool? UaFilterEnabled, bool? BlockEmptyUa, bool? WafAttackDetectionEnabled, bool? AdminLanOnly,
        List<string>? CustomBlockedUas = null);

    [HttpGet("access-policy")]
    public IActionResult GetAccessPolicy() => Ok(security.GetStatusSnapshot());

    [HttpPut("access-policy")]
    public IActionResult PutAccessPolicy([FromBody] AccessPolicy req)
    {
        if (req == null) return BadRequest(new { error = "invalid_policy" });
        if (req.RateLimitEnabled.HasValue) security.RateLimitEnabled = req.RateLimitEnabled.Value;
        if (req.RateLimitPerMinute.HasValue && req.RateLimitPerMinute.Value > 0) security.RateLimitPerMinute = req.RateLimitPerMinute.Value;
        if (req.AutoJailEnabled.HasValue) security.AutoJailEnabled = req.AutoJailEnabled.Value;
        if (req.AutoJailMinutes.HasValue && req.AutoJailMinutes.Value > 0) security.AutoJailMinutes = req.AutoJailMinutes.Value;
        if (req.AutoJailThreshold.HasValue && req.AutoJailThreshold.Value > 0) security.AutoJailThreshold = req.AutoJailThreshold.Value;
        if (req.UaFilterEnabled.HasValue) security.UaFilterEnabled = req.UaFilterEnabled.Value;
        if (req.BlockEmptyUa.HasValue) security.BlockEmptyUa = req.BlockEmptyUa.Value;
        if (req.WafAttackDetectionEnabled.HasValue) security.WafAttackDetectionEnabled = req.WafAttackDetectionEnabled.Value;
        if (req.AdminLanOnly.HasValue) security.AdminLanOnly = req.AdminLanOnly.Value;
        if (req.CustomBlockedUas != null)
        {
            foreach (var u in security.GetCustomBlockedUas().ToArray()) security.RemoveCustomBlockedUa(u);
            foreach (var u in req.CustomBlockedUas.Where(s => !string.IsNullOrWhiteSpace(s))) security.AddCustomBlockedUa(u);
        }
        security.SaveRules();
        return Ok(security.GetStatusSnapshot());
    }

    public sealed record IpRuleRequest(string Ip, string Action, string? Reason, int? DurationHours, string? Note);
    [HttpGet("ip-rules")]
    public IActionResult ListIpRules() => Ok(new { bans = security.GetActiveBans(), whitelist = security.GetWhitelist(), customUas = security.GetCustomBlockedUas(), events = security.GetIncidents(100) });

    [HttpPost("ip-rules")]
    public IActionResult AddIpRule([FromBody] IpRuleRequest req)
    {
        if (req == null || string.IsNullOrWhiteSpace(req.Ip) || string.IsNullOrWhiteSpace(req.Action)) return BadRequest(new { error = "invalid_ip_rule" });
        var action = req.Action.Trim().ToLowerInvariant();
        try
        {
            if (action == "block") security.AddBlacklist(req.Ip, req.Reason ?? "", req.DurationHours ?? 0);
            else if (action == "allow") security.AddWhitelist(req.Ip, req.Note ?? "");
            else if (action == "unblock") security.RemoveBlacklist(req.Ip);
            else return BadRequest(new { error = "invalid_action", message = "action must be block|allow|unblock" });
            return ListIpRules();
        }
        catch (ArgumentException e) { return BadRequest(new { error = "invalid_ip", message = e.Message }); }
    }

    [HttpDelete("ip-rules/{ip}")]
    public IActionResult DeleteIpRule(string ip)
    {
        try { security.RemoveBlacklist(ip); security.RemoveWhitelist(ip); security.Unjail(ip); return ListIpRules(); }
        catch (ArgumentException e) { return BadRequest(new { error = "invalid_ip", message = e.Message }); }
    }

    [HttpGet("client-policies")]
    public IActionResult ListClientPolicies() => Ok(new { policies = clientPolicies.GetPolicies() });
    [HttpPut("client-policies")]
    public IActionResult SaveClientPolicies([FromBody] List<ClientVersionPolicyRule> rules)
    {
        if (rules == null) return BadRequest(new { error = "invalid_policy" });
        try
        {
            foreach (var r in rules.OrderBy(r => r.Client).ThenBy(r => r.Version)) clientPolicies.Upsert(r);
            // Remove rules not in list
            var keep = rules.Select(r => (r.Client, r.Version)).ToHashSet();
            foreach (var old in clientPolicies.GetPolicies().Where(o => !keep.Contains((o.Client, o.Version)))) clientPolicies.Remove(old.Client, old.Version);
            return ListClientPolicies();
        }
        catch (ArgumentException e) { return BadRequest(new { error = "invalid_policy", message = e.Message }); }
    }

    [HttpGet("endpoint-policies")]
    public IActionResult ListEndpointPolicies() => Ok(new { policies = endpointPolicies.GetAll() });
    [HttpPut("endpoint-policies")]
    public IActionResult SaveEndpointPolicies([FromBody] List<EndpointPolicy> rules)
    {
        if (rules == null) return BadRequest(new { error = "invalid_policy" });
        try { foreach (var r in rules) endpointPolicies.Save(r); return ListEndpointPolicies(); }
        catch (ArgumentException e) { return BadRequest(new { error = "invalid_policy", message = e.Message }); }
    }
}
