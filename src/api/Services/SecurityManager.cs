using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace StandaloneSpectator.Services;

public sealed class SecurityManager
{
    public sealed record IpBanEntry(string Ip, string Reason, DateTime AddedUtc, DateTime? ExpiresUtc, long HitCount)
    {
        public bool IsPermanent => ExpiresUtc == null;
        public bool IsExpired => ExpiresUtc.HasValue && DateTime.UtcNow > ExpiresUtc.Value;
    }

    public sealed record IpWhitelistEntry(string Ip, string Note, DateTime AddedUtc);

    public sealed record SecurityIncident(
        DateTime Time,
        string Category,
        string Severity, // "high", "medium", "low"
        string Reason,
        string Ip,
        bool External,
        string Method,
        string Path,
        string UserAgent,
        string Detail
    );

    static readonly string[] DefaultMaliciousUaPatterns =
    {
        "sqlmap", "nikto", "nmap", "masscan", "zgrab", "acunetix", "nessus", "openvas",
        "dirbuster", "gobuster", "nuclei", "httpx", "wprecon", "wpscan", "webinspect", "netsparker"
    };

    static readonly (string Type, Regex Pattern)[] WafSignatures =
    {
        ("sql_injection", new Regex(@"(\bunion\s+(all\s+)?select\b|\b(or|and)\s+['""0-9a-z]+\s*=\s*['""0-9a-z]+|information_schema\b|\bsleep\s*\(\s*\d+\s*\)|\bbenchmark\s*\(|\bdrop\s+table\b|\bexec(ute)?\s*\()", RegexOptions.IgnoreCase | RegexOptions.Compiled, TimeSpan.FromMilliseconds(50))),
        ("path_traversal", new Regex(@"(\.\./|\.\.\\|/etc/(passwd|shadow)|win\.ini|windows/system32)", RegexOptions.IgnoreCase | RegexOptions.Compiled, TimeSpan.FromMilliseconds(50))),
        ("xss", new Regex(@"(<\s*script\b|javascript\s*:|\bonerror\s*=|\bonload\s*=)", RegexOptions.IgnoreCase | RegexOptions.Compiled, TimeSpan.FromMilliseconds(50))),
        ("rce_probe", new Regex(@"(\b(whoami|cat\s+/etc/passwd|cmd\.exe|powershell(\.exe)?)\b|;\s*(id|ls|dir)\b)", RegexOptions.IgnoreCase | RegexOptions.Compiled, TimeSpan.FromMilliseconds(50))),
    };

    readonly string? rulesFilePath;
    readonly object rulesGate = new();
    readonly object stateGate = new();
    public const int MaxTrackedIps = 4096;
    long nextCleanup;

    readonly ConcurrentDictionary<string, IpBanEntry> blacklistedIps = new(StringComparer.OrdinalIgnoreCase);
    readonly ConcurrentDictionary<string, IpWhitelistEntry> whitelistedIps = new(StringComparer.OrdinalIgnoreCase);
    readonly ConcurrentDictionary<string, (DateTime ExpiresUtc, string Reason)> jailedIps = new(StringComparer.OrdinalIgnoreCase);
    readonly ConcurrentDictionary<string, byte> customBlockedUas = new(StringComparer.OrdinalIgnoreCase);

    readonly ConcurrentDictionary<string, IpRateCounter> rateCounters = new(StringComparer.OrdinalIgnoreCase);
    readonly ConcurrentDictionary<string, IpAbuseCounter> abuseCounters = new(StringComparer.OrdinalIgnoreCase);
    readonly ConcurrentDictionary<string, (int Failures, DateTime LastAttempt)> loginFailures = new(StringComparer.OrdinalIgnoreCase);

    readonly ConcurrentQueue<SecurityIncident> incidents = new();
    const int MaxIncidents = 200;

    public int PublicPort { get; }
    public int AdminPort { get; }

