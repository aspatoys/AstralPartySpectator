using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.Mvc;

namespace StandaloneSpectator.Controllers;

[ApiController]
[Route("admin666999")]
public sealed class AdminController : ControllerBase
{
    readonly AccessSettings access;
    readonly StatsCollector stats;
    public AdminController(AccessSettings access, StatsCollector stats) { this.access = access; this.stats = stats; }

    bool Authenticated() => FixedEquals(Request.Cookies[AccessSettings.AdminCookie] ?? "", access.AdminSession);
    static bool FixedEquals(string a, string b) => CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(a), Encoding.UTF8.GetBytes(b));

    [HttpGet]
    public IActionResult Get()
    {
        if (Request.Query["logout"] == "1")
        {
            Response.Cookies.Delete(AccessSettings.AdminCookie, new CookieOptions { Path = AccessSettings.AdminPath });
            return Redirect(AccessSettings.AdminPath);
        }
        if (Request.Query["format"] == "json") return Stats();
        return PhysicalFile(Path.Combine(HttpContext.RequestServices.GetRequiredService<IWebHostEnvironment>().WebRootPath,
            "admin666999", "index.html"), "text/html; charset=utf-8");
    }

    [HttpGet("api/stats")]
    public IActionResult Stats() => Authenticated()
        ? new JsonResult(stats.Snapshot())
        : new JsonResult(new { error = "unauthorized" }) { StatusCode = 401 };

    [HttpGet("api/requests")]
    public IActionResult Requests([FromQuery] string query = "", [FromQuery] string ip = "", [FromQuery] string ua = "",
        [FromQuery] string source = "all", [FromQuery] string status = "", [FromQuery] string path = "",
        [FromQuery] string method = "", [FromQuery] string sort = "time", [FromQuery] bool desc = true,
        [FromQuery] int page = 1, [FromQuery] int pageSize = 20)
    {
        if (!Authenticated()) return new JsonResult(new { error = "unauthorized" }) { StatusCode = 401 };
        try { return new JsonResult(stats.SearchRequests(query ?? "", ip ?? "", ua ?? "", source ?? "all",
            status ?? "", path ?? "", method ?? "", sort ?? "time", desc, page, pageSize)); }
        catch (ArgumentException) { return new JsonResult(new { error = "invalid_filters" }) { StatusCode = 400 }; }
    }

    [HttpPost("logout")]
    public IActionResult Logout()
    {
        Response.Cookies.Delete(AccessSettings.AdminCookie, new CookieOptions { Path = AccessSettings.AdminPath });
        return Redirect(AccessSettings.AdminPath);
    }

    [HttpPost]
    [HttpPost("login")]
    public async Task<IActionResult> Post()
    {
        if (!Request.HasFormContentType) return Redirect(AccessSettings.AdminPath);
        var form = await Request.ReadFormAsync(HttpContext.RequestAborted);
        if (FixedEquals(form["password"].ToString(), access.AdminPassword))
        {
            Response.Cookies.Append(AccessSettings.AdminCookie, access.AdminSession, new CookieOptions
            {
                HttpOnly = true, SameSite = SameSiteMode.Strict, Path = AccessSettings.AdminPath,
                Secure = Request.IsHttps, MaxAge = TimeSpan.FromHours(12)
            });
            return Redirect(AccessSettings.AdminPath);
        }
        return Redirect(AccessSettings.AdminPath + "?error=1");
    }
}
