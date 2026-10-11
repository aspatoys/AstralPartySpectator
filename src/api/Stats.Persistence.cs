using System.Text.Json;

namespace StandaloneSpectator;

public sealed partial class StatsCollector
{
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

    readonly string? filePath;
    readonly Action<string>? log;

    readonly object saveGate = new();

    /// <summary>Flush accepted audit entries within the configured budget, then atomically save counters.</summary>
    public void Save()
    {
        if (filePath == null) return;
        if (Volatile.Read(ref historyShutdown) == 0) FlushHistoryAsync().GetAwaiter().GetResult();
        lock (saveGate)
        try
        {
            string json;
            lock (gate)
            {
                PruneHours(DateTime.UtcNow);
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
                PruneHours(DateTime.UtcNow);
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
}