    // Configurable Policies
    public bool RateLimitEnabled { get; set; }
    int rateLimitPerMinute = 60;
    public int RateLimitPerMinute { get => Volatile.Read(ref rateLimitPerMinute); set => Volatile.Write(ref rateLimitPerMinute, Math.Clamp(value, 1, 600)); }
    public bool AutoJailEnabled { get; set; } = true;
    int autoJailMinutes = 15;
    public int AutoJailMinutes { get => Volatile.Read(ref autoJailMinutes); set => Volatile.Write(ref autoJailMinutes, Math.Clamp(value, 1, 1440)); }
    int autoJailThreshold = 8;
    public int AutoJailThreshold { get => Volatile.Read(ref autoJailThreshold); set => Volatile.Write(ref autoJailThreshold, Math.Clamp(value, 1, 100)); }
    public bool UaFilterEnabled { get; set; } = true;
    public bool BlockEmptyUa { get; set; } = true;
    public bool WafAttackDetectionEnabled { get; set; } = true;
    public bool AdminLanOnly { get; set; } = false;

    // Metric counters
    long blockedUaCount;
    long rateLimitedCount;
    long autoJailCount;
    long blacklistBlockedCount;
    long wafBlockedCount;
    long adminLanBlockedCount;

    public SecurityManager(int publicPort, int adminPort, bool rateLimitEnabled = false, int rateLimitPerMinute = 60, string? rulesFilePath = null)
    {
        PublicPort = publicPort;
        AdminPort = adminPort;
        RateLimitEnabled = rateLimitEnabled;
        RateLimitPerMinute = Math.Max(1, rateLimitPerMinute);
        this.rulesFilePath = rulesFilePath;

        LoadRules();
    }

    public bool IsAdminPort(HttpContext ctx) => ctx.Connection.LocalPort == AdminPort;
    public bool IsPublicPort(HttpContext ctx) => ctx.Connection.LocalPort == PublicPort;

    static string NormalizeIp(string ip)
    {
        if (!IPAddress.TryParse(ip?.Trim(), out var address)) throw new ArgumentException("A valid IP address is required.");
        return (address.IsIPv4MappedToIPv6 ? address.MapToIPv4() : address).ToString();
    }

    public bool IsWhitelisted(string ip) => IPAddress.TryParse(ip, out _) && whitelistedIps.ContainsKey(NormalizeIp(ip));
    public bool CheckAdminAccess(HttpContext ctx, out string reason)
    {
        reason = string.Empty;
        if (!AdminLanOnly) return true;

        string ip = StatsCollector.ClientIp(ctx);
        if (IsWhitelisted(ip)) return true;

        if (StatsCollector.IsExternal(ctx))
        {
            reason = "admin_lan_only_restricted";
            Interlocked.Increment(ref adminLanBlockedCount);
            return false;
        }
        return true;
    }

    public bool CheckIpAccess(string ip, out string reason, out int retryAfterSeconds)
    {
        reason = string.Empty;
        retryAfterSeconds = 0;

        if (IsWhitelisted(ip)) return true;

        ip = NormalizeIp(ip);
        // Check Blacklist
        if (blacklistedIps.TryGetValue(ip, out var ban))
        {
            if (ban.IsExpired)
            {
                ((ICollection<KeyValuePair<string, IpBanEntry>>)blacklistedIps).Remove(new(ip, ban));
            }
            else
            {
                reason = string.IsNullOrWhiteSpace(ban.Reason) ? "ip_blacklisted" : ban.Reason;
                blacklistedIps.TryUpdate(ip, ban with { HitCount = ban.HitCount + 1 }, ban);
                Interlocked.Increment(ref blacklistBlockedCount);
                return false;
            }
        }

        // Check Jail
        if (jailedIps.TryGetValue(ip, out var jail))
        {
            if (DateTime.UtcNow > jail.ExpiresUtc)
            {
                ((ICollection<KeyValuePair<string, (DateTime ExpiresUtc, string Reason)>>)jailedIps).Remove(new(ip, jail));
            }
            else
            {
                reason = $"auto_jail ({jail.Reason})";
                retryAfterSeconds = Math.Max(1, (int)(jail.ExpiresUtc - DateTime.UtcNow).TotalSeconds);
                Interlocked.Increment(ref autoJailCount);
                return false;
            }
        }

        return true;
    }

    public bool CheckWafAttack(string? query, string? body, out string attackType, out string snippet)
    {
        attackType = string.Empty;
        snippet = string.Empty;
        if (!WafAttackDetectionEnabled) return false;

        string target = string.Concat(query ?? "", " ", body ?? "");
        if (string.IsNullOrWhiteSpace(target) || target.Length < 3) return false;

        if (target.Length > 8192) target = target[..8192];

        foreach (var (type, regex) in WafSignatures)
        {
            try
            {
                var match = regex.Match(target);
                if (match.Success)
                {
                    attackType = type;
                    snippet = match.Value;
                    Interlocked.Increment(ref wafBlockedCount);
                    return true;
                }
            }
            catch (RegexMatchTimeoutException) { }
        }
        return false;
    }

