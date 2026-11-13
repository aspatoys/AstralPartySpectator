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
            ctx.Response.Headers.CacheControl = "no-store";
            ctx.Response.Headers["X-Frame-Options"] = "DENY";
            ctx.Response.Headers["X-Content-Type-Options"] = "nosniff";
            // Legacy admin endpoints are kept for one version; hint clients to migrate to /api/admin/*.
            if (ctx.Request.Path.StartsWithSegments("/api") && !ctx.Request.Path.StartsWithSegments("/api/admin"))
            {
                ctx.Response.Headers["Deprecation"] = "true";
                ctx.Response.Headers["Sunset"] = "Use /api/admin/* (overview/accounts/access-policy)";
            }
            if (ctx.Request.Path.StartsWithSegments("/auth/import"))
            {
                ctx.Response.Headers["Deprecation"] = "true";
                ctx.Response.Headers["Sunset"] = "Use /api/admin/accounts/{id}/credentials";
            }
            if (!access.AllowedHosts.Contains("*") && !access.AllowedHosts.Contains("0.0.0.0") &&
                !access.AllowedHosts.Contains(ctx.Request.Host.Host))
            { ctx.Response.StatusCode = 403; return; }

            var route = ctx.Request.Path.Value?.TrimEnd('/') ?? "";
            if (route.Contains('\\') || route.Contains(':'))
            { ctx.Response.StatusCode = 400; return; }
            bool isAdminPort = security.IsAdminPort(ctx);
            bool publicQuery = route.Equals("/query", StringComparison.OrdinalIgnoreCase) ||
                              route.Equals("/player", StringComparison.OrdinalIgnoreCase);
            bool uiConfig = route.Equals("/ui/config", StringComparison.OrdinalIgnoreCase);
            bool status = route.Equals("/status", StringComparison.OrdinalIgnoreCase);
            bool management = ctx.Request.Path.StartsWithSegments("/api") ||
                              ctx.Request.Path.StartsWithSegments("/login") ||
                              ctx.Request.Path.StartsWithSegments("/logout") ||
                              ctx.Request.Path.StartsWithSegments("/auth") ||
                              ctx.Request.Path.StartsWithSegments("/admin") ||
                              ctx.Request.Path.StartsWithSegments("/admin666999");
            if ((!isAdminPort && management) || (isAdminPort && (publicQuery || uiConfig || status)))
            { ctx.Response.StatusCode = 404; return; }

            string ip = StatsCollector.ClientIp(ctx);
            string ua = ctx.Request.Headers.UserAgent.ToString();
            bool ext = StatsCollector.IsExternal(ctx);
            if (isAdminPort && !security.CheckAdminAccess(ctx, out string adminReason))
            {
                security.RecordIncident("admin_access", "high", adminReason, ip, ext, ctx.Request.Method, ctx.Request.Path, ua, "Admin port external access blocked");
                ctx.Response.StatusCode = 403;
                await ctx.Response.WriteAsJsonAsync(new { error = "forbidden", message = "Admin console access is restricted to LAN only." });
                return;
            }
            if (isAdminPort && !HttpMethods.IsGet(ctx.Request.Method) && !HttpMethods.IsHead(ctx.Request.Method) &&
                !HttpMethods.IsOptions(ctx.Request.Method) && !HasSameOrigin(ctx.Request))
            { ctx.Response.StatusCode = 403; return; }

            bool isWhitelisted = security.IsWhitelisted(ip);
            if (!isWhitelisted)
            {
                if (!security.CheckIpAccess(ip, out string reason, out int retrySec))
                {
                    security.RecordIncident("ip_blocked", "high", reason, ip, ext, ctx.Request.Method, ctx.Request.Path, ua, "");
                    if (retrySec > 0) ctx.Response.Headers.RetryAfter = retrySec.ToString();
                    ctx.Response.StatusCode = 403;
                    await ctx.Response.WriteAsJsonAsync(new { error = "forbidden", message = "Access blocked by IP security policy." });
                    return;
                }
                if (security.CheckMaliciousUa(ua, out string uaReason))
                {
                    security.RecordIncident("malicious_ua", "medium", uaReason, ip, ext, ctx.Request.Method, ctx.Request.Path, ua, "");
                    ctx.Response.StatusCode = 403;
                    await ctx.Response.WriteAsJsonAsync(new { error = "forbidden", message = "Access blocked by User-Agent security policy." });
                    return;
                }
                if (publicQuery)
                {
                    if (!security.TryAdmitRateLimit(ip, ua, out int remaining, out int limit, out int retryAfter))
                    {
                        security.RecordIncident("rate_limit", "medium", "rate_limit_exceeded", ip, ext, ctx.Request.Method, ctx.Request.Path, ua, $"Limit: {limit}/min");
                        ctx.Response.Headers.RetryAfter = retryAfter.ToString();
                        ctx.Response.Headers["X-RateLimit-Limit"] = limit.ToString();
                        ctx.Response.Headers["X-RateLimit-Remaining"] = "0";
                        ctx.Response.Headers["X-RateLimit-Reset"] = retryAfter.ToString();
                        ctx.Response.StatusCode = 429;
                        await ctx.Response.WriteAsJsonAsync(new { error = "rate_limited", message = "Too many requests. Please slow down." });
                        return;
                    }
                    if (security.RateLimitEnabled)
                    {
                        ctx.Response.Headers["X-RateLimit-Limit"] = limit.ToString();
                        ctx.Response.Headers["X-RateLimit-Remaining"] = remaining.ToString();
                    }
                }
            }

            if (!isAdminPort)
            {
                bool uiFile = route.Length == 0 || route.Equals("/index.html", StringComparison.OrdinalIgnoreCase) ||
                              ctx.Request.Path.StartsWithSegments("/assets") ||
                              route.Equals("/favicon.svg", StringComparison.OrdinalIgnoreCase) || route.Equals("/favicon.ico", StringComparison.OrdinalIgnoreCase);
                if (uiConfig && (ctx.Request.Headers["X-Spectator-UI"] != "1" || ctx.Request.Headers["Sec-Fetch-Site"] == "cross-site"))
                { ctx.Response.StatusCode = 403; return; }
                if (!uiFile && !uiConfig && !route.Equals("/health", StringComparison.OrdinalIgnoreCase) && !publicQuery &&
                    !CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(ctx.Request.Headers.Authorization.ToString()),
                        Encoding.UTF8.GetBytes("Bearer " + access.Token)))
                {
                    ctx.Response.StatusCode = 401;
                    await ctx.Response.WriteAsJsonAsync(new { error = "unauthorized" });
                    return;
                }
            }

            // Do not read or retain arbitrary request bodies, credentials or search payloads.
            // Admission checks precede buffering so rejected traffic cannot force body reads.
            requestContent = await RequestAudit.CaptureAsync(ctx.Request);
            if (!isWhitelisted && security.CheckWafAttack(ctx.Request.Path + ctx.Request.QueryString.Value, requestContent, out string attackType, out _))
            {
                security.RecordIncident("waf_attack", "high", attackType, ip, ext, ctx.Request.Method, ctx.Request.Path, ua, "Payload omitted");
                ctx.Response.StatusCode = 400;
                await ctx.Response.WriteAsJsonAsync(new { error = "bad_request", message = "Request payload rejected by WAF security policy." });
                return;
            }
            if (publicQuery && (HttpMethods.IsGet(ctx.Request.Method) || HttpMethods.IsPost(ctx.Request.Method)))
            {
                var identity = ModClientIdentity.Parse(ua);
                var decision = ctx.RequestServices.GetRequiredService<ClientVersionPolicyService>().Evaluate(identity, ip);
                if (decision.Rule is { } rule)
                {
                    if (rule.UpgradeMessage.Length > 0) ctx.Response.Headers["X-Spectator-Upgrade-Message"] = Uri.EscapeDataString(rule.UpgradeMessage);
                    if (rule.LatestVersion.Length > 0) ctx.Response.Headers["X-Spectator-Latest-Version"] = rule.LatestVersion;
                    if (rule.UpgradeUrl.Length > 0) ctx.Response.Headers["X-Spectator-Upgrade-Url"] = Uri.EscapeDataString(rule.UpgradeUrl);
                }
                if (!decision.Allowed)
                {
                    ctx.Response.StatusCode = decision.StatusCode;
                    if (decision.RetryAfterSeconds > 0) ctx.Response.Headers.RetryAfter = decision.RetryAfterSeconds.ToString();
                    await ctx.Response.WriteAsJsonAsync(new { error = decision.Error, message = decision.Message,
                        client = identity.Client, version = identity.Version, upgradeMessage = decision.Rule?.UpgradeMessage,
                        latestVersion = decision.Rule?.LatestVersion, upgradeUrl = decision.Rule?.UpgradeUrl });
                    return;
                }
            }
            await next(ctx);
        }
        catch (OperationCanceledException) { if (!ctx.Response.HasStarted) ctx.Response.StatusCode = 408; }
        catch (Exception e)
        {
            log($"request failed path={ctx.Request.Path} type={e.GetType().Name} officialError={(e as OfficialRpcException)?.Code.ToString() ?? "none"}");
            var code = e is BadHttpRequestException bad ? bad.StatusCode :
                e is ArgumentException or JsonException or FormatException ? 400 : e is TimeoutException ? 504 :
                e is UnsupportedResourceVersionException or AccountUnavailableException ? 409 : e is InvalidOperationException ? 409 : 503;
            if (!ctx.Response.HasStarted)
            {
                short? serverError = e is OfficialRpcException rpc ? rpc.Code : null;
                if (e is AccountUnavailableException unavailable && unavailable.RetryAfter is { } retry)
                {
                    int seconds = (int)Math.Max(1, Math.Min(300, Math.Ceiling(retry.TotalSeconds)));
                    ctx.Response.Headers.RetryAfter = seconds.ToString();
                }
                ctx.Response.StatusCode = code;
                await ctx.Response.WriteAsJsonAsync(new
                {
                    error = ErrorCode(e),
                    message = ErrorMessage(e, serverError),
                    category = e.GetType().Name, serverError, serverMessage = ServerErrorMessages.ServerErrorMessage(serverError)
                });
            }
        }
        finally { stats.Record(ctx, ctx.Response.StatusCode, requestContent); }
    }

    static string ErrorCode(Exception e) => e switch
    {
        UnsupportedResourceVersionException => "resource_version_unsupported",
        AccountUnavailableException unavailable => unavailable.Reason,
        QueryBusyException => "query_busy",
        TimeoutException => "operation_timeout",
        OfficialRpcException => "server_rejected",
        _ => "operation_failed"
    };

    static string ErrorMessage(Exception e, short? serverError) => e switch
    {
        UnsupportedResourceVersionException version =>
            $"服务端资源版本已更新（{version.ServerVersion1}.{version.ServerVersion2}），请重新导出账号凭据。",
        AccountUnavailableException unavailable => unavailable.Reason switch
        {
            "no_credentials" => "尚未配置可用的账号凭据。",
            "accounts_disabled" => "所有账号均已停用。",
            "accounts_cooling_down" => "所有账号暂时冷却中，请稍后重试。",
            "accounts_busy" => "所有账号正在处理其它查询，请稍后重试。",
            _ => "暂时没有可用账号，请稍后重试。"
        },
        TimeoutException => "查询超时，请稍后重试。",
        QueryBusyException => "查询并发已满，请稍后重试。",
        _ => ServerErrorMessages.ServerErrorMessage(serverError) ?? "查询失败，请稍后重试。"
    };

    static bool HasSameOrigin(HttpRequest request)
    {
        if (request.Headers["Sec-Fetch-Site"] == "cross-site") return false;
        if (!request.Headers.TryGetValue("Origin", out var origin)) return true; // Non-browser API clients still require authentication.
        return Uri.TryCreate(origin.ToString(), UriKind.Absolute, out var uri) &&
            string.Equals(uri.GetLeftPart(UriPartial.Authority), $"{request.Scheme}://{request.Host}", StringComparison.OrdinalIgnoreCase);
    }
}
