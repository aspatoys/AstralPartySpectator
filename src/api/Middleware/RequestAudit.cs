using System.Text.Json;

namespace StandaloneSpectator;

/// <summary>Only business fields explicitly intended for the audit log are retained.</summary>
public static class RequestAudit
{
    public static async Task<string> CaptureAsync(HttpRequest request)
    {
        if (!string.Equals(request.Path.Value?.TrimEnd('/'), "/query", StringComparison.OrdinalIgnoreCase))
            return string.Empty;

        if (HttpMethods.IsGet(request.Method))
            return EncodeWatchCode(request.Query["id"].ToString());
        if (!HttpMethods.IsPost(request.Method)) return string.Empty;

        request.EnableBuffering(bufferThreshold: 4096, bufferLimit: 65536);
        try
        {
            using var document = await JsonDocument.ParseAsync(request.Body,
                new JsonDocumentOptions { MaxDepth = 4 }, request.HttpContext.RequestAborted);
            if (document.RootElement.ValueKind == JsonValueKind.Object &&
                document.RootElement.TryGetProperty("watchCode", out var code) && code.ValueKind == JsonValueKind.String)
                return EncodeWatchCode(code.GetString() ?? "");
            return string.Empty;
        }
        catch (JsonException) { return "[invalid query JSON]"; }
        finally { request.Body.Position = 0; }
    }

    static string EncodeWatchCode(string value) => JsonSerializer.Serialize(new
    {
        watchCode = value.Length <= 128 ? value : value[..128]
    });
}
