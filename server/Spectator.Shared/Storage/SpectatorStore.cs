using System.Globalization;
using System.Net;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Options;
using Spectator.Shared.Analytics;
using Spectator.Shared.Models;

namespace Spectator.Shared.Storage;

/// <summary>
/// Single SQLite (WAL) configuration and state store shared by Public API and Admin API.
/// Stores account metadata, endpoint switches, client version policies, security config, and IP rules.
/// </summary>
public sealed class SpectatorStore
{
    public sealed record EndpointDefinition(string Key, string Method, string Path, string Label, string Group, string DefaultMessage);

    public static readonly IReadOnlyList<EndpointDefinition> ControllableEndpoints =
    [
        new("page:/", "GET", "/", "公开观战查手牌页", "网页页面", "<h3>服务维护中</h3><p>公开查手牌网页暂时关闭，请稍后访问或使用 HandViewerMod。</p>"),
        new("page:/docs", "GET", "/docs", "在线 API 文档页", "网页页面", "<h3>文档维护中</h3><p>API 文档页面暂时关闭，请稍后重试。</p>"),
        new("api:GET:/query", "GET", "/query", "查手牌接口 (GET /query)", "查牌接口", "查手牌接口暂时维护中，请稍后重试。"),
        new("api:POST:/query", "POST", "/query", "查手牌接口 (POST /query)", "查牌接口", "查手牌接口暂时维护中，请稍后重试。"),
        new("api:GET:/api/system", "GET", "/api/system", "公开系统状态 (/api/system)", "系统接口", "系统状态接口暂时关闭。"),
        new("api:GET:/scalar", "GET", "/scalar", "OpenAPI 调试页 (/scalar)", "系统接口", "OpenAPI 调试页暂时关闭。"),
    ];

    private static readonly HashSet<string> AllowedClients = new(StringComparer.OrdinalIgnoreCase)
    {
        "AstralParty.Toys",
        "HandViewerMod",
    };

    private readonly string dbPath;
    private readonly SpectatorOptions options;

    public SpectatorStore(IOptions<SpectatorOptions> options)
    {
        this.options = options.Value;
        dbPath = this.options.SpectatorDbPath;
        InitializeSchema();
    }

    public SpectatorStore(string dbPath, SpectatorOptions? options = null)
    {
        this.dbPath = Path.GetFullPath(dbPath);
        this.options = options ?? new SpectatorOptions { DataDirectory = Path.GetDirectoryName(this.dbPath) ?? "." };
        InitializeSchema();
    }

