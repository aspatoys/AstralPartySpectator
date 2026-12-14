namespace Spectator.Shared.Analytics;

public sealed class AnalyticsOptions
{
    public const string SectionName = "Analytics";
    public int RetentionDays { get; set; } = 30;
    public int QueueCapacity { get; set; } = 4096;
}

public sealed record AnalyticsEntry(
    DateTime TimestampUtc,
    string ClientIp,
    string RemoteIp,
    string Method,
    string Path,
    int StatusCode,
    int DurationMs,
    string Kind,
    string ResultCategory,
    string? WatchCode,
    string ClientName,
    string ClientVersion,
    string UserAgent,
    int? ServerErrorCode);

public sealed record AnalyticsRequestItem(
    long Id,
    DateTime TimestampUtc,
    string ClientIp,
    string RemoteIp,
    string Method,
    string Path,
    int StatusCode,
    int DurationMs,
    string Kind,
    string ResultCategory,
    string? WatchCode,
    string ClientName,
    string ClientVersion,
    string UserAgent,
    int? ServerErrorCode);

public sealed record AnalyticsRequestPage(
    IReadOnlyList<AnalyticsRequestItem> Items,
    long Total,
    int Page,
    int PageSize);

public sealed record TimeBucketPoint(
    string Bucket,
    long Requests,
    long Queries,
    long SuccessQueries,
    long CacheHits,
    long Errors,
    double AvgDurationMs);

public sealed record LabelCountItem(string Label, long Count);

public sealed record ClientVersionStatsItem(
    string Client,
    string Version,
    long Requests,
    long Queries,
    long UniqueIps,
    DateTime LastSeenUtc);

public sealed record TopIpItem(
    string Ip,
    long Requests,
    long Queries,
    long Errors,
    long UniqueWatchCodes,
    string LatestClient,
    DateTime LastSeenUtc);

public sealed record TopWatchCodeItem(
    string WatchCode,
    long Queries,
    long CacheHits,
    long UniqueIps,
    DateTime LastSeenUtc);

public sealed record ErrorProbeItem(
    string Target,
    long Count,
    int TopStatusCode,
    DateTime LastSeenUtc);

public sealed record AnalyticsKpiSummary(
    long TotalRequests,
    long TotalQueries,
    long SuccessQueries,
    long CacheHits,
    long ErrorRequests,
    long BlockedRequests,
    long RateLimitedRequests,
    long UniqueIps,
    long UniqueWatchCodes,
    double SuccessRate,
    double CacheHitRate,
    double AvgQueryMs,
    int P50QueryMs,
    int P95QueryMs);

public sealed record AnalyticsHealthDto(
    bool WriterEnabled,
    int QueueCapacity,
    int QueuePending,
    long DroppedCount,
    long WriteFailures,
    int RetentionDays,
    long TotalStoredRows,
    long DatabaseBytes);

public sealed record AnalyticsOverviewDto(
    string Range,
    string Granularity,
    DateTime FromUtc,
    DateTime ToUtc,
    AnalyticsKpiSummary Kpi,
    IReadOnlyList<TimeBucketPoint> Series,
    IReadOnlyList<LabelCountItem> StatusDistribution,
    IReadOnlyList<LabelCountItem> ResultCategories,
    IReadOnlyList<ClientVersionStatsItem> ClientVersions,
    IReadOnlyList<TopIpItem> TopIps,
    IReadOnlyList<TopWatchCodeItem> TopWatchCodes,
    IReadOnlyList<ErrorProbeItem> ProbePaths,
    IReadOnlyList<ErrorProbeItem> ProbeIps,
    AnalyticsHealthDto Health);

public sealed record AnalyticsFilter(
    DateTime? FromUtc = null,
    DateTime? ToUtc = null,
    string? Kind = null,
    string? ExcludeKind = null,
    string? ResultCategory = null,
    string? Status = null,
    string? Ip = null,
    string? WatchCode = null,
    string? Client = null,
    string? Version = null,
    string? PathContains = null,
    string? Search = null);
