using System.Collections.Concurrent;
using Spectator.Shared.Models;
using Spectator.Shared.Storage;

namespace Spectator.Api.Services;

/// <summary>
/// Caches policies and security settings from SQLite for 2 seconds (or instant invalidation via /internal/policies/reload),
/// and owns bounded sliding-window rate limiters for per-IP and per-client-version throttling.
/// </summary>
public sealed class PolicyCacheService(SpectatorStore store)
{
    private const int MaxTrackedRateKeys = 4096;
    private static readonly TimeSpan RefreshInterval = TimeSpan.FromSeconds(2);
    private static readonly string[] DefaultScannerUaTokens =
    [
        "sqlmap", "nikto", "nmap", "masscan", "zgrab", "acunetix", "nessus", "openvas",
        "dirbuster", "gobuster", "nuclei", "wprecon", "wpscan", "webinspect", "netsparker",
    ];

    private sealed record PolicySnapshot(
        DateTime LoadedUtc,
        SecurityConfigDto Security,
        Dictionary<string, EndpointSwitchDto> Switches,
        Dictionary<(string Client, string Version), ClientPolicyDto> ClientPolicies,
        Dictionary<string, IpRuleDto> Bans,
        HashSet<string> Whitelist);

    private sealed class SlidingMinuteCounter
    {
        private readonly object gate = new();
        private readonly Queue<long> hits = new();
        private long lastSeen;

        public bool TryConsume(int limit, out int retryAfterSeconds)
        {
            long now = Environment.TickCount64;
            long cutoff = now - 60_000;
            lock (gate)
            {
                lastSeen = now;
                while (hits.Count > 0 && hits.Peek() <= cutoff) hits.Dequeue();
                if (hits.Count >= limit)
                {
                    long oldest = hits.Peek();
                    retryAfterSeconds = Math.Max(1, (int)Math.Ceiling((oldest + 60_000 - now) / 1000.0));
                    return false;
                }
                hits.Enqueue(now);
                retryAfterSeconds = 0;
                return true;
            }
        }

        public bool IsStale(long now)
        {
            lock (gate) return now - lastSeen > 120_000;
        }
    }

    private readonly object snapshotGate = new();
    private PolicySnapshot? cached;
    private readonly ConcurrentDictionary<string, SlidingMinuteCounter> ipLimiters = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<string, SlidingMinuteCounter> versionLimiters = new(StringComparer.OrdinalIgnoreCase);
    private long lastPruneTick;

    public void Invalidate()
    {
        lock (snapshotGate) cached = null;
    }

    public SecurityConfigDto GetSecurityConfig() => GetSnapshot().Security;

    public bool IsWhitelisted(string ip) => GetSnapshot().Whitelist.Contains(ip);

    public bool TryGetBan(string ip, out IpRuleDto? ban)
    {
        var snap = GetSnapshot();
        if (snap.Bans.TryGetValue(ip, out var rule))
        {
            if (rule.ExpiresUtc is null || rule.ExpiresUtc > DateTime.UtcNow)
            {
                ban = rule;
                return true;
            }
        }
        ban = null;
        return false;
    }

    public bool IsBlockedUa(string? ua, out string reason)
    {
        var sec = GetSnapshot().Security;
        if (string.IsNullOrWhiteSpace(ua))
        {
            if (sec.BlockEmptyUa)
            {
                reason = "empty_user_agent";
                return true;
            }
            reason = "";
            return false;
        }

        if (sec.UaFilterEnabled)
        {
            foreach (var token in DefaultScannerUaTokens)
            {
                if (ua.Contains(token, StringComparison.OrdinalIgnoreCase))
                {
                    reason = "scanner_user_agent";
                    return true;
                }
            }
        }
        reason = "";
        return false;
    }

    public bool CheckIpRateLimit(string ip, out int retryAfterSeconds)
    {
        var sec = GetSnapshot().Security;
        if (!sec.RateLimitEnabled || IsWhitelisted(ip))
        {
            retryAfterSeconds = 0;
            return true;
        }
        return CheckCounter(ipLimiters, ip, sec.RateLimitPerMinute, out retryAfterSeconds);
    }

    public EndpointSwitchDto? GetDisabledEndpoint(string method, string path)
    {
        var snap = GetSnapshot();
        string? key = MatchSwitchKey(method, path);
        if (key is null) return null;
        if (snap.Switches.TryGetValue(key, out var sw) && !sw.Enabled)
            return sw;
        return null;
    }