    private void InitializeSchema()
    {
        using var conn = SqliteHelper.Open(dbPath);
        using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            CREATE TABLE IF NOT EXISTS accounts (
                id TEXT PRIMARY KEY,
                label TEXT NOT NULL,
                enabled INTEGER NOT NULL DEFAULT 1,
                created_utc TEXT NOT NULL,
                last_test_utc TEXT NULL,
                last_success_utc TEXT NULL,
                last_failure_utc TEXT NULL,
                cooldown_until_utc TEXT NULL,
                last_error TEXT NULL,
                success_count INTEGER NOT NULL DEFAULT 0,
                failure_count INTEGER NOT NULL DEFAULT 0,
                kick_count INTEGER NOT NULL DEFAULT 0,
                consecutive_failures INTEGER NOT NULL DEFAULT 0
            );

            CREATE TABLE IF NOT EXISTS endpoint_switches (
                endpoint_key TEXT PRIMARY KEY,
                enabled INTEGER NOT NULL DEFAULT 1,
                status_code INTEGER NOT NULL DEFAULT 503,
                message TEXT NOT NULL,
                updated_utc TEXT NOT NULL
            );

            CREATE TABLE IF NOT EXISTS client_policies (
                client TEXT NOT NULL,
                version TEXT NOT NULL,
                blocked INTEGER NOT NULL DEFAULT 0,
                rate_limit_per_minute INTEGER NULL,
                upgrade_message TEXT NULL,
                latest_version TEXT NULL,
                upgrade_url TEXT NULL,
                updated_utc TEXT NOT NULL,
                PRIMARY KEY (client, version)
            );

            CREATE TABLE IF NOT EXISTS security_settings (
                id INTEGER PRIMARY KEY CHECK (id = 1),
                rate_limit_enabled INTEGER NOT NULL DEFAULT 0,
                rate_limit_per_minute INTEGER NOT NULL DEFAULT 60,
                block_empty_ua INTEGER NOT NULL DEFAULT 1,
                ua_filter_enabled INTEGER NOT NULL DEFAULT 1,
                keep_alive_enabled INTEGER NULL,
                keep_alive_idle_seconds INTEGER NULL,
                updated_utc TEXT NOT NULL
            );

            CREATE TABLE IF NOT EXISTS ip_rules (
                ip TEXT PRIMARY KEY,
                kind TEXT NOT NULL CHECK (kind IN ('ban', 'allow')),
                reason TEXT NOT NULL DEFAULT '',
                created_utc TEXT NOT NULL,
                expires_utc TEXT NULL,
                hit_count INTEGER NOT NULL DEFAULT 0
            );
            """;
        cmd.ExecuteNonQuery();

        // Ensure default account exists on fresh start
        using var countCmd = conn.CreateCommand();
        countCmd.CommandText = "SELECT COUNT(1) FROM accounts;";
        var accountCount = Convert.ToInt64(countCmd.ExecuteScalar(), CultureInfo.InvariantCulture);
        if (accountCount == 0)
        {
            using var insertAcc = conn.CreateCommand();
            insertAcc.CommandText = """
                INSERT OR IGNORE INTO accounts (id, label, enabled, created_utc)
                VALUES ('default', '默认账号', 1, $now);
                """;
            insertAcc.Parameters.AddWithValue("$now", DateTime.UtcNow.ToString("O"));
            insertAcc.ExecuteNonQuery();
        }

        // Ensure security settings singleton row exists
        using var insertSec = conn.CreateCommand();
        insertSec.CommandText = """
            INSERT OR IGNORE INTO security_settings
                (id, rate_limit_enabled, rate_limit_per_minute, block_empty_ua, ua_filter_enabled, updated_utc)
            VALUES (1, 0, 60, 1, 1, $now);
            """;
        insertSec.Parameters.AddWithValue("$now", DateTime.UtcNow.ToString("O"));
        insertSec.ExecuteNonQuery();
    }

    // -------------------------------------------------------------------------
    // Accounts
    // -------------------------------------------------------------------------

    public IReadOnlyList<AccountRecord> ListAccounts()
    {
        using var conn = SqliteHelper.Open(dbPath);
        using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            SELECT id, label, enabled, created_utc, last_test_utc, last_success_utc,
                   last_failure_utc, cooldown_until_utc, last_error,
                   success_count, failure_count, kick_count, consecutive_failures
            FROM accounts
            ORDER BY id COLLATE NOCASE;
            """;
        using var reader = cmd.ExecuteReader();
        var list = new List<AccountRecord>();
        while (reader.Read())
        {
            list.Add(ReadAccount(reader));
        }
        return list;
    }

    public AccountRecord? GetAccount(string id)
    {
        id = CredentialStore.ValidateAccountId(id);
        using var conn = SqliteHelper.Open(dbPath);
        using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            SELECT id, label, enabled, created_utc, last_test_utc, last_success_utc,
                   last_failure_utc, cooldown_until_utc, last_error,
                   success_count, failure_count, kick_count, consecutive_failures
            FROM accounts
            WHERE id = $id COLLATE NOCASE;
            """;
        cmd.Parameters.AddWithValue("$id", id);
        using var reader = cmd.ExecuteReader();
        return reader.Read() ? ReadAccount(reader) : null;
    }

    public AccountRecord CreateAccount(string id, string? label)
    {
        id = CredentialStore.ValidateAccountId(id);
        var cleanLabel = (label ?? "").Trim();
        if (cleanLabel.Length > 64) throw new ArgumentException("Label must be at most 64 characters.");
        if (cleanLabel.Length == 0) cleanLabel = id;

        using var conn = SqliteHelper.Open(dbPath);
        using var exists = conn.CreateCommand();
        exists.CommandText = "SELECT COUNT(1) FROM accounts WHERE id = $id COLLATE NOCASE;";
        exists.Parameters.AddWithValue("$id", id);
        if (Convert.ToInt64(exists.ExecuteScalar(), CultureInfo.InvariantCulture) > 0)
            throw new ArgumentException($"Account '{id}' already exists.");

        var now = DateTime.UtcNow;
        using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            INSERT INTO accounts (id, label, enabled, created_utc)
            VALUES ($id, $label, 1, $now);
            """;
        cmd.Parameters.AddWithValue("$id", id);
        cmd.Parameters.AddWithValue("$label", cleanLabel);
        cmd.Parameters.AddWithValue("$now", now.ToString("O"));
        cmd.ExecuteNonQuery();

        return GetAccount(id)!;
    }