    public bool CheckMaliciousUa(string ua, out string reason)
    {
        reason = string.Empty;
        if (!UaFilterEnabled) return false;


        string trimmed = ua?.Trim() ?? string.Empty;
        if (trimmed.Length == 0)
        {
            if (BlockEmptyUa)
            {
                reason = "empty_user_agent";
                Interlocked.Increment(ref blockedUaCount);
                return true;
            }
            return false;
        }

        // Custom blocked UAs
        foreach (var custom in customBlockedUas.Keys)
        {
            if (trimmed.Contains(custom, StringComparison.OrdinalIgnoreCase))
            {
                reason = $"custom_ua_blocked_{custom}";
                Interlocked.Increment(ref blockedUaCount);
                return true;
            }
        }

        // Default scanner patterns
        foreach (var pattern in DefaultMaliciousUaPatterns)
        {
            if (trimmed.Contains(pattern, StringComparison.OrdinalIgnoreCase))
            {
                reason = $"scanner_detected_{pattern}";
                Interlocked.Increment(ref blockedUaCount);
                return true;
            }
        }

        return false;
    }

    public bool TryAdmitRateLimit(string ip, string ua, out int remaining, out int limit, out int retryAfterSeconds)
    {
        limit = RateLimitPerMinute;
        remaining = limit;
        retryAfterSeconds = 0;

        if (!RateLimitEnabled) return true;

        if (IsWhitelisted(ip)) return true;

        ip = NormalizeIp(ip);
        lock (stateGate)
        {
            long now = Stopwatch.GetTimestamp();
            CleanupState(now);
            if (!rateCounters.TryGetValue(ip, out var counter))
            {
                if (rateCounters.Count >= MaxTrackedIps)
                {
                    remaining = 0;
                    retryAfterSeconds = 60;
                    Interlocked.Increment(ref rateLimitedCount);
                    return false;
                }
                rateCounters[ip] = counter = new IpRateCounter();
            }
            counter.Cleanup(now);
            if (counter.Count >= limit)
            {
                retryAfterSeconds = Math.Max(1, (int)Math.Ceiling((counter.OldestTimestamp + Stopwatch.Frequency * 60 - now) / (double)Stopwatch.Frequency));
                remaining = 0;
                Interlocked.Increment(ref rateLimitedCount);
                if (AutoJailEnabled)
                {
                    if (!abuseCounters.TryGetValue(ip, out var abuse) && abuseCounters.Count < MaxTrackedIps)
                        abuseCounters[ip] = abuse = new IpAbuseCounter();
                    if (abuse != null && abuse.RecordAndCount(now) >= AutoJailThreshold &&
                        (jailedIps.ContainsKey(ip) || jailedIps.Count < MaxTrackedIps))
                    {
                        jailedIps[ip] = (DateTime.UtcNow.AddMinutes(AutoJailMinutes), "Rate limit abuse");
                        Interlocked.Increment(ref autoJailCount);
                        RecordIncident("auto_jail", "high", "rate_limit_consecutive_abuse", ip, true, "ANY", "/query", ua, $"Jailed for {AutoJailMinutes} minutes");
                    }
                }
                return false;
            }
            counter.Record(now);
            remaining = Math.Max(0, limit - counter.Count);
            return true;
        }
    }
    public void RecordIncident(string category, string severity, string reason, string ip, bool external, string method, string path, string ua, string detail)
    {
        var incident = new SecurityIncident(
            DateTime.UtcNow,
            category,
            severity,
            reason,
            ip,
            external,
            method,
            path,
            ua,
            detail
        );
        incidents.Enqueue(incident);
        while (incidents.Count > MaxIncidents && incidents.TryDequeue(out _)) { }
    }

    public List<SecurityIncident> GetIncidents(int max = 100)
    {
        return incidents.Reverse().Take(max).ToList();
    }

    public void RecordLoginFailure(string ip)
    {
        ip = NormalizeIp(ip);
        lock (stateGate)
        {
            CleanupState(Stopwatch.GetTimestamp());
            if (loginFailures.TryGetValue(ip, out var existing))
                loginFailures[ip] = (Math.Min(5, existing.Failures + 1), DateTime.UtcNow);
            else if (loginFailures.Count < MaxTrackedIps) loginFailures[ip] = (1, DateTime.UtcNow);
        }
    }

