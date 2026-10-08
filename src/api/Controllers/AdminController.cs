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
        bool authed = Authenticated();
        if (Request.Query["format"] == "json")
            return authed ? new JsonResult(stats.Snapshot()) : new JsonResult(new { error = "unauthorized" }) { StatusCode = 401 };
        return Content(authed ? AdminHtml.AdminStatsHtml(stats) : AdminHtml.AdminLoginHtml(Request.Query["e"] == "1"), "text/html; charset=utf-8");
    }

    [HttpPost]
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
        return Redirect(AccessSettings.AdminPath + "?e=1");
    }
}
