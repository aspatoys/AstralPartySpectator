using System.Text.Json;
using Microsoft.AspNetCore.Mvc;
using Spectator.Api.Engine;
using Spectator.Api.Services;
using Spectator.Shared.Analytics;
using Spectator.Shared.Models;

namespace Spectator.Api.Controllers;

[ApiController]
[Tags("Spectator Query")]
public sealed class QueryController(QueryService queryService) : ControllerBase
{
    public sealed record WatchCodeRequest(string WatchCode, string? Region = null);

    /// <summary>Query official PVE room hands by watch code (GET). Optional region: cn/china (default) or int/abroad.</summary>
    [HttpGet("/query")]
    [HttpGet("/api/query")]
    [ProducesResponseType<SpectatorSnapshotDto>(StatusCodes.Status200OK)]
    [ProducesResponseType<QueryErrorResponse>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<QueryErrorResponse>(StatusCodes.Status409Conflict)]
    [ProducesResponseType<QueryErrorResponse>(StatusCodes.Status429TooManyRequests)]
    [ProducesResponseType<QueryErrorResponse>(StatusCodes.Status503ServiceUnavailable)]
    [ProducesResponseType<QueryErrorResponse>(StatusCodes.Status504GatewayTimeout)]
    public Task<IActionResult> QueryByGet(
        [FromQuery(Name = "id")] string? id,
        [FromQuery(Name = "region")] string? region = null) =>
        ExecuteAsync(id ?? "", region);

    /// <summary>Query official PVE room hands by watch code (POST JSON).</summary>
    [HttpPost("/query")]
    [HttpPost("/api/query")]
    [ProducesResponseType<SpectatorSnapshotDto>(StatusCodes.Status200OK)]
    [ProducesResponseType<QueryErrorResponse>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<QueryErrorResponse>(StatusCodes.Status409Conflict)]
    [ProducesResponseType<QueryErrorResponse>(StatusCodes.Status429TooManyRequests)]
    [ProducesResponseType<QueryErrorResponse>(StatusCodes.Status503ServiceUnavailable)]
    [ProducesResponseType<QueryErrorResponse>(StatusCodes.Status504GatewayTimeout)]
    public async Task<IActionResult> QueryByPost()
    {
        string code = "";
        string? region = null;
        bool hasWatchCode = false;
        try
        {
            using var doc = await JsonDocument.ParseAsync(
                Request.Body,
                new JsonDocumentOptions { MaxDepth = 4 },
                HttpContext.RequestAborted);
            if (doc.RootElement.ValueKind != JsonValueKind.Object)
                return BadWatchCode("请求体必须为 JSON 对象。");
            foreach (var prop in doc.RootElement.EnumerateObject())
            {
                if (prop.Name == "watchCode")
                {
                    if (prop.Value.ValueKind != JsonValueKind.String)
                        return BadWatchCode("请求体格式必须为 {\"watchCode\":\"...\",\"region\":\"cn|int\"}。");
                    code = prop.Value.GetString() ?? "";
                    hasWatchCode = true;
                }
                else if (prop.Name == "region")
                {
                    if (prop.Value.ValueKind is not (JsonValueKind.String or JsonValueKind.Null))
                        return BadRegion("region 字段必须为字符串（cn/china 或 int/abroad）。");
                    region = prop.Value.ValueKind == JsonValueKind.Null ? null : prop.Value.GetString();
                }
                else
                {
                    return BadWatchCode("请求体仅支持 watchCode 与可选的 region 字段。");
                }
            }
            if (!hasWatchCode)
                return BadWatchCode("请求体格式必须为 {\"watchCode\":\"...\"}。");
        }
        catch (JsonException)
        {
            return BadWatchCode("无效的 JSON 请求体。");
        }

        return await ExecuteAsync(code, region);
    }

