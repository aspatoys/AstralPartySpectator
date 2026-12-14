using System.Net;
using System.Text.Json;
using Microsoft.Extensions.Options;
using Spectator.Api.Services;
using Spectator.Shared;
using Spectator.Shared.Analytics;
using Spectator.Shared.Models;
using Spectator.Shared.Storage;

namespace Spectator.Api.Middleware;

/// <summary>
/// Lightweight, focused public request protection:
/// 1. Isolates /internal/* to private/loopback callers (and optional shared token).
/// 2. Enforces IP blacklist/whitelist, scanner/empty UA check, and per-IP sliding rate limit.
/// 3. Applies endpoint/page switches (SiteGate) and client version policies (with X-Spectator-Upgrade-* headers).
/// </summary>
public sealed class PublicProtectionMiddleware(RequestDelegate next, IOptions<SpectatorOptions> options)
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);
    private readonly SpectatorOptions opts = options.Value;

    public async Task InvokeAsync(HttpContext context, PolicyCacheService policies)
    {
        var path = context.Request.Path.Value ?? "/";

        // 1. Protect internal control endpoints from public exposure
        if (path.StartsWith("/internal", StringComparison.OrdinalIgnoreCase))
        {
            if (!IsAllowedInternalCaller(context))
            {
                context.Response.StatusCode = StatusCodes.Status404NotFound;
                return;
            }
            await next(context);
            return;
        }

        // Skip health checks, static assets, and SSR loopback calls
        if (path.Equals("/health", StringComparison.OrdinalIgnoreCase) ||
            path.StartsWith("/_next/static", StringComparison.OrdinalIgnoreCase) ||
            path.StartsWith("/assets/", StringComparison.OrdinalIgnoreCase) ||
            context.Request.Headers.ContainsKey(AnalyticsRegistration.SsrHeaderName))
        {
            await next(context);
            return;
        }

        var clientIp = ServiceDefaults.GetClientIp(context);
        var whitelisted = policies.IsWhitelisted(clientIp);

        // 2. IP Ban check
        if (!whitelisted && policies.TryGetBan(clientIp, out var ban))
        {
            policies.RecordIpHit(clientIp);
            AnalyticsRegistration.SetResultContext(context, "blocked");
            await WriteJsonAsync(context, StatusCodes.Status403Forbidden,
                new QueryErrorResponse("ip_blocked", string.IsNullOrEmpty(ban?.Reason) ? "当前 IP 已被禁止访问。" : $"当前 IP 已被禁止访问：{ban.Reason}"));
            return;
        }

        // 3. UA check
        var ua = context.Request.Headers.UserAgent.ToString();
        if (!whitelisted && policies.IsBlockedUa(ua, out var uaReason))
        {
            AnalyticsRegistration.SetResultContext(context, "blocked");
            await WriteJsonAsync(context, StatusCodes.Status403Forbidden,
                new QueryErrorResponse(uaReason, "请求被拒绝：请提供有效的 User-Agent。"));
            return;
        }

        // 4. Per-IP sliding rate limit
        if (!policies.CheckIpRateLimit(clientIp, out int ipRetryAfter))
        {
            context.Response.Headers.RetryAfter = ipRetryAfter.ToString();
            AnalyticsRegistration.SetResultContext(context, "rate_limited");
            await WriteJsonAsync(context, StatusCodes.Status429TooManyRequests,
                new QueryErrorResponse("rate_limited", "请求过于频繁，请稍后重试。"));
            return;
        }

        // 5. Client version policy (applies even to whitelisted IPs on /query, preserving HandViewerMod contract)
        var identity = ModClientIdentity.Parse(ua);
        var clientPolicy = policies.GetClientPolicy(identity.Client, identity.Version);
        if (clientPolicy is not null)
        {
            if (clientPolicy.Blocked)
            {
                AnalyticsRegistration.SetResultContext(context, "blocked");
                await WriteJsonAsync(context, StatusCodes.Status403Forbidden, new QueryErrorResponse(
                    Error: "client_version_blocked",
                    Message: clientPolicy.UpgradeMessage ?? "当前客户端版本已停用，请升级后重试。",
                    Client: clientPolicy.Client,
                    Version: clientPolicy.Version,
                    UpgradeMessage: clientPolicy.UpgradeMessage,
                    LatestVersion: clientPolicy.LatestVersion,
                    UpgradeUrl: clientPolicy.UpgradeUrl));
                return;
            }

            if (clientPolicy.RateLimitPerMinute.HasValue &&
                !policies.CheckClientVersionRateLimit(clientIp, clientPolicy.Client, clientPolicy.Version,
                    clientPolicy.RateLimitPerMinute.Value, out int verRetryAfter))
            {
                context.Response.Headers.RetryAfter = verRetryAfter.ToString();
                AnalyticsRegistration.SetResultContext(context, "rate_limited");
                await WriteJsonAsync(context, StatusCodes.Status429TooManyRequests, new QueryErrorResponse(
                    Error: "client_version_rate_limited",
                    Message: clientPolicy.UpgradeMessage ?? "当前客户端版本请求频率超限，请稍后重试。",
                    Client: clientPolicy.Client,
                    Version: clientPolicy.Version,
                    UpgradeMessage: clientPolicy.UpgradeMessage,
                    LatestVersion: clientPolicy.LatestVersion,
                    UpgradeUrl: clientPolicy.UpgradeUrl));
                return;
            }

            // Non-blocking upgrade hint headers
            if (!string.IsNullOrEmpty(clientPolicy.UpgradeMessage))
                context.Response.Headers["X-Spectator-Upgrade-Message"] = Uri.EscapeDataString(clientPolicy.UpgradeMessage);
            if (!string.IsNullOrEmpty(clientPolicy.LatestVersion))
                context.Response.Headers["X-Spectator-Latest-Version"] = clientPolicy.LatestVersion;
            if (!string.IsNullOrEmpty(clientPolicy.UpgradeUrl))
                context.Response.Headers["X-Spectator-Upgrade-Url"] = Uri.EscapeDataString(clientPolicy.UpgradeUrl);
        }

        // 6. Endpoint & Page switches (SiteGate)
        var disabled = policies.GetDisabledEndpoint(context.Request.Method, path);
        if (disabled is not null)
        {
            AnalyticsRegistration.SetResultContext(context, "disabled");
            if (disabled.Key.StartsWith("page:", StringComparison.OrdinalIgnoreCase))
            {
                context.Response.StatusCode = disabled.StatusCode;
                context.Response.ContentType = "text/html; charset=utf-8";
                await context.Response.WriteAsync(BuildMaintenanceHtml(disabled.StatusCode, disabled.Message));
            }
            else
            {
                await WriteJsonAsync(context, disabled.StatusCode,
                    new QueryErrorResponse("endpoint_disabled", disabled.Message));
            }
            return;
        }

        await next(context);
    }

    private bool IsAllowedInternalCaller(HttpContext context)
    {
        if (!string.IsNullOrEmpty(opts.InternalApiSecret))
        {
            var supplied = context.Request.Headers["X-Spectator-Internal"].ToString();
            if (!string.Equals(supplied, opts.InternalApiSecret, StringComparison.Ordinal))
                return false;
        }

        var remote = context.Connection.RemoteIpAddress;
        if (remote is null) return false;
        if (remote.IsIPv4MappedToIPv6) remote = remote.MapToIPv4();
        if (IPAddress.IsLoopback(remote)) return true;

        var bytes = remote.GetAddressBytes();
        if (bytes.Length == 4)
        {
            // RFC 1918 private networks (Docker internal bridge network)
            return bytes[0] == 10
                || (bytes[0] == 172 && bytes[1] is >= 16 and <= 31)
                || (bytes[0] == 192 && bytes[1] == 168);
        }
        return remote.IsIPv6LinkLocal || remote.IsIPv6SiteLocal;
    }

    private static Task WriteJsonAsync(HttpContext context, int statusCode, QueryErrorResponse body)
    {
        context.Response.StatusCode = statusCode;
        context.Response.ContentType = "application/json; charset=utf-8";
        return context.Response.WriteAsync(JsonSerializer.Serialize(body, JsonOptions));
    }

    private static string BuildMaintenanceHtml(int statusCode, string bodyHtml) => $$"""
        <!doctype html>
        <html lang="zh-CN">
        <head>
          <meta charset="utf-8" />
          <meta name="viewport" content="width=device-width, initial-scale=1" />
          <title>服务维护中 ({{statusCode}})</title>
          <style>
            body{margin:0;min-height:100vh;display:grid;place-items:center;background:#09090b;color:#f4f4f5;font-family:system-ui,-apple-system,sans-serif;padding:24px;}
            main{max-width:520px;width:100%;background:#18181b;border:1px solid #27272a;border-radius:16px;padding:28px;line-height:1.6;}
            h3{margin:0 0 12px;font-size:20px;}
            p{margin:0;color:#a1a1aa;}
          </style>
        </head>
        <body><main>{{bodyHtml}}</main></body>
        </html>
        """;
}
