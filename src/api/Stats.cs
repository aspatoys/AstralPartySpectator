namespace StandaloneSpectator;

/// <summary>
/// Request statistics for the admin dashboard. When a file path is supplied the counters and the
/// recent-request feed are persisted there (loaded on startup, flushed periodically and on exit).
/// </summary>
public sealed partial class StatsCollector : IDisposable
{
    public sealed record Entry(DateTime Utc, string Ip, string Method, string Path, int Status, string UserAgent, bool External, string Content = "");

    // Bound the cardinality so a flood of random IPs/UAs cannot grow memory without limit.
    const int KeyCap = 2000;
    const int RecentMax = 300;

    readonly object gate = new();
    readonly DateTime processStartedUtc = DateTime.UtcNow;
    bool firstSeenSet;
    DateTime firstSeenUtc;
    long total, external, lan;
    readonly Dictionary<string, long> byPath = new(StringComparer.Ordinal);
    readonly Dictionary<string, long> byIp = new(StringComparer.Ordinal);
    readonly Dictionary<string, long> byUa = new(StringComparer.Ordinal);
    readonly Dictionary<string, long> byStatus = new(StringComparer.Ordinal);
    readonly Dictionary<string, long> byDay = new(StringComparer.Ordinal);
    readonly Dictionary<string, long> byHour = new(StringComparer.Ordinal);
    readonly Queue<Entry> recent = new();

    readonly AuditStorageOptions auditOptions;
    const int HourRetention = 72;
    DateTime lastHourPrune;

    public StatsCollector(string? filePath = null, Action<string>? log = null, AuditStorageOptions? auditOptions = null)
    {
        this.filePath = string.IsNullOrWhiteSpace(filePath) ? null : filePath;
        this.log = log;
        this.auditOptions = auditOptions ?? AuditStorageOptions.FromEnvironment();
        this.auditOptions.Validate();
        Load();
        InitializeHistory();
    }

    public void Record(HttpContext ctx, int status, string content = "")
    {
        string ip = ClientIp(ctx);
        string ua = ctx.Request.Headers.UserAgent.ToString();
        if (string.IsNullOrWhiteSpace(ua)) ua = "(none)";
        string path = ctx.Request.Path.Value ?? "/";
        bool ext = IsExternal(ctx);
        var now = DateTime.UtcNow;
        lock (gate)
        {
            if (!firstSeenSet) { firstSeenUtc = now; firstSeenSet = true; }
            total++;
            if (ext) external++; else lan++;
            Bump(byPath, path);
            Bump(byIp, ip);
            Bump(byUa, Clip(ua, 200));
            Bump(byStatus, status.ToString());
            Bump(byDay, now.ToString("yyyy-MM-dd"));
            PruneHours(now);
            var hour = now.ToString("yyyy-MM-dd HH:00", System.Globalization.CultureInfo.InvariantCulture);
            byHour.TryGetValue(hour, out var hourlyCount);
            byHour[hour] = hourlyCount + 1;
            var entry = new Entry(now, Clip(ip, 200), Clip(ctx.Request.Method, 32), Clip(path, 2048), status, Clip(ua, 200), ext, Clip(content ?? "", 4096));
            recent.Enqueue(entry);
            while (recent.Count > RecentMax) recent.Dequeue();
            AppendHistory(entry);
        }
    }

    void Bump(Dictionary<string, long> map, string key)
    {
        if (map.TryGetValue(key, out var v)) { map[key] = v + 1; return; }
        if (map.Count >= KeyCap) { map.TryGetValue("(other)", out var o); map["(other)"] = o + 1; return; }
        map[key] = 1;
    }

    void PruneHours(DateTime now)
    {
        var current = new DateTime(now.Year, now.Month, now.Day, now.Hour, 0, 0, DateTimeKind.Utc);
        if (lastHourPrune == current) return;
        lastHourPrune = current;
        foreach (var key in byHour.Keys.ToArray())
            if (!DateTime.TryParseExact(key, "yyyy-MM-dd HH:00", System.Globalization.CultureInfo.InvariantCulture,
                System.Globalization.DateTimeStyles.AssumeUniversal | System.Globalization.DateTimeStyles.AdjustToUniversal,
                out var hour) || hour < current.AddHours(1 - HourRetention) || hour > current)
                byHour.Remove(key);
    }

    public object Snapshot()
    {
        lock (gate)
        {
            PruneHours(DateTime.UtcNow);
            return new
            {
                startedUtc = processStartedUtc,
                firstSeenUtc = firstSeenSet ? firstSeenUtc : (DateTime?)null,
                uptimeSeconds = (long)(DateTime.UtcNow - processStartedUtc).TotalSeconds,
                persisted = filePath != null,
                statsFile = filePath,
                audit = AuditSnapshot(),
                totalRequests = total,
                externalRequests = external,
                lanRequests = lan,
                uniqueIps = byIp.Count,
                uniqueUserAgents = byUa.Count,
                byPath = Top(byPath, 50),
                byIp = Top(byIp, 50),
                byUserAgent = Top(byUa, 50),
                byStatus = Top(byStatus, 20),
                byDay = series(byDay).Select(k => new { key = k.Key, count = k.Value }).ToList(),
                byHour = series(byHour).TakeLast(72).Select(k => new { key = k.Key, count = k.Value }).ToList(),
                recent = recent.Reverse().Take(200).Select(e => new { time = e.Utc, ip = e.Ip, method = e.Method, path = e.Path, status = e.Status, userAgent = e.UserAgent, external = e.External, content = e.Content }).ToList(),
            };
        }
    }

    static IOrderedEnumerable<KeyValuePair<string, long>> series(Dictionary<string, long> map) => map.OrderBy(k => k.Key, StringComparer.Ordinal);

    static List<object> Top(Dictionary<string, long> map, int n) =>
        map.OrderByDescending(k => k.Value).ThenBy(k => k.Key, StringComparer.Ordinal).Take(n)
           .Select(k => (object)new { key = k.Key, count = k.Value }).ToList();

    static string Clip(string s, int max) => s.Length <= max ? s : s[..max];

}
