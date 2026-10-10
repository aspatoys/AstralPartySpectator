using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using StandaloneSpectator.Services;

namespace StandaloneSpectator;

public sealed class ApiRequestMiddleware
{
    readonly RequestDelegate next;
    readonly AccessSettings access;
    readonly SecurityManager security;
    readonly StatsCollector stats;
    readonly Action<string> log;

    public ApiRequestMiddleware(RequestDelegate next, AccessSettings access, SecurityManager security, StatsCollector stats, Action<string> log)
    {
        this.next = next;
        this.access = access;
        this.security = security;
        this.stats = stats;
        this.log = log;
    }

    public async Task InvokeAsync(HttpContext ctx)
    {
        string requestContent = string.Empty;
        try
        {
            if (ctx.Request.QueryString.HasValue && !string.IsNullOrWhiteSpace(ctx.Request.QueryString.Value))
            {
                requestContent = ctx.Request.QueryString.Value;
            }

            if (ctx.Request.ContentLength is > 0 and < 65536)
            {
                ctx.Request.EnableBuffering();
                ctx.Request.Body.Position = 0;
                using var reader = new StreamReader(ctx.Request.Body, Encoding.UTF8, detectEncodingFromByteOrderMarks: false, bufferSize: 1024, leaveOpen: true);
                var body = await reader.ReadToEndAsync();
                ctx.Request.Body.Position = 0;

                if (ctx.Request.Path.Value?.Contains("login", StringComparison.OrdinalIgnoreCase) == true)
                {
                    body = "[REDACTED]";
                }

                if (!string.IsNullOrWhiteSpace(body))
                {
                    requestContent = string.IsNullOrEmpty(requestContent) ? $"Body: {body}" : $"{requestContent} | Body: {body}";
                }
            }
        }
        catch { }

        try
        {
            ctx.Response.Headers.CacheControl = "no-store";
            ctx.Response.Headers["X-Frame-Options"] = "DENY";
            ctx.Response.Headers["X-Content-Type-Options"] = "nosniff";
            if (!access.AllowedHosts.Contains("*") && !access.AllowedHosts.Contains("0.0.0.0") &&
                !access.AllowedHosts.Contains(ctx.Request.Host.Host))
            { ctx.Response.StatusCode = 403; return; }

            bool isAdminPort = security.IsAdminPort(ctx);
            bool publicQuery = ctx.Request.Path == "/query";

            bool isManagementEndpoint = ctx.Request.Path.StartsWithSegments("/api/stats") ||
                                        ctx.Request.Path.StartsWithSegments("/api/requests") ||
                                        ctx.Request.Path.StartsWithSegments("/api/security") ||
                                        ctx.Request.Path.StartsWithSegments("/login") ||
                                        ctx.Request.Path.StartsWithSegments("/logout") ||
                                        ctx.Request.Path.StartsWithSegments("/auth") ||
                                        ctx.Request.Path.StartsWithSegments("/admin") ||
                                        ctx.Request.Path.StartsWithSegments("/admin666999");

            // Port Isolation: Admin/Management endpoints NEVER exist on public port
            if (!isAdminPort && isManagementEndpoint)
            {
                ctx.Response.StatusCode = 404;
                return;
            }

            // Port Isolation: Public query endpoints NEVER exist on admin port
            if (isAdminPort && publicQuery)
            {
                ctx.Response.StatusCode = 404;
                return;
            }

            // Port Isolation: Web UI internal config endpoints not needed on admin port
            if (isAdminPort && (ctx.Request.Path == "/ui/config" || ctx.Request.Path == "/status"))
            {
                ctx.Response.StatusCode = 404;
                return;
            }

            string ip = StatsCollector.ClientIp(ctx);
            string ua = ctx.Request.Headers.UserAgent.ToString();
            bool ext = StatsCollector.IsExternal(ctx);

            // 1. Admin Port LAN-Only Check
            if (isAdminPort && !security.CheckAdminAccess(ctx, out string adminReason))
            {
                security.RecordIncident("admin_access", "high", adminReason, ip, ext, ctx.Request.Method, ctx.Request.Path, ua, "Admin port external access blocked");
                log($"[security] blocked external access to admin port from {ip}");
                ctx.Response.StatusCode = 403;
                await ctx.Response.WriteAsJsonAsync(new { error = "forbidden", message = "Admin console access is restricted to LAN only." });
                return;
            }

            // 2. IP Whitelist bypass (whitelisted IPs bypass Blacklist, Auto-Jail, WAF, UA filtering, and Rate Limiting)
            bool isWhitelisted = security.IsWhitelisted(ip);

            if (!isWhitelisted)
            {
                // 3. IP Blacklist & Auto-Jail Check
                if (!security.CheckIpAccess(ip, out string ipBanReason, out int retrySec))
                {
                    security.RecordIncident("ip_blocked", "high", ipBanReason, ip, ext, ctx.Request.Method, ctx.Request.Path, ua, "");
                    log($"[security] blocked IP {ip}: reason={ipBanReason}");
                    if (retrySec > 0) ctx.Response.Headers["Retry-After"] = retrySec.ToString();
                    ctx.Response.StatusCode = 403;
                    await ctx.Response.WriteAsJsonAsync(new { error = "forbidden", message = $"Access blocked by IP security policy ({ipBanReason})." });
                    return;
                }

                // 4. WAF Attack Payload Detection (SQLi, Traversal, XSS, RCE probe)
                if (security.CheckWafAttack(ctx.Request.QueryString.Value, requestContent, out string attackType, out string attackSnippet))
                {
                    security.RecordIncident("waf_attack", "high", attackType, ip, ext, ctx.Request.Method, ctx.Request.Path, ua, $"Snippet: {attackSnippet}");
                    log($"[security] WAF blocked {attackType} from {ip}: '{attackSnippet}'");
                    ctx.Response.StatusCode = 400;
                    await ctx.Response.WriteAsJsonAsync(new { error = "bad_request", message = "Request payload rejected by WAF security policy." });
                    return;
                }

                // 5. Malicious User-Agent filtering (always trusts AstralParty.Toys Mod)
                if (security.CheckMaliciousUa(ua, out string uaReason))
                {
                    security.RecordIncident("malicious_ua", "medium", uaReason, ip, ext, ctx.Request.Method, ctx.Request.Path, ua, "");
                    log($"[security] blocked UA from {ip}: '{ua}' reason={uaReason}");
                    ctx.Response.StatusCode = 403;
                    await ctx.Response.WriteAsJsonAsync(new { error = "forbidden", message = "Access blocked by User-Agent security policy." });
                    return;
                }

                // 6. Rate limiting (default disabled; configurable via env/dashboard)
                if (publicQuery)
                {
                    if (!security.TryAdmitRateLimit(ip, ua, out int remaining, out int limit, out int retryAfter))
                    {
                        security.RecordIncident("rate_limit", "medium", "rate_limit_exceeded", ip, ext, ctx.Request.Method, ctx.Request.Path, ua, $"Limit: {limit}/min");
                        ctx.Response.Headers["Retry-After"] = retryAfter.ToString();
                        ctx.Response.Headers["X-RateLimit-Limit"] = limit.ToString();
                        ctx.Response.Headers["X-RateLimit-Remaining"] = "0";
                        ctx.Response.Headers["X-RateLimit-Reset"] = retryAfter.ToString();
                        ctx.Response.StatusCode = 429;
                        await ctx.Response.WriteAsJsonAsync(new { error = "rate_limited", message = "Too many requests. Please slow down." });
                        return;
                    }
                    else if (security.RateLimitEnabled)
                    {
                        ctx.Response.Headers["X-RateLimit-Limit"] = limit.ToString();
                        ctx.Response.Headers["X-RateLimit-Remaining"] = remaining.ToString();
                    }
                }
            }

            if (!isAdminPort)
            {
                bool uiFile = ctx.Request.Path == "/" || ctx.Request.Path.StartsWithSegments("/assets") || ctx.Request.Path == "/favicon.svg" || ctx.Request.Path == "/favicon.ico";
                bool uiConfig = ctx.Request.Path == "/ui/config";

                if (uiConfig && (ctx.Request.Headers["X-Spectator-UI"] != "1" || ctx.Request.Headers["Sec-Fetch-Site"] == "cross-site"))
                { ctx.Response.StatusCode = 403; return; }

                if (!uiFile && !uiConfig && ctx.Request.Path != "/health" && !publicQuery &&
                    !CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(ctx.Request.Headers.Authorization.ToString()),
                        Encoding.UTF8.GetBytes("Bearer " + access.Token)))
                {
                    ctx.Response.StatusCode = 401;
                    await ctx.Response.WriteAsJsonAsync(new { error = "unauthorized" });
                    return;
                }
            }

            try { await next(ctx); }
            catch (OperationCanceledException) { if (!ctx.Response.HasStarted) ctx.Response.StatusCode = 408; }
            catch (Exception e)
            {
                log($"request failed path={ctx.Request.Path} type={e.GetType().Name} officialError={(e as OfficialRpcException)?.Code.ToString() ?? "none"}");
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
        finally { stats.Record(ctx, ctx.Response.StatusCode, requestContent); }
    }
}
