using System.Net;
using System.Net.Sockets;
using System.Text.Json;

namespace StandaloneSpectator;

/// <summary>
/// Request statistics for the admin dashboard. When a file path is supplied the counters and the
/// recent-request feed are persisted there (loaded on startup, flushed periodically and on exit).
/// </summary>
public sealed class StatsCollector
{
    public sealed record Entry(DateTime Utc, string Ip, string Method, string Path, int Status, string UserAgent, bool External);

    sealed class Persisted
    {
        public long Total { get; set; }
        public long External { get; set; }
        public long Lan { get; set; }
        public DateTime? FirstSeenUtc { get; set; }
        public Dictionary<string, long> ByPath { get; set; } = new();
        public Dictionary<string, long> ByIp { get; set; } = new();
        public Dictionary<string, long> ByUserAgent { get; set; } = new();
        public Dictionary<string, long> ByStatus { get; set; } = new();
        public Dictionary<string, long> ByDay { get; set; } = new();
        public Dictionary<string, long> ByHour { get; set; } = new();
        public List<Entry> Recent { get; set; } = new();
    }

    static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = false, PropertyNameCaseInsensitive = true };

    // Bound the cardinality so a flood of random IPs/UAs cannot grow memory without limit.
    const int KeyCap = 2000;
    const int RecentMax = 300;

    readonly object gate = new();
    readonly string? filePath;
    readonly Action<string>? log;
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

    public StatsCollector(string? filePath = null, Action<string>? log = null)
    {
        this.filePath = string.IsNullOrWhiteSpace(filePath) ? null : filePath;
        this.log = log;
        Load();
    }

    public void Record(HttpContext ctx, int status)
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
            Bump(byHour, now.ToString("yyyy-MM-dd HH:00"));
            recent.Enqueue(new Entry(now, ip, ctx.Request.Method, path, status, Clip(ua, 200), ext));
            while (recent.Count > RecentMax) recent.Dequeue();
        }
    }

    void Bump(Dictionary<string, long> map, string key)
    {
        if (map.TryGetValue(key, out var v)) { map[key] = v + 1; return; }
        if (map.Count >= KeyCap) { map.TryGetValue("(other)", out var o); map["(other)"] = o + 1; return; }
        map[key] = 1;
    }

    public object Snapshot()
    {
        lock (gate)
        {
            return new
            {
                startedUtc = processStartedUtc,
                firstSeenUtc = firstSeenSet ? firstSeenUtc : (DateTime?)null,
                uptimeSeconds = (long)(DateTime.UtcNow - processStartedUtc).TotalSeconds,
                persisted = filePath != null,
                statsFile = filePath,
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
                recent = recent.Reverse().Take(200).Select(e => new { time = e.Utc, ip = e.Ip, method = e.Method, path = e.Path, status = e.Status, userAgent = e.UserAgent, external = e.External }).ToList(),
            };
        }
    }

    static IOrderedEnumerable<KeyValuePair<string, long>> series(Dictionary<string, long> map) => map.OrderBy(k => k.Key, StringComparer.Ordinal);

    static List<object> Top(Dictionary<string, long> map, int n) =>
        map.OrderByDescending(k => k.Value).ThenBy(k => k.Key, StringComparer.Ordinal).Take(n)
           .Select(k => (object)new { key = k.Key, count = k.Value }).ToList();

    static string Clip(string s, int max) => s.Length <= max ? s : s[..max];

    /// <summary>Atomically persist the current counters. No-op when persistence is disabled.</summary>
    public void Save()
    {
        if (filePath == null) return;
        try
        {
            string json;
            lock (gate)
            {
                var data = new Persisted
                {
                    Total = total,
                    External = external,
                    Lan = lan,
                    FirstSeenUtc = firstSeenSet ? firstSeenUtc : null,
                    ByPath = new(byPath),
                    ByIp = new(byIp),
                    ByUserAgent = new(byUa),
                    ByStatus = new(byStatus),
                    ByDay = new(byDay),
                    ByHour = new(byHour),
                    Recent = recent.ToList(),
                };
                json = JsonSerializer.Serialize(data, JsonOptions);
            }
            var dir = Path.GetDirectoryName(filePath);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            string temp = filePath + ".tmp";
            File.WriteAllText(temp, json);
            File.Move(temp, filePath, overwrite: true);
        }
        catch (Exception e) { log?.Invoke($"stats save failed: {e.GetType().Name}"); }
    }

    void Load()
    {
        if (filePath == null) return;
        try
        {
            if (!File.Exists(filePath)) return;
            var data = JsonSerializer.Deserialize<Persisted>(File.ReadAllText(filePath), JsonOptions);
            if (data == null) return;
            lock (gate)
            {
                total = data.Total;
                external = data.External;
                lan = data.Lan;
                if (data.FirstSeenUtc is DateTime f) { firstSeenUtc = f.ToUniversalTime(); firstSeenSet = true; }
                Replace(byPath, data.ByPath);
                Replace(byIp, data.ByIp);
                Replace(byUa, data.ByUserAgent);
                Replace(byStatus, data.ByStatus);
                Replace(byDay, data.ByDay);
                Replace(byHour, data.ByHour);
                recent.Clear();
                foreach (var e in data.Recent.TakeLast(RecentMax)) recent.Enqueue(e);
            }
            log?.Invoke($"stats loaded from {filePath} (total={total})");
        }
        catch (Exception e) { log?.Invoke($"stats load failed: {e.GetType().Name}"); }
    }

    static void Replace(Dictionary<string, long> target, Dictionary<string, long>? source)
    {
        target.Clear();
        if (source == null) return;
        foreach (var kv in source) target[kv.Key] = kv.Value;
    }

    /// <summary>Real client IP, honouring the Cloudflare tunnel's forwarding headers.</summary>
    public static string ClientIp(HttpContext ctx)
    {
        var cf = ctx.Request.Headers["CF-Connecting-IP"].ToString();
        if (!string.IsNullOrEmpty(cf)) return cf;
        var xff = ctx.Request.Headers["X-Forwarded-For"].ToString();
        if (!string.IsNullOrEmpty(xff)) { var first = xff.Split(',')[0].Trim(); if (first.Length > 0) return first; }
        return ctx.Connection.RemoteIpAddress?.ToString() ?? "unknown";
    }

    /// <summary>True when the request arrived from outside the LAN (i.e. through the Cloudflare tunnel).</summary>
    public static bool IsExternal(HttpContext ctx)
    {
        // cloudflared/Cloudflare always injects at least one of these for internet traffic.
        if (ctx.Request.Headers.ContainsKey("CF-Connecting-IP") || ctx.Request.Headers.ContainsKey("CF-Ray") || ctx.Request.Headers.ContainsKey("X-Forwarded-For"))
            return true;
        return !IsLan(ctx.Connection.RemoteIpAddress);
    }

    public static bool IsLan(IPAddress? ip)
    {
        if (ip == null) return false;
        if (ip.IsIPv4MappedToIPv6) ip = ip.MapToIPv4();
        if (IPAddress.IsLoopback(ip)) return true;
        var b = ip.GetAddressBytes();
        if (ip.AddressFamily == AddressFamily.InterNetwork)
            return b[0] == 127 || b[0] == 10
                || (b[0] == 172 && b[1] >= 16 && b[1] <= 31)
                || (b[0] == 192 && b[1] == 168)
                || (b[0] == 169 && b[1] == 254);
        return (b[0] & 0xFE) == 0xFC || ip.IsIPv6LinkLocal; // fc00::/7 unique-local
    }
}