    public void ResetLoginFailures(string ip)
    {
        lock (stateGate) loginFailures.TryRemove(NormalizeIp(ip), out _);
    }

    public bool IsLoginBlocked(string ip)
    {
        ip = NormalizeIp(ip);
        lock (stateGate)
        {
            CleanupState(Stopwatch.GetTimestamp());
            if (loginFailures.TryGetValue(ip, out var val))
            {
                if (DateTime.UtcNow - val.LastAttempt < TimeSpan.FromMinutes(30)) return val.Failures >= 5;
                loginFailures.TryRemove(ip, out _);
            }
            // Do not evict active failures to admit a flood of new identities.
            return loginFailures.Count >= MaxTrackedIps;
        }
    }
    // IP Blacklist Management
    public void AddBlacklist(string ip, string reason, int hours = 0)
    {
        ip = NormalizeIp(ip);
        if (hours is < 0 or > 8760) throw new ArgumentException("Ban duration must be between 0 and 8760 hours.");
        DateTime? expires = hours > 0 ? DateTime.UtcNow.AddHours(hours) : null;
        blacklistedIps[ip.Trim()] = new IpBanEntry(ip.Trim(), string.IsNullOrWhiteSpace(reason) ? "manual_block" : reason.Trim(), DateTime.UtcNow, expires, 0);
        SaveRules();
    }

    public void RemoveBlacklist(string ip)
    {
        ip = NormalizeIp(ip);
        blacklistedIps.TryRemove(ip.Trim(), out _);
        lock (stateGate) jailedIps.TryRemove(ip.Trim(), out _);
        lock (stateGate) loginFailures.TryRemove(ip.Trim(), out _);
        SaveRules();
    }

    // IP Whitelist Management
    public void AddWhitelist(string ip, string note)
    {
        ip = NormalizeIp(ip);
        whitelistedIps[ip.Trim()] = new IpWhitelistEntry(ip.Trim(), note?.Trim() ?? string.Empty, DateTime.UtcNow);
        SaveRules();
    }

    public void RemoveWhitelist(string ip)
    {
        ip = NormalizeIp(ip);
        whitelistedIps.TryRemove(ip.Trim(), out _);
        SaveRules();
    }

    public void Unjail(string ip)
    {
        ip = NormalizeIp(ip);
        lock (stateGate) jailedIps.TryRemove(ip.Trim(), out _);
        lock (stateGate) loginFailures.TryRemove(ip.Trim(), out _);
    }

    // Custom UA Management
    public void AddCustomBlockedUa(string keyword)
    {
        if (string.IsNullOrWhiteSpace(keyword)) return;
        customBlockedUas[keyword.Trim().ToLowerInvariant()] = 1;
        SaveRules();
    }

    public void RemoveCustomBlockedUa(string keyword)
    {
        if (string.IsNullOrWhiteSpace(keyword)) return;
        customBlockedUas.TryRemove(keyword.Trim().ToLowerInvariant(), out _);
        SaveRules();
    }

    public object GetActiveBans()
    {
        CleanupExpired();
        var bans = blacklistedIps.Values
            .OrderByDescending(b => b.AddedUtc)
            .Select(b => new
            {
                ip = b.Ip,
                reason = b.Reason,
                addedUtc = b.AddedUtc,
                expiresUtc = b.ExpiresUtc,
                hitCount = b.HitCount,
                isPermanent = b.IsPermanent
            })
            .ToList();

        var jails = jailedIps
            .Where(j => DateTime.UtcNow <= j.Value.ExpiresUtc)
            .OrderBy(j => j.Value.ExpiresUtc)
            .Select(j => new
            {
                ip = j.Key,
                reason = j.Value.Reason,
                expiresUtc = j.Value.ExpiresUtc,
                remainingSeconds = Math.Max(0, (int)(j.Value.ExpiresUtc - DateTime.UtcNow).TotalSeconds)
            })
            .ToList();

        var locks = loginFailures
            .Where(l => l.Value.Failures >= 5 && DateTime.UtcNow - l.Value.LastAttempt < TimeSpan.FromMinutes(30))
            .Select(l => new
            {
                ip = l.Key,
                failures = l.Value.Failures,
                lastAttemptUtc = l.Value.LastAttempt
            })
            .ToList();

