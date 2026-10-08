using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace StandaloneSpectator;

public sealed class ApiRequestMiddleware
{
    readonly RequestDelegate next;
    readonly AccessSettings access;
    readonly StatsCollector stats;
    readonly Action<string> log;

    public ApiRequestMiddleware(RequestDelegate next, AccessSettings access, StatsCollector stats, Action<string> log)
    {
        this.next = next;
        this.access = access;
        this.stats = stats;
        this.log = log;
    }

    public async Task InvokeAsync(HttpContext ctx)
    {
        try
        {
            ctx.Response.Headers.CacheControl = "no-store";
            ctx.Response.Headers["X-Frame-Options"] = "DENY";
            ctx.Response.Headers["X-Content-Type-Options"] = "nosniff";
            if (!access.AllowedHosts.Contains("*") && !access.AllowedHosts.Contains("0.0.0.0") &&
                !access.AllowedHosts.Contains(ctx.Request.Host.Host))
            { ctx.Response.StatusCode = 403; return; }

            bool uiFile = ctx.Request.Path == "/" || ctx.Request.Path.StartsWithSegments("/assets") || ctx.Request.Path == "/favicon.svg" || ctx.Request.Path == "/favicon.ico";
            bool uiConfig = ctx.Request.Path == "/ui/config";
            bool publicQuery = ctx.Request.Path == "/query";
            bool adminPage = ctx.Request.Path.StartsWithSegments(AccessSettings.AdminPath);
            if (uiConfig && (ctx.Request.Headers["X-Spectator-UI"] != "1" || ctx.Request.Headers["Sec-Fetch-Site"] == "cross-site"))
            { ctx.Response.StatusCode = 403; return; }
            if (adminPage && StatsCollector.IsExternal(ctx)) { ctx.Response.Redirect("/"); return; }
            if (!uiFile && !uiConfig && !adminPage && ctx.Request.Path != "/health" && !publicQuery &&
                !CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(ctx.Request.Headers.Authorization.ToString()),
                    Encoding.UTF8.GetBytes("Bearer " + access.Token)))
            {
                ctx.Response.StatusCode = 401;
                await ctx.Response.WriteAsJsonAsync(new { error = "unauthorized" });
                return;
            }
            try { await next(ctx); }
            catch (OperationCanceledException) { if (!ctx.Response.HasStarted) ctx.Response.StatusCode = 408; }
            catch (Exception e)
            {
                log($"request failed path={ctx.Request.Path} type={e.GetType().Name} officialError={(e as OfficialRpcException)?.Code.ToString() ?? "none"}");
                // Never serialize exceptions or raw protocol payload: authentication may contain secrets.
                var code = e is ArgumentException or JsonException or FormatException ? 400 : e is TimeoutException ? 504 : e is InvalidOperationException ? 409 : 503;
                if (!ctx.Response.HasStarted)
                {
                    short? serverError = e is OfficialRpcException rpc ? rpc.Code : null;
                    ctx.Response.StatusCode = code;
                    await ctx.Response.WriteAsJsonAsync(new
                    {
                        error = e is TimeoutException ? "operation_timeout" : "operation_failed",
                        category = e.GetType().Name, serverError, serverMessage = ServerErrorMessages.ServerErrorMessage(serverError)
                    });
                }
            }
        }
        finally { stats.Record(ctx, ctx.Response.StatusCode); }
    }
}
