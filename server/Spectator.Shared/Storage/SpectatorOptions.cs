namespace Spectator.Shared.Storage;

public sealed class SpectatorOptions
{
    public const string SectionName = "Spectator";

    public string DataDirectory { get; set; } = "./runtime/data";
    public string ProtocolDirectory { get; set; } = "./data/protocol";
    public string ConfigDirectory { get; set; } = "./data/config";

    /// <summary>When true, each account may hold an idle TCP session to reduce query latency (ideal for self-hosted/personal use).</summary>
    public bool KeepAliveEnabled { get; set; }

    /// <summary>Idle timeout before a keep-alive TCP session is automatically closed (10..300s).</summary>
    public int KeepAliveIdleSeconds { get; set; } = 45;

    /// <summary>Overall deadline per watch query (seconds).</summary>
    public int QueryTimeoutSeconds { get; set; } = 60;

    /// <summary>Positive snapshot micro-cache TTL in milliseconds.</summary>
    public int CacheTtlMilliseconds { get; set; } = 1500;

    /// <summary>Internal URL used by Admin API to reach Public API internal control endpoints.</summary>
    public string InternalApiUrl { get; set; } = "http://localhost:5163";

    /// <summary>Shared secret header for /internal/* calls between Admin API and Public API (optional when loopback/Docker internal).</summary>
    public string InternalApiSecret { get; set; } = "";

    public string SpectatorDbPath => Path.Combine(Path.GetFullPath(DataDirectory), "spectator.db");
    public string AnalyticsDbPath => Path.Combine(Path.GetFullPath(DataDirectory), "analytics.db");
    public string CredentialsDirectory => Path.Combine(Path.GetFullPath(DataDirectory), "credentials");

    public int ClampedKeepAliveIdleSeconds => Math.Clamp(KeepAliveIdleSeconds, 10, 300);
    public int ClampedQueryTimeoutSeconds => Math.Clamp(QueryTimeoutSeconds, 10, 120);
    public int ClampedCacheTtlMilliseconds => Math.Clamp(CacheTtlMilliseconds, 0, 10_000);
}