    public AccountRecord UpdateAccount(string id, string? label, bool? enabled)
    {
        id = CredentialStore.ValidateAccountId(id);
        var existing = GetAccount(id) ?? throw new KeyNotFoundException($"Account '{id}' not found.");
        var nextLabel = string.IsNullOrWhiteSpace(label) ? existing.Label : label.Trim();
        if (nextLabel.Length > 64) throw new ArgumentException("Label must be at most 64 characters.");
        var nextEnabled = enabled ?? existing.Enabled;

        using var conn = SqliteHelper.Open(dbPath);
        using var cmd = conn.CreateCommand();
        if (enabled == true)
        {
            cmd.CommandText = """
                UPDATE accounts
                SET label = $label, enabled = 1, cooldown_until_utc = NULL, consecutive_failures = 0
                WHERE id = $id COLLATE NOCASE;
                """;
        }
        else
        {
            cmd.CommandText = """
                UPDATE accounts
                SET label = $label, enabled = $enabled
                WHERE id = $id COLLATE NOCASE;
                """;
            cmd.Parameters.AddWithValue("$enabled", nextEnabled ? 1 : 0);
        }
        cmd.Parameters.AddWithValue("$label", nextLabel);
        cmd.Parameters.AddWithValue("$id", id);
        cmd.ExecuteNonQuery();

        return GetAccount(id)!;
    }

    public void DeleteAccount(string id)
    {
        id = CredentialStore.ValidateAccountId(id);
        using var conn = SqliteHelper.Open(dbPath);
        using var countCmd = conn.CreateCommand();
        countCmd.CommandText = "SELECT COUNT(1) FROM accounts;";
        if (Convert.ToInt64(countCmd.ExecuteScalar(), CultureInfo.InvariantCulture) <= 1)
            throw new InvalidOperationException("至少需要保留一个账号。");

        using var cmd = conn.CreateCommand();
        cmd.CommandText = "DELETE FROM accounts WHERE id = $id COLLATE NOCASE;";
        cmd.Parameters.AddWithValue("$id", id);
        if (cmd.ExecuteNonQuery() == 0)
            throw new KeyNotFoundException($"Account '{id}' not found.");
    }

    public void RecordAccountSuccess(string id, bool countAsQuerySuccess)
    {
        var now = DateTime.UtcNow.ToString("O");
        using var conn = SqliteHelper.Open(dbPath);
        using var cmd = conn.CreateCommand();
        cmd.CommandText = countAsQuerySuccess
            ? """
              UPDATE accounts
              SET last_success_utc = $now, success_count = success_count + 1,
                  consecutive_failures = 0, cooldown_until_utc = NULL, last_error = NULL
              WHERE id = $id COLLATE NOCASE;
              """
            : """
              UPDATE accounts
              SET consecutive_failures = 0, cooldown_until_utc = NULL, last_error = NULL
              WHERE id = $id COLLATE NOCASE;
              """;
        cmd.Parameters.AddWithValue("$now", now);
        cmd.Parameters.AddWithValue("$id", id);
        cmd.ExecuteNonQuery();
    }

