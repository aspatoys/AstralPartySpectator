using System.Net;
using System.Text.Json;

namespace StandaloneSpectator.Services;

public sealed record ClientVersionPolicyRule(string Client, string Version, bool Blocked = false,
    int? RateLimitPerMinute = null, string UpgradeMessage = "", string LatestVersion = "", string UpgradeUrl = "");
public sealed record ClientVersionDecision(bool Allowed, int StatusCode, string? Error, string? Message,
    int RetryAfterSeconds, ClientVersionPolicyRule? Rule);

/// <summary>Additional controls for self-reported versions; never bypasses global security policies.</summary>
public sealed class ClientVersionPolicyService
{
    readonly object gate = new();
    readonly string? path;
    readonly TimeProvider clock;
    readonly Dictionary<(string Client, string Version, string Ip), Queue<DateTimeOffset>> counters = new();
    Dictionary<(string Client, string Version), ClientVersionPolicyRule> rules = new();
    static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    DateTimeOffset nextCleanup;

    public ClientVersionPolicyService(string? filePath, TimeProvider? timeProvider = null)
    {
        path = filePath;
        clock = timeProvider ?? TimeProvider.System;
        if (path != null && File.Exists(path))
        {
            var loaded = JsonSerializer.Deserialize<ClientVersionPolicyRule[]>(File.ReadAllText(path), Json) ?? [];
            if (loaded.Length > 1024) throw new InvalidDataException("Too many client policies.");
            foreach (var item in loaded) { var rule = Validate(item); rules[(rule.Client, rule.Version)] = rule; }
        }
    }
    public IReadOnlyList<ClientVersionPolicyRule> GetPolicies()
    { lock (gate) return rules.Values.OrderBy(r => r.Client).ThenBy(r => r.Version).ToArray(); }

    public void Upsert(ClientVersionPolicyRule value)
    {
        var rule = Validate(value);
        lock (gate)
        {
            var key = (rule.Client, rule.Version);
            if (!rules.ContainsKey(key) && rules.Count >= 1024) throw new ArgumentException("Client policy capacity reached.");
            var updated = new Dictionary<(string, string), ClientVersionPolicyRule>(rules) { [key] = rule };
            Persist(updated);
            rules = updated;
            ResetCounters(key);
        }
    }
    public void Remove(string client, string version)
    {
        var rule = Validate(new(client, version));
        lock (gate)
        {
            var key = (rule.Client, rule.Version);
            var updated = new Dictionary<(string, string), ClientVersionPolicyRule>(rules);
            updated.Remove(key);
            Persist(updated);
            rules = updated;
            ResetCounters(key);
        }
    }
    void ResetCounters((string Client, string Version) key)
    {
        foreach (var k in counters.Keys.Where(k => k.Client == key.Client && k.Version == key.Version).ToArray()) counters.Remove(k);
    }
    void Persist(Dictionary<(string, string), ClientVersionPolicyRule> updated)
    {
        if (path == null) return;
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        File.WriteAllText(path + ".tmp", JsonSerializer.Serialize(updated.Values.ToArray(), Json));
        File.Move(path + ".tmp", path, overwrite: true);
    }
    public ClientVersionDecision Evaluate(ModClientIdentity identity, string ip)
    {
        lock (gate)
        {
            if (!rules.TryGetValue((identity.Client, identity.Version), out var rule)) return new(true, 200, null, null, 0, null);
            if (rule.Blocked) return new(false, 403, "client_version_blocked", "此 Mod 版本已停用，请升级后重试。", 0, rule);
            if (rule.RateLimitPerMinute is int limit)
            {
                var now = clock.GetUtcNow();
                if (now >= nextCleanup)
                {
                    foreach (var item in counters.ToArray())
                    {
                        Trim(item.Value, now);
                        if (item.Value.Count == 0) counters.Remove(item.Key);
                    }
                    nextCleanup = now.AddSeconds(30);
                }
                if (IPAddress.TryParse(ip, out var address)) ip = (address.IsIPv4MappedToIPv6 ? address.MapToIPv4() : address).ToString();
                var key = (identity.Client, identity.Version, ip);
                if (!counters.TryGetValue(key, out var counter))
                {
                    if (counters.Count >= 4096) return new(false, 429, "client_version_rate_limited", "版本限流繁忙，请稍后重试。", 60, rule);
                    counters[key] = counter = new();
                }
                Trim(counter, now);
                if (counter.Count >= limit)
                    return new(false, 429, "client_version_rate_limited", "此版本的单 IP 查询频率已达上限。", Math.Max(1, (int)Math.Ceiling((counter.Peek().AddMinutes(1) - now).TotalSeconds)), rule);
                counter.Enqueue(now);
            }
            return new(true, 200, null, null, 0, rule);
        }
    }
    static void Trim(Queue<DateTimeOffset> values, DateTimeOffset now)
    { while (values.Count > 0 && values.Peek() <= now.AddMinutes(-1)) values.Dequeue(); }
    static ClientVersionPolicyRule Validate(ClientVersionPolicyRule rule)
    {
        if (rule.Client is not ("AstralParty.Toys" or "HandViewerMod")) throw new ArgumentException("Unsupported Mod client.");
        var version = ModClientIdentity.NormalizeVersion(rule.Version);
        if (rule.RateLimitPerMinute is < 1 or > 600) throw new ArgumentException("Rate limit must be 1..600 or null.");
        var message = (rule.UpgradeMessage ?? "").Trim();
        var url = (rule.UpgradeUrl ?? "").Trim();
        if (message.Length > 300 || message.Any(char.IsControl)) throw new ArgumentException("Invalid upgrade message.");
        if (url.Length > 500 || (url.Length > 0 && (!Uri.TryCreate(url, UriKind.Absolute, out var uri) || uri.Scheme != "https" || uri.UserInfo.Length > 0)))
            throw new ArgumentException("Upgrade URL must be HTTPS without credentials.");
        var latest = string.IsNullOrWhiteSpace(rule.LatestVersion) ? "" : ModClientIdentity.NormalizeVersion(rule.LatestVersion);
        return rule with { Version = version, UpgradeMessage = message, UpgradeUrl = url, LatestVersion = latest };
    }
}