    private async Task<IActionResult> ExecuteAsync(string rawCode, string? rawRegion)
    {
        if (string.IsNullOrWhiteSpace(rawCode) || rawCode.Length > 128 || rawCode.Any(char.IsControl) || rawCode != rawCode.Trim())
            return BadWatchCode("观战码缺失或格式无效。");
        if (!SpectatorRegion.TryNormalizeQuery(rawRegion, out var region))
            return BadRegion("无效的区服参数，仅支持 cn/china（国服）或 int/abroad（国际服）。");

        AnalyticsRegistration.SetResultContext(HttpContext, "pending", rawCode);

        try
        {
            var result = await queryService.QueryWatchCodeAsync(rawCode, region, HttpContext.RequestAborted);
            AnalyticsRegistration.SetResultContext(HttpContext, result.FromCache ? "cache_hit" : "ok", rawCode);
            Response.Headers["X-Spectator-Cache"] = result.FromCache ? "HIT" : "MISS";
            Response.Headers["X-Spectator-Region"] = region;
            return Ok(result.Snapshot);
        }
        catch (QueryBusyException)
        {
            Response.Headers.RetryAfter = "2";
            AnalyticsRegistration.SetResultContext(HttpContext, "busy", rawCode);
            return StatusCode(StatusCodes.Status503ServiceUnavailable,
                new QueryErrorResponse("query_busy", "当前查询队列已满，请稍后重试。"));
        }
        catch (UnsupportedSpectatorModeException)
        {
            AnalyticsRegistration.SetResultContext(HttpContext, "unsupported_mode", rawCode);
            return Conflict(new QueryErrorResponse("unsupported_mode", "仅支持官方多人 PVE 观战房间。"));
        }
        catch (UnsupportedResourceVersionException v)
        {
            AnalyticsRegistration.SetResultContext(HttpContext, "version_mismatch", rawCode);
            return Conflict(new QueryErrorResponse(
                Error: "resource_version_unsupported",
                Message: $"服务端资源版本（{v.ServerVersion1}.{v.ServerVersion2}）已高于当前凭据版本（{v.AcceptedVersion1}.{v.AcceptedVersion2}），请联系管理员同步版本或重新导出凭据。",
                Category: nameof(UnsupportedResourceVersionException)));
        }
        catch (CredentialExpiredException)
        {
            AnalyticsRegistration.SetResultContext(HttpContext, "account_error", rawCode);
            var regionName = SpectatorRegion.DisplayName(region);
            return Conflict(new QueryErrorResponse(
                Error: "credentials_expired",
                Message: $"{regionName}官方查询账号凭据已过期，请联系管理员重新导出凭据。",
                Category: nameof(CredentialExpiredException)));
        }
        catch (AccountUnavailableException acc)
        {
            if (acc.RetryAfter is { TotalSeconds: > 0 } ra)
                Response.Headers.RetryAfter = Math.Max(1, (int)Math.Ceiling(ra.TotalSeconds)).ToString();
            AnalyticsRegistration.SetResultContext(HttpContext, "account_error", rawCode);
            var regionName = SpectatorRegion.DisplayName(region);
            var msg = acc.Reason switch
            {
                "no_credentials" => $"服务端尚未配置可用的{regionName}账号凭据。",
                "accounts_disabled" => $"所有{regionName}官方查询账号当前已被停用。",
                "credentials_expired" => $"所有{regionName}官方查询账号凭据均已过期，请联系管理员重新导出凭据。",
                "accounts_cooling_down" => $"所有{regionName}查询账号正在冷却中，请稍后重试。",
                _ => $"所有{regionName}查询账号正忙，请稍后重试。",
            };
            return Conflict(new QueryErrorResponse(acc.Reason, msg));
        }
        catch (OfficialRpcException rpc)
        {
            var serverMessage = ServerErrorMessages.Describe(rpc.Code);
            var cat = rpc.Code is 11001 or 11079 or 11080 or 11081 or 11082 or 11083
                ? "room_invalid"
                : "server_rejected";
            AnalyticsRegistration.SetResultContext(HttpContext, cat, rawCode, rpc.Code);
            return Conflict(new QueryErrorResponse(
                Error: "server_rejected",
                Message: serverMessage ?? "官方服务器拒绝了本次观战请求。",
                Category: nameof(OfficialRpcException),
                ServerError: rpc.Code,
                ServerMessage: serverMessage));
        }
        catch (TimeoutException)
        {
            AnalyticsRegistration.SetResultContext(HttpContext, "timeout", rawCode);
            return StatusCode(StatusCodes.Status504GatewayTimeout,
                new QueryErrorResponse("operation_timeout", "连接官方服务器或获取房间数据超时，请稍后重试。"));
        }
        catch (OperationCanceledException) when (HttpContext.RequestAborted.IsCancellationRequested)
        {
            AnalyticsRegistration.SetResultContext(HttpContext, "cancelled", rawCode);
            return StatusCode(499);
        }
        catch (Exception ex)
        {
            AnalyticsRegistration.SetResultContext(HttpContext, "error", rawCode);
            return StatusCode(StatusCodes.Status503ServiceUnavailable,
                new QueryErrorResponse("operation_failed", "查询失败，请稍后重试。", ex.GetType().Name));
        }
    }

    private IActionResult BadWatchCode(string message)
    {
        AnalyticsRegistration.SetResultContext(HttpContext, "bad_request");
        return BadRequest(new QueryErrorResponse("invalid_watch_code", message));
    }

    private IActionResult BadRegion(string message)
    {
        AnalyticsRegistration.SetResultContext(HttpContext, "bad_request");
        return BadRequest(new QueryErrorResponse("invalid_region", message));
    }
}