    public void RecordAccountTest(string id)
    {
        using var conn = SqliteHelper.Open(dbPath);
        using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            UPDATE accounts
            SET last_test_utc = $now, cooldown_until_utc = NULL, consecutive_failures = 0, last_error = NULL
            WHERE id = $id COLLATE NOCASE;
            """;
        cmd.Parameters.AddWithValue("$now", DateTime.UtcNow.ToString("O"));
        cmd.Parameters.AddWithValue("$id", id);
        cmd.ExecuteNonQuery();
    }

    public void RecordAccountFailure(string id, string error, bool kick, DateTime? cooldownUntilUtc)
    {
        var now = DateTime.UtcNow;
        using var conn = SqliteHelper.Open(dbPath);
        using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            UPDATE accounts
            SET last_failure_utc = $now,
                failure_count = failure_count + 1,
                kick_count = kick_count + $kick,
                consecutive_failures = consecutive_failures + 1,
                last_error = $error,
                cooldown_until_utc = COALESCE($cooldown,
                    CASE WHEN $kick = 1 OR consecutive_failures + 1 >= 3 THEN $autoCooldown ELSE cooldown_until_utc END)
            WHERE id = $id COLLATE NOCASE;
            """;
        cmd.Parameters.AddWithValue("$now", now.ToString("O"));
        cmd.Parameters.AddWithValue("$kick", kick ? 1 : 0);
        cmd.Parameters.AddWithValue("$error", error.Length > 128 ? error[..128] : error);
        cmd.Parameters.AddWithValue("$cooldown", (object?)cooldownUntilUtc?.ToString("O") ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$autoCooldown", now.AddSeconds(60).ToString("O"));
        cmd.Parameters.AddWithValue("$id", id);
        cmd.ExecuteNonQuery();
    }

    // -------------------------------------------------------------------------
    // Endpoint Switches
    // -------------------------------------------------------------------------

    public IReadOnlyList<EndpointSwitchDto> ListEndpointSwitches()
    {
        var overrides = new Dictionary<string, (bool Enabled, int StatusCode, string Message, DateTime UpdatedUtc)>(StringComparer.OrdinalIgnoreCase);
        using var conn = SqliteHelper.Open(dbPath);
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT endpoint_key, enabled, status_code, message, updated_utc FROM endpoint_switches;";
        using var reader = cmd.ExecuteReader();
        while (reader.Read())
        {
            overrides[reader.GetString(0)] = (
                reader.GetInt32(1) != 0,
                reader.GetInt32(2),
                reader.GetString(3),
                ParseUtc(reader.GetString(4)));
        }

        return ControllableEndpoints.Select(def =>
        {
            if (overrides.TryGetValue(def.Key, out var row))
            {
                return new EndpointSwitchDto(def.Key, def.Method, def.Path, def.Label, def.Group,
                    row.Enabled, row.StatusCode, row.Message, row.UpdatedUtc);
            }
            return new EndpointSwitchDto(def.Key, def.Method, def.Path, def.Label, def.Group,
                true, 503, def.DefaultMessage, DateTime.UnixEpoch);
        }).ToArray();
    }

    public EndpointSwitchDto UpsertEndpointSwitch(string key, bool enabled, int statusCode, string message)
    {
        var def = ControllableEndpoints.FirstOrDefault(e => e.Key.Equals(key, StringComparison.OrdinalIgnoreCase))
            ?? throw new ArgumentException($"Unknown endpoint switch '{key}'.");
        if (statusCode is < 400 or > 599)
            throw new ArgumentException("Status code must be between 400 and 599.");
        var cleanMessage = (message ?? "").Trim();
        if (cleanMessage.Length is < 1 or > 4000)
            throw new ArgumentException("Message must be 1 to 4000 characters.");

        var now = DateTime.UtcNow;
        using var conn = SqliteHelper.Open(dbPath);
        using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            INSERT INTO endpoint_switches (endpoint_key, enabled, status_code, message, updated_utc)
            VALUES ($key, $enabled, $code, $msg, $now)
            ON CONFLICT(endpoint_key) DO UPDATE SET
                enabled = excluded.enabled,
                status_code = excluded.status_code,
                message = excluded.message,
                updated_utc = excluded.updated_utc;
            """;
        cmd.Parameters.AddWithValue("$key", def.Key);
        cmd.Parameters.AddWithValue("$enabled", enabled ? 1 : 0);
        cmd.Parameters.AddWithValue("$code", statusCode);
        cmd.Parameters.AddWithValue("$msg", cleanMessage);
        cmd.Parameters.AddWithValue("$now", now.ToString("O"));
        cmd.ExecuteNonQuery();

        return new EndpointSwitchDto(def.Key, def.Method, def.Path, def.Label, def.Group, enabled, statusCode, cleanMessage, now);
    }

    // -------------------------------------------------------------------------
    // Client Version Policies
    // -------------------------------------------------------------------------

    public IReadOnlyList<ClientPolicyDto> ListClientPolicies()
    {
        using var conn = SqliteHelper.Open(dbPath);
        using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            SELECT client, version, blocked, rate_limit_per_minute, upgrade_message,
                   latest_version, upgrade_url, updated_utc
            FROM client_policies
            ORDER BY client, version;
            """;
        using var reader = cmd.ExecuteReader();
        var list = new List<ClientPolicyDto>();
        while (reader.Read())
        {
            list.Add(new ClientPolicyDto(
                reader.GetString(0),
                reader.GetString(1),
                reader.GetInt32(2) != 0,
                reader.IsDBNull(3) ? null : reader.GetInt32(3),
                reader.IsDBNull(4) ? null : reader.GetString(4),
                reader.IsDBNull(5) ? null : reader.GetString(5),
                reader.IsDBNull(6) ? null : reader.GetString(6),
                ParseUtc(reader.GetString(7))));
        }
        return list;
    }

    public ClientPolicyDto UpsertClientPolicy(
        string client,
        string version,
        bool blocked,
        int? rateLimitPerMinute,
        string? upgradeMessage,
        string? latestVersion,
        string? upgradeUrl)
    {
        var cleanClient = (client ?? "").Trim();
        if (!AllowedClients.Contains(cleanClient))
            throw new ArgumentException("Client must be 'AstralParty.Toys' or 'HandViewerMod'.");
        cleanClient = cleanClient.Equals("HandViewerMod", StringComparison.OrdinalIgnoreCase)
            ? "HandViewerMod" : "AstralParty.Toys";

        var normalizedVersion = ModClientIdentity.NormalizeVersion(version);
        if (rateLimitPerMinute is < 1 or > 600)
            throw new ArgumentException("rateLimitPerMinute must be null or 1..600.");

        var cleanMessage = string.IsNullOrWhiteSpace(upgradeMessage) ? null : upgradeMessage.Trim();
        if (cleanMessage is { Length: > 300 })
            throw new ArgumentException("upgradeMessage must be at most 300 characters.");

        var cleanLatest = string.IsNullOrWhiteSpace(latestVersion) ? null : ModClientIdentity.NormalizeVersion(latestVersion);
        string? cleanUrl = null;
        if (!string.IsNullOrWhiteSpace(upgradeUrl))
        {
            var trimmed = upgradeUrl.Trim();
            if (!Uri.TryCreate(trimmed, UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps)
                throw new ArgumentException("upgradeUrl must be an HTTPS URL.");
            cleanUrl = uri.AbsoluteUri;
        }

        var now = DateTime.UtcNow;
        using var conn = SqliteHelper.Open(dbPath);
        using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            INSERT INTO client_policies
                (client, version, blocked, rate_limit_per_minute, upgrade_message, latest_version, upgrade_url, updated_utc)
            VALUES ($client, $version, $blocked, $rl, $msg, $latest, $url, $now)
            ON CONFLICT(client, version) DO UPDATE SET
                blocked = excluded.blocked,
                rate_limit_per_minute = excluded.rate_limit_per_minute,
                upgrade_message = excluded.upgrade_message,
                latest_version = excluded.latest_version,
                upgrade_url = excluded.upgrade_url,
                updated_utc = excluded.updated_utc;
            """;
        cmd.Parameters.AddWithValue("$client", cleanClient);
        cmd.Parameters.AddWithValue("$version", normalizedVersion);
        cmd.Parameters.AddWithValue("$blocked", blocked ? 1 : 0);
        cmd.Parameters.AddWithValue("$rl", (object?)rateLimitPerMinute ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$msg", (object?)cleanMessage ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$latest", (object?)cleanLatest ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$url", (object?)cleanUrl ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$now", now.ToString("O"));
        cmd.ExecuteNonQuery();

        return new ClientPolicyDto(cleanClient, normalizedVersion, blocked, rateLimitPerMinute, cleanMessage, cleanLatest, cleanUrl, now);
    }

    public bool RemoveClientPolicy(string client, string version)
    {
        var normalizedVersion = ModClientIdentity.NormalizeVersion(version);
        using var conn = SqliteHelper.Open(dbPath);
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "DELETE FROM client_policies WHERE client = $client COLLATE NOCASE AND version = $version;";
        cmd.Parameters.AddWithValue("$client", (client ?? "").Trim());
        cmd.Parameters.AddWithValue("$version", normalizedVersion);
        return cmd.ExecuteNonQuery() > 0;
    }

    // -------------------------------------------------------------------------
    // Security Settings & IP Rules
    // -------------------------------------------------------------------------

    public SecurityConfigDto GetSecurityConfig()
    {
        using var conn = SqliteHelper.Open(dbPath);
        using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            SELECT rate_limit_enabled, rate_limit_per_minute, block_empty_ua, ua_filter_enabled,
                   keep_alive_enabled, keep_alive_idle_seconds, updated_utc
            FROM security_settings WHERE id = 1;
            """;
        using var reader = cmd.ExecuteReader();
        if (!reader.Read())
        {
            return new SecurityConfigDto(false, 60, true, true, null, null,
                options.KeepAliveEnabled, options.ClampedKeepAliveIdleSeconds, DateTime.UtcNow);
        }

        bool? keepAliveOverride = reader.IsDBNull(4) ? null : reader.GetInt32(4) != 0;
        int? idleOverride = reader.IsDBNull(5) ? null : Math.Clamp(reader.GetInt32(5), 10, 300);

        return new SecurityConfigDto(
            RateLimitEnabled: reader.GetInt32(0) != 0,
            RateLimitPerMinute: Math.Clamp(reader.GetInt32(1), 1, 600),
            BlockEmptyUa: reader.GetInt32(2) != 0,
            UaFilterEnabled: reader.GetInt32(3) != 0,
            KeepAliveEnabledOverride: keepAliveOverride,
            KeepAliveIdleSecondsOverride: idleOverride,
            EffectiveKeepAliveEnabled: keepAliveOverride ?? options.KeepAliveEnabled,
            EffectiveKeepAliveIdleSeconds: idleOverride ?? options.ClampedKeepAliveIdleSeconds,
            UpdatedUtc: ParseUtc(reader.GetString(6)));
    }

    public SecurityConfigDto UpdateSecurityConfig(
        bool rateLimitEnabled,
        int rateLimitPerMinute,
        bool blockEmptyUa,
        bool uaFilterEnabled,
        bool? keepAliveEnabledOverride,
        int? keepAliveIdleSecondsOverride)
    {
        var clampedRate = Math.Clamp(rateLimitPerMinute, 1, 600);
        int? clampedIdle = keepAliveIdleSecondsOverride.HasValue
            ? Math.Clamp(keepAliveIdleSecondsOverride.Value, 10, 300)
            : null;
        var now = DateTime.UtcNow;

        using var conn = SqliteHelper.Open(dbPath);
        using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            UPDATE security_settings
            SET rate_limit_enabled = $rle,
                rate_limit_per_minute = $rlpm,
                block_empty_ua = $beu,
                ua_filter_enabled = $uaf,
                keep_alive_enabled = $kae,
                keep_alive_idle_seconds = $kai,
                updated_utc = $now
            WHERE id = 1;
            """;
        cmd.Parameters.AddWithValue("$rle", rateLimitEnabled ? 1 : 0);
        cmd.Parameters.AddWithValue("$rlpm", clampedRate);
        cmd.Parameters.AddWithValue("$beu", blockEmptyUa ? 1 : 0);
        cmd.Parameters.AddWithValue("$uaf", uaFilterEnabled ? 1 : 0);
        cmd.Parameters.AddWithValue("$kae", keepAliveEnabledOverride.HasValue ? (keepAliveEnabledOverride.Value ? 1 : 0) : DBNull.Value);
        cmd.Parameters.AddWithValue("$kai", (object?)clampedIdle ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$now", now.ToString("O"));
        cmd.ExecuteNonQuery();

        return GetSecurityConfig();
    }

    public IReadOnlyList<IpRuleDto> ListIpRules(string? kind = null)
    {
        using var conn = SqliteHelper.Open(dbPath);
        using var cmd = conn.CreateCommand();
        cmd.CommandText = string.IsNullOrEmpty(kind)
            ? "SELECT ip, kind, reason, created_utc, expires_utc, hit_count FROM ip_rules ORDER BY created_utc DESC;"
            : "SELECT ip, kind, reason, created_utc, expires_utc, hit_count FROM ip_rules WHERE kind = $kind ORDER BY created_utc DESC;";
        if (!string.IsNullOrEmpty(kind)) cmd.Parameters.AddWithValue("$kind", kind);
        using var reader = cmd.ExecuteReader();
        var list = new List<IpRuleDto>();
        var now = DateTime.UtcNow;
        while (reader.Read())
        {
            DateTime? expires = reader.IsDBNull(4) ? null : ParseUtc(reader.GetString(4));
            if (expires.HasValue && expires.Value <= now) continue;
            list.Add(new IpRuleDto(
                reader.GetString(0),
                reader.GetString(1),
                reader.GetString(2),
                ParseUtc(reader.GetString(3)),
                expires,
                reader.GetInt64(5)));
        }
        return list;
    }

    public IpRuleDto UpsertIpRule(string ip, string kind, string? reason, int? durationHours)
    {
        if (!IPAddress.TryParse((ip ?? "").Trim(), out var parsed))
            throw new ArgumentException("Invalid IP address.");
        if (parsed.IsIPv4MappedToIPv6) parsed = parsed.MapToIPv4();
        var cleanIp = parsed.ToString();

        var cleanKind = (kind ?? "").Trim().ToLowerInvariant();
        if (cleanKind is not ("ban" or "allow"))
            throw new ArgumentException("Kind must be 'ban' or 'allow'.");

        var cleanReason = (reason ?? "").Trim();
        if (cleanReason.Length > 200) cleanReason = cleanReason[..200];

        var now = DateTime.UtcNow;
        DateTime? expires = cleanKind == "ban" && durationHours is > 0
            ? now.AddHours(Math.Clamp(durationHours.Value, 1, 24 * 365))
            : null;

        using var conn = SqliteHelper.Open(dbPath);
        using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            INSERT INTO ip_rules (ip, kind, reason, created_utc, expires_utc, hit_count)
            VALUES ($ip, $kind, $reason, $now, $expires, 0)
            ON CONFLICT(ip) DO UPDATE SET
                kind = excluded.kind,
                reason = excluded.reason,
                created_utc = excluded.created_utc,
                expires_utc = excluded.expires_utc;
            """;
        cmd.Parameters.AddWithValue("$ip", cleanIp);
        cmd.Parameters.AddWithValue("$kind", cleanKind);
        cmd.Parameters.AddWithValue("$reason", cleanReason);
        cmd.Parameters.AddWithValue("$now", now.ToString("O"));
        cmd.Parameters.AddWithValue("$expires", (object?)expires?.ToString("O") ?? DBNull.Value);
        cmd.ExecuteNonQuery();

        return new IpRuleDto(cleanIp, cleanKind, cleanReason, now, expires, 0);
    }

    public bool RemoveIpRule(string ip)
    {
        var cleanIp = (ip ?? "").Trim();
        if (IPAddress.TryParse(cleanIp, out var parsed))
        {
            if (parsed.IsIPv4MappedToIPv6) parsed = parsed.MapToIPv4();
            cleanIp = parsed.ToString();
        }
        using var conn = SqliteHelper.Open(dbPath);
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "DELETE FROM ip_rules WHERE ip = $ip;";
        cmd.Parameters.AddWithValue("$ip", cleanIp);
        return cmd.ExecuteNonQuery() > 0;
    }

    public void IncrementIpHit(string ip)
    {
        try
        {
            using var conn = SqliteHelper.Open(dbPath);
            using var cmd = conn.CreateCommand();
            cmd.CommandText = "UPDATE ip_rules SET hit_count = hit_count + 1 WHERE ip = $ip;";
            cmd.Parameters.AddWithValue("$ip", ip);
            cmd.ExecuteNonQuery();
        }
        catch { /* best-effort telemetry */ }
    }

    private static AccountRecord ReadAccount(SqliteDataReader r) => new(
        Id: r.GetString(0),
        Label: r.GetString(1),
        Enabled: r.GetInt32(2) != 0,
        CreatedUtc: ParseUtc(r.GetString(3)),
        LastTestUtc: r.IsDBNull(4) ? null : ParseUtc(r.GetString(4)),
        LastSuccessUtc: r.IsDBNull(5) ? null : ParseUtc(r.GetString(5)),
        LastFailureUtc: r.IsDBNull(6) ? null : ParseUtc(r.GetString(6)),
        CooldownUntilUtc: r.IsDBNull(7) ? null : ParseUtc(r.GetString(7)),
        LastError: r.IsDBNull(8) ? null : r.GetString(8),
        SuccessCount: r.GetInt64(9),
        FailureCount: r.GetInt64(10),
        KickCount: r.GetInt64(11),
        ConsecutiveFailures: r.GetInt32(12));

    private static DateTime ParseUtc(string value) =>
        DateTime.Parse(value, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind).ToUniversalTime();
}
