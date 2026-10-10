using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.Mvc;
using StandaloneSpectator.Services;

namespace StandaloneSpectator.Controllers;

[ApiController]
public sealed class AdminController : ControllerBase
{
    readonly AccessSettings access;
    readonly SecurityManager security;
    readonly StatsCollector stats;

    public AdminController(AccessSettings access, SecurityManager security, StatsCollector stats)
    {
        this.access = access;
        this.security = security;
        this.stats = stats;
    }

    bool Authenticated() => FixedEquals(Request.Cookies[AccessSettings.AdminCookie] ?? "", access.AdminSession);
    static bool FixedEquals(string a, string b) => CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(a), Encoding.UTF8.GetBytes(b));

    [HttpGet("/api/stats")]
    public IActionResult Stats() => Authenticated()
        ? new JsonResult(stats.Snapshot())
        : new JsonResult(new { error = "unauthorized" }) { StatusCode = 401 };

    [HttpGet("/api/security")]
    public IActionResult SecurityStatus() => Authenticated()
        ? new JsonResult(security.GetStatusSnapshot())
        : new JsonResult(new { error = "unauthorized" }) { StatusCode = 401 };

    [HttpGet("/api/security/events")]
    public IActionResult SecurityEvents([FromQuery] int max = 100) => Authenticated()
        ? new JsonResult(security.GetIncidents(Math.Clamp(max, 10, 200)))
        : new JsonResult(new { error = "unauthorized" }) { StatusCode = 401 };

    [HttpGet("/api/security/bans")]
    public IActionResult SecurityBans() => Authenticated()
        ? new JsonResult(security.GetActiveBans())
        : new JsonResult(new { error = "unauthorized" }) { StatusCode = 401 };

    [HttpGet("/api/security/whitelist")]
    public IActionResult SecurityWhitelist() => Authenticated()
        ? new JsonResult(security.GetWhitelist())
        : new JsonResult(new { error = "unauthorized" }) { StatusCode = 401 };

    [HttpGet("/api/security/custom-ua")]
    public IActionResult CustomBlockedUas() => Authenticated()
        ? new JsonResult(security.GetCustomBlockedUas())
        : new JsonResult(new { error = "unauthorized" }) { StatusCode = 401 };

    public record SecurityConfigUpdateRequest(
        bool? rateLimitEnabled,
        int? rateLimitPerMinute,
        bool? autoJailEnabled,
        int? autoJailMinutes,
        int? autoJailThreshold,
        bool? uaFilterEnabled,
        bool? blockEmptyUa,
        bool? wafAttackDetectionEnabled,
        bool? adminLanOnly
    );

    [HttpPost("/api/security/config")]
    public IActionResult UpdateSecurityConfig([FromBody] SecurityConfigUpdateRequest request)
    {
        if (!Authenticated()) return new JsonResult(new { error = "unauthorized" }) { StatusCode = 401 };
        if (request == null) return BadRequest();
        if (request.rateLimitEnabled.HasValue) security.RateLimitEnabled = request.rateLimitEnabled.Value;
        if (request.rateLimitPerMinute.HasValue && request.rateLimitPerMinute.Value > 0) security.RateLimitPerMinute = request.rateLimitPerMinute.Value;
        if (request.autoJailEnabled.HasValue) security.AutoJailEnabled = request.autoJailEnabled.Value;
        if (request.autoJailMinutes.HasValue && request.autoJailMinutes.Value > 0) security.AutoJailMinutes = request.autoJailMinutes.Value;
        if (request.autoJailThreshold.HasValue && request.autoJailThreshold.Value > 0) security.AutoJailThreshold = request.autoJailThreshold.Value;
        if (request.uaFilterEnabled.HasValue) security.UaFilterEnabled = request.uaFilterEnabled.Value;
        if (request.blockEmptyUa.HasValue) security.BlockEmptyUa = request.blockEmptyUa.Value;
        if (request.wafAttackDetectionEnabled.HasValue) security.WafAttackDetectionEnabled = request.wafAttackDetectionEnabled.Value;
        if (request.adminLanOnly.HasValue) security.AdminLanOnly = request.adminLanOnly.Value;
        security.SaveRules();
        return new JsonResult(security.GetStatusSnapshot());
    }

    public record RateLimitUpdateRequest(bool? enabled, int? limitPerMinute);

    [HttpPost("/api/security/ratelimit")]
    public IActionResult UpdateRateLimit([FromBody] RateLimitUpdateRequest request)
    {
        if (!Authenticated()) return new JsonResult(new { error = "unauthorized" }) { StatusCode = 401 };
        if (request == null) return BadRequest();
        if (request.enabled.HasValue) security.RateLimitEnabled = request.enabled.Value;
        if (request.limitPerMinute.HasValue && request.limitPerMinute.Value > 0) security.RateLimitPerMinute = request.limitPerMinute.Value;
        security.SaveRules();
        return new JsonResult(security.GetStatusSnapshot());
    }

    public record IpBlockRequest(string ip, string? reason, int? durationHours);

    [HttpPost("/api/security/ip/block")]
    public IActionResult BlockIp([FromBody] IpBlockRequest request)
    {
        if (!Authenticated()) return new JsonResult(new { error = "unauthorized" }) { StatusCode = 401 };
        if (request == null || string.IsNullOrWhiteSpace(request.ip)) return BadRequest();
        security.AddBlacklist(request.ip, request.reason ?? "", request.durationHours ?? 0);
        return new JsonResult(security.GetActiveBans());
    }

    public record IpUnblockRequest(string ip);

    [HttpPost("/api/security/ip/unblock")]
    public IActionResult UnblockIp([FromBody] IpUnblockRequest request)
    {
        if (!Authenticated()) return new JsonResult(new { error = "unauthorized" }) { StatusCode = 401 };
        if (request == null || string.IsNullOrWhiteSpace(request.ip)) return BadRequest();
        security.RemoveBlacklist(request.ip);
        return new JsonResult(security.GetActiveBans());
    }

    public record IpWhitelistRequest(string ip, string? note);

    [HttpPost("/api/security/ip/whitelist")]
    public IActionResult AddWhitelist([FromBody] IpWhitelistRequest request)
    {
        if (!Authenticated()) return new JsonResult(new { error = "unauthorized" }) { StatusCode = 401 };
        if (request == null || string.IsNullOrWhiteSpace(request.ip)) return BadRequest();
        security.AddWhitelist(request.ip, request.note ?? "");
        return new JsonResult(security.GetWhitelist());
    }

    [HttpPost("/api/security/ip/unwhitelist")]
    public IActionResult RemoveWhitelist([FromBody] IpUnblockRequest request)
    {
        if (!Authenticated()) return new JsonResult(new { error = "unauthorized" }) { StatusCode = 401 };
        if (request == null || string.IsNullOrWhiteSpace(request.ip)) return BadRequest();
        security.RemoveWhitelist(request.ip);
        return new JsonResult(security.GetWhitelist());
    }

    public record CustomUaRequest(string keyword);

    [HttpPost("/api/security/ua/block")]
    public IActionResult BlockCustomUa([FromBody] CustomUaRequest request)
    {
        if (!Authenticated()) return new JsonResult(new { error = "unauthorized" }) { StatusCode = 401 };
        if (request == null || string.IsNullOrWhiteSpace(request.keyword)) return BadRequest();
        security.AddCustomBlockedUa(request.keyword);
        return new JsonResult(security.GetCustomBlockedUas());
    }

    [HttpPost("/api/security/ua/unblock")]
    public IActionResult UnblockCustomUa([FromBody] CustomUaRequest request)
    {
        if (!Authenticated()) return new JsonResult(new { error = "unauthorized" }) { StatusCode = 401 };
        if (request == null || string.IsNullOrWhiteSpace(request.keyword)) return BadRequest();
        security.RemoveCustomBlockedUa(request.keyword);
        return new JsonResult(security.GetCustomBlockedUas());
    }

    [HttpGet("/api/requests")]
    public IActionResult Requests([FromQuery] string query = "", [FromQuery] string ip = "", [FromQuery] string ua = "",
        [FromQuery] string source = "all", [FromQuery] string status = "", [FromQuery] string path = "",
        [FromQuery] string method = "", [FromQuery] string sort = "time", [FromQuery] bool desc = true,
        [FromQuery] int page = 1, [FromQuery] int pageSize = 20)
    {
        if (!Authenticated()) return new JsonResult(new { error = "unauthorized" }) { StatusCode = 401 };
        try
        {
            return new JsonResult(stats.SearchRequests(query ?? "", ip ?? "", ua ?? "", source ?? "all",
                status ?? "", path ?? "", method ?? "", sort ?? "time", desc, page, pageSize));
        }
        catch (ArgumentException)
        {
            return new JsonResult(new { error = "invalid_filters" }) { StatusCode = 400 };
        }
    }

    [HttpGet("/logout")]
    [HttpPost("/logout")]
    public IActionResult Logout()
    {
        Response.Cookies.Delete(AccessSettings.AdminCookie, new CookieOptions { Path = "/" });
        return Redirect("/");
    }

    [HttpGet("/login")]
    public IActionResult GetLogin() => Redirect("/");

    [HttpPost("/login")]
    public async Task<IActionResult> PostLogin()
    {
        string clientIp = StatsCollector.ClientIp(HttpContext);
        if (security.IsLoginBlocked(clientIp))
        {
            return StatusCode(429, new { error = "too_many_attempts", message = "Too many failed login attempts. Please wait." });
        }

        if (!Request.HasFormContentType) return Redirect("/");
        var form = await Request.ReadFormAsync(HttpContext.RequestAborted);
        if (FixedEquals(form["password"].ToString(), access.AdminPassword))
        {
            security.ResetLoginFailures(clientIp);
            Response.Cookies.Append(AccessSettings.AdminCookie, access.AdminSession, new CookieOptions
            {
                HttpOnly = true, SameSite = SameSiteMode.Lax, Path = "/",
                Secure = Request.IsHttps, MaxAge = TimeSpan.FromHours(12)
            });
            return Redirect("/");
        }
        security.RecordLoginFailure(clientIp);
        security.RecordIncident("login_failed", "medium", "wrong_password", clientIp, StatsCollector.IsExternal(HttpContext), "POST", "/login", Request.Headers.UserAgent.ToString(), "Admin password mismatch");
        return Redirect("/?error=1");
    }
}