    public ClientPolicyDto? GetClientPolicy(string client, string version)
    {
        if (client == "unknown" || version == "unknown") return null;
        return GetSnapshot().ClientPolicies.TryGetValue((client, version), out var policy) ? policy : null;
    }

    public bool CheckClientVersionRateLimit(string ip, string client, string version, int limit, out int retryAfterSeconds)
    {
        var key = $"{ip}|{client}|{version}";
        return CheckCounter(versionLimiters, key, limit, out retryAfterSeconds);
    }

    public void RecordIpHit(string ip) => store.IncrementIpHit(ip);

    private bool CheckCounter(
        ConcurrentDictionary<string, SlidingMinuteCounter> map,
        string key,
        int limit,
        out int retryAfterSeconds)
    {
        PruneCountersIfNeeded();
        if (!map.TryGetValue(key, out var counter))
        {
            if (map.Count >= MaxTrackedRateKeys)
            {
                retryAfterSeconds = 10;
                return false;
            }
            counter = map.GetOrAdd(key, _ => new SlidingMinuteCounter());
        }
        return counter.TryConsume(limit, out retryAfterSeconds);
    }

    private void PruneCountersIfNeeded()
    {
        long now = Environment.TickCount64;
        long prev = Interlocked.Read(ref lastPruneTick);
        if (now - prev < 60_000) return;
        if (Interlocked.CompareExchange(ref lastPruneTick, now, prev) != prev) return;

        foreach (var kv in ipLimiters)
            if (kv.Value.IsStale(now)) ipLimiters.TryRemove(kv);
        foreach (var kv in versionLimiters)
            if (kv.Value.IsStale(now)) versionLimiters.TryRemove(kv);
    }

    private PolicySnapshot GetSnapshot()
    {
        var current = Volatile.Read(ref cached);
        if (current is not null && DateTime.UtcNow - current.LoadedUtc < RefreshInterval)
            return current;

        lock (snapshotGate)
        {
            if (cached is not null && DateTime.UtcNow - cached.LoadedUtc < RefreshInterval)
                return cached;

            var sec = store.GetSecurityConfig();
            var switches = store.ListEndpointSwitches().ToDictionary(s => s.Key, StringComparer.OrdinalIgnoreCase);
            var policies = store.ListClientPolicies().ToDictionary(p => (p.Client.ToLowerInvariant(), p.Version));
            // Normalize case-insensitive key lookup via explicit dictionary comparer
            var policyMap = new Dictionary<(string Client, string Version), ClientPolicyDto>(new ClientVersionComparer());
            foreach (var p in policies.Values) policyMap[(p.Client, p.Version)] = p;

            var bans = new Dictionary<string, IpRuleDto>(StringComparer.OrdinalIgnoreCase);
            var whitelist = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var r in store.ListIpRules())
            {
                if (r.Kind == "allow") whitelist.Add(r.Ip);
                else if (r.Kind == "ban") bans[r.Ip] = r;
            }

            cached = new PolicySnapshot(DateTime.UtcNow, sec, switches, policyMap, bans, whitelist);
            return cached;
        }
    }

    private static string? MatchSwitchKey(string method, string path)
    {
        if (path == "/" && HttpMethods.IsGet(method)) return "page:/";
        if ((path.Equals("/docs", StringComparison.OrdinalIgnoreCase) || path.StartsWith("/docs/", StringComparison.OrdinalIgnoreCase)) && HttpMethods.IsGet(method))
            return "page:/docs";
        if (path.Equals("/query", StringComparison.OrdinalIgnoreCase) || path.Equals("/api/query", StringComparison.OrdinalIgnoreCase))
            return HttpMethods.IsPost(method) ? "api:POST:/query" : "api:GET:/query";
        if (path.Equals("/api/system", StringComparison.OrdinalIgnoreCase) && HttpMethods.IsGet(method))
            return "api:GET:/api/system";
        if (path.StartsWith("/scalar", StringComparison.OrdinalIgnoreCase) && HttpMethods.IsGet(method))
            return "api:GET:/scalar";
        return null;
    }

    private sealed class ClientVersionComparer : IEqualityComparer<(string Client, string Version)>
    {
        public bool Equals((string Client, string Version) x, (string Client, string Version) y) =>
            string.Equals(x.Client, y.Client, StringComparison.OrdinalIgnoreCase) &&
            string.Equals(x.Version, y.Version, StringComparison.Ordinal);

        public int GetHashCode((string Client, string Version) obj) =>
            HashCode.Combine(
                StringComparer.OrdinalIgnoreCase.GetHashCode(obj.Client),
                StringComparer.Ordinal.GetHashCode(obj.Version));
    }
}
