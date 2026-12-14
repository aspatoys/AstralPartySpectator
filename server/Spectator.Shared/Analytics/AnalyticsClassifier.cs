namespace Spectator.Shared.Analytics;

public static class AnalyticsClassifier
{
    public static string ClassifyPath(string path)
    {
        if (string.IsNullOrEmpty(path) || path == "/") return "page";
        if (path.Equals("/query", StringComparison.OrdinalIgnoreCase) ||
            path.Equals("/api/query", StringComparison.OrdinalIgnoreCase))
            return "query";
        if (path.Equals("/docs", StringComparison.OrdinalIgnoreCase) ||
            path.StartsWith("/docs/", StringComparison.OrdinalIgnoreCase))
            return "docs";
        if (path.Equals("/api/system", StringComparison.OrdinalIgnoreCase))
            return "system";
        if (path.StartsWith("/_next/static", StringComparison.OrdinalIgnoreCase) ||
            path.StartsWith("/assets/", StringComparison.OrdinalIgnoreCase) ||
            path.Equals("/favicon.ico", StringComparison.OrdinalIgnoreCase) ||
            path.Equals("/icon.svg", StringComparison.OrdinalIgnoreCase))
            return "asset";
        if (path.Equals("/health", StringComparison.OrdinalIgnoreCase) ||
            path.Equals("/healthz", StringComparison.OrdinalIgnoreCase) ||
            path.StartsWith("/openapi", StringComparison.OrdinalIgnoreCase) ||
            path.StartsWith("/scalar", StringComparison.OrdinalIgnoreCase))
            return "ops";
        return "unknown";
    }

    public static string DefaultResultCategory(int statusCode, string kind)
    {
        if (statusCode is >= 200 and < 300) return "ok";
        if (statusCode == 429) return "rate_limited";
        if (statusCode == 403) return "blocked";
        if (statusCode == 504) return "timeout";
        if (statusCode == 503) return kind == "query" ? "busy" : "unavailable";
        if (statusCode == 409) return "rejected";
        if (statusCode == 400) return "bad_request";
        if (statusCode == 404) return "not_found";
        return statusCode >= 500 ? "server_error" : "client_error";
    }
}