        return new { blacklist = bans, jailed = jails, loginLocked = locks };
    }

    public List<object> GetWhitelist()
    {
        return whitelistedIps.Values
            .OrderByDescending(w => w.AddedUtc)
            .Select(w => (object)new
            {
                ip = w.Ip,
                note = w.Note,
                addedUtc = w.AddedUtc
            })
            .ToList();
    }

    public List<string> GetCustomBlockedUas()
    {
        return customBlockedUas.Keys.OrderBy(k => k).ToList();
    }

    public object GetStatusSnapshot()
    {
        CleanupExpired();
        return new
        {
            publicPort = PublicPort,
            adminPort = AdminPort,
            portsSeparated = PublicPort != AdminPort,
            rateLimitEnabled = RateLimitEnabled,
            rateLimitPerMinute = RateLimitPerMinute,
            autoJailEnabled = AutoJailEnabled,
            autoJailMinutes = AutoJailMinutes,
            autoJailThreshold = AutoJailThreshold,
            uaFilterEnabled = UaFilterEnabled,
            blockEmptyUa = BlockEmptyUa,
            wafAttackDetectionEnabled = WafAttackDetectionEnabled,
            adminLanOnly = AdminLanOnly,
            trustedClients = Array.Empty<string>(),
            blockedUaCount = Interlocked.Read(ref blockedUaCount),
            rateLimitedCount = Interlocked.Read(ref rateLimitedCount),
            autoJailCount = Interlocked.Read(ref autoJailCount),
            blacklistBlockedCount = Interlocked.Read(ref blacklistBlockedCount),
            wafBlockedCount = Interlocked.Read(ref wafBlockedCount),
            adminLanBlockedCount = Interlocked.Read(ref adminLanBlockedCount),
            activeRateLimitedIps = rateCounters.Count,
            activeBlacklistedCount = blacklistedIps.Count(b => !b.Value.IsExpired),
            activeJailedCount = jailedIps.Count(j => DateTime.UtcNow <= j.Value.ExpiresUtc),
            activeWhitelistedCount = whitelistedIps.Count,
            activeLoginBlockedCount = loginFailures.Count(kv => kv.Value.Failures >= 5)
        };
    }

    void CleanupExpired()
    {
        lock (stateGate) CleanupState(Stopwatch.GetTimestamp(), force: true);
        foreach (var kv in blacklistedIps)
            if (kv.Value.IsExpired) ((ICollection<KeyValuePair<string, IpBanEntry>>)blacklistedIps).Remove(kv);
    }

    // Called under stateGate; all counter mutations share this lock so pruning cannot detach an active counter.
    void CleanupState(long timestamp, bool force = false)
    {
        if (!force && timestamp < nextCleanup) return;
        nextCleanup = timestamp + Stopwatch.Frequency * 30;
        var now = DateTime.UtcNow;
        foreach (var kv in rateCounters)
        {
            kv.Value.Cleanup(timestamp);
            if (kv.Value.Count == 0) rateCounters.TryRemove(kv.Key, out _);
        }
        foreach (var kv in abuseCounters)
            if (timestamp - kv.Value.LastSeen >= Stopwatch.Frequency * 60) abuseCounters.TryRemove(kv.Key, out _);
        foreach (var kv in loginFailures)
            if (now - kv.Value.LastAttempt >= TimeSpan.FromMinutes(30)) loginFailures.TryRemove(kv.Key, out _);
        foreach (var kv in jailedIps)
            if (now >= kv.Value.ExpiresUtc) ((ICollection<KeyValuePair<string, (DateTime ExpiresUtc, string Reason)>>)jailedIps).Remove(kv);
    }
    sealed class PersistedRules
    {
        public bool RateLimitEnabled { get; set; }
        public int RateLimitPerMinute { get; set; } = 60;
        public bool AutoJailEnabled { get; set; } = true;
        public int AutoJailMinutes { get; set; } = 15;
        public int AutoJailThreshold { get; set; } = 8;
        public bool UaFilterEnabled { get; set; } = true;
        public bool BlockEmptyUa { get; set; } = true;
        public bool WafAttackDetectionEnabled { get; set; } = true;
        public bool AdminLanOnly { get; set; } = false;
        public List<IpBanEntry> Blacklist { get; set; } = new();
        public List<IpWhitelistEntry> Whitelist { get; set; } = new();
        public List<string> CustomBlockedUas { get; set; } = new();
    }

    public void SaveRules()
    {
        if (rulesFilePath == null) return;
        try
        {
            lock (rulesGate)
            {
                var dir = Path.GetDirectoryName(rulesFilePath);
                if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);

                var data = new PersistedRules
                {
                    RateLimitEnabled = RateLimitEnabled,
                    RateLimitPerMinute = RateLimitPerMinute,
                    AutoJailEnabled = AutoJailEnabled,
                    AutoJailMinutes = AutoJailMinutes,
                    AutoJailThreshold = AutoJailThreshold,
                    UaFilterEnabled = UaFilterEnabled,
                    BlockEmptyUa = BlockEmptyUa,
                    WafAttackDetectionEnabled = WafAttackDetectionEnabled,
                    AdminLanOnly = AdminLanOnly,
                    Blacklist = blacklistedIps.Values.Where(b => !b.IsExpired).ToList(),
                    Whitelist = whitelistedIps.Values.ToList(),
                    CustomBlockedUas = customBlockedUas.Keys.ToList()
                };

                string json = JsonSerializer.Serialize(data, new JsonSerializerOptions { WriteIndented = true });
                string temp = rulesFilePath + ".tmp";
                File.WriteAllText(temp, json);
                File.Move(temp, rulesFilePath, overwrite: true);
            }
        }
        catch { }
    }

    void LoadRules()
    {
        if (rulesFilePath == null || !File.Exists(rulesFilePath)) return;
        try
        {
            lock (rulesGate)
            {
                string json = File.ReadAllText(rulesFilePath);
                var data = JsonSerializer.Deserialize<PersistedRules>(json);
                if (data == null) return;

                RateLimitEnabled = data.RateLimitEnabled;
                if (data.RateLimitPerMinute > 0) RateLimitPerMinute = data.RateLimitPerMinute;
                AutoJailEnabled = data.AutoJailEnabled;
                if (data.AutoJailMinutes > 0) AutoJailMinutes = data.AutoJailMinutes;
                if (data.AutoJailThreshold > 0) AutoJailThreshold = data.AutoJailThreshold;
                UaFilterEnabled = data.UaFilterEnabled;
                BlockEmptyUa = data.BlockEmptyUa;
                WafAttackDetectionEnabled = data.WafAttackDetectionEnabled;
                AdminLanOnly = data.AdminLanOnly;

                blacklistedIps.Clear();
                foreach (var ban in data.Blacklist)
                {
                    if (!ban.IsExpired && IPAddress.TryParse(ban.Ip, out _)) { var ip = NormalizeIp(ban.Ip); blacklistedIps[ip] = ban with { Ip = ip }; }
                }

                whitelistedIps.Clear();
                foreach (var wl in data.Whitelist)
                {
                    if (IPAddress.TryParse(wl.Ip, out _)) { var ip = NormalizeIp(wl.Ip); whitelistedIps[ip] = wl with { Ip = ip }; }
                }

                customBlockedUas.Clear();
                foreach (var ua in data.CustomBlockedUas)
                {
                    customBlockedUas[ua] = 1;
                }
            }
        }
        catch { }
    }

    sealed class IpRateCounter
    {
        readonly Queue<long> timestamps = new();

        public int Count => timestamps.Count;
        public long OldestTimestamp => timestamps.Count > 0 ? timestamps.Peek() : 0;

        public void Cleanup(long now)
        {
            long cutoff = now - (Stopwatch.Frequency * 60);
            while (timestamps.Count > 0 && timestamps.Peek() <= cutoff)
            {
                timestamps.Dequeue();
            }
        }

        public void Record(long now)
        {
            timestamps.Enqueue(now);
        }
    }

    sealed class IpAbuseCounter
    {
        readonly Queue<long> strikes = new();
        public long LastSeen { get; private set; }

        public int RecordAndCount(long now)
        {
            long cutoff = now - (Stopwatch.Frequency * 60);
            LastSeen = now;
            if (strikes.Count >= 100) strikes.Dequeue();
            strikes.Enqueue(now);
            while (strikes.Count > 0 && strikes.Peek() < cutoff)
            {
                strikes.Dequeue();
            }
            return strikes.Count;
        }
    }
}
