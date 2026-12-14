using System.Text.Json.Serialization;

namespace Spectator.Shared.Models;

/// <summary>Account login handoff JSON exported by AccountCredentialMod.</summary>
public sealed record AuthHandoff(
    string Nonce,
    DateTime CapturedUtc,
    string Host,
    int Port,
    string ClientVersion,
    string ConnectRequestBase64,
    int ProtocolVersion1 = 1,
    int ProtocolVersion2 = 0,
    int ProtocolVersion3 = 0);

/// <summary>Strongly-typed card item returned by /query (100% compatible with HandViewerMod).</summary>
public sealed record CardDto(
    int CardUid,
    int CardId,
    int PurifyNum,
    bool IsTemp,
    int BattleCost,
    string? Name,
    string? Description,
    int? BaseCost);

/// <summary>Strongly-typed player item returned by /query (100% compatible with HandViewerMod).</summary>
public sealed record PlayerHandDto(
    string PlayerId,
    int Slot,
    string? Nick,
    int? HeroId,
    string? HeroName,
    int? Hp,
    int? MaxHp,
    int? Gold,
    int? Attack,
    int? Defense,
    bool HandKnown,
    int? HandCount,
    string? HandReason,
    IReadOnlyList<CardDto> Cards);

/// <summary>Strongly-typed official PVE spectator snapshot returned by /query.</summary>
public sealed record SpectatorSnapshotDto(
    string Mode,
    bool OfficialSpectating,
    string Status,
    string? Reason,
    DateTime SampledUtc,
    string RoomId,
    string PlayerId,
    int? HandCount,
    IReadOnlyList<CardDto> Cards,
    IReadOnlyList<PlayerHandDto> Players);

/// <summary>Structured error payload returned by /query on failure (100% compatible with HandViewerMod).</summary>
public sealed record QueryErrorResponse(
    string Error,
    string Message,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Category = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] int? ServerError = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? ServerMessage = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Client = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Version = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? UpgradeMessage = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? LatestVersion = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? UpgradeUrl = null);

public sealed record AccountRecord(
    string Id,
    string Label,
    bool Enabled,
    DateTime CreatedUtc,
    DateTime? LastTestUtc,
    DateTime? LastSuccessUtc,
    DateTime? LastFailureUtc,
    DateTime? CooldownUntilUtc,
    string? LastError,
    long SuccessCount,
    long FailureCount,
    long KickCount,
    int ConsecutiveFailures);

public sealed record AccountStatusDto(
    string Id,
    string Label,
    bool Enabled,
    bool HasCredentials,
    string? Host,
    int? Port,
    string? ClientVersion,
    DateTime? CapturedUtc,
    DateTime CreatedUtc,
    DateTime? LastTestUtc,
    DateTime? LastSuccessUtc,
    DateTime? LastFailureUtc,
    DateTime? CooldownUntilUtc,
    string? LastError,
    long SuccessCount,
    long FailureCount,
    long KickCount,
    int ConsecutiveFailures,
    int InFlight,
    bool KeepAliveConnected,
    int AcceptedVersion1,
    int AcceptedVersion2,
    int ServerVersion1,
    int ServerVersion2,
    bool IsAvailable);

public sealed record AccountPoolSummaryDto(
    int TotalAccounts,
    int AvailableAccounts,
    bool KeepAliveEnabled,
    int KeepAliveIdleSeconds,
    int ObservedServerVersion1,
    int ObservedServerVersion2,
    IReadOnlyList<AccountStatusDto> Accounts);

public sealed record AccountTestResultDto(
    bool Ok,
    string Message,
    string? Error,
    long DurationMs,
    AccountStatusDto? Account);

public sealed record EndpointSwitchDto(
    string Key,
    string Method,
    string Path,
    string Label,
    string Group,
    bool Enabled,
    int StatusCode,
    string Message,
    DateTime UpdatedUtc);

public sealed record ClientPolicyDto(
    string Client,
    string Version,
    bool Blocked,
    int? RateLimitPerMinute,
    string? UpgradeMessage,
    string? LatestVersion,
    string? UpgradeUrl,
    DateTime UpdatedUtc);

public sealed record SecurityConfigDto(
    bool RateLimitEnabled,
    int RateLimitPerMinute,
    bool BlockEmptyUa,
    bool UaFilterEnabled,
    bool? KeepAliveEnabledOverride,
    int? KeepAliveIdleSecondsOverride,
    bool EffectiveKeepAliveEnabled,
    int EffectiveKeepAliveIdleSeconds,
    DateTime UpdatedUtc);

public sealed record IpRuleDto(
    string Ip,
    string Kind,
    string Reason,
    DateTime CreatedUtc,
    DateTime? ExpiresUtc,
    long HitCount);

public sealed record PublicSystemStatusDto(
    string Service,
    string Version,
    bool Ready,
    int AvailableAccounts,
    int TotalAccounts,
    bool KeepAliveEnabled,
    long UptimeSeconds,
    DateTimeOffset TimestampUtc);

public sealed record RuntimeDiagnosticsDto(
    string Service,
    string Version,
    string Framework,
    string Os,
    DateTimeOffset StartedAtUtc,
    long UptimeSeconds,
    bool ProtocolLoaded,
    string? ProtocolAssemblyVersion,
    string? ProtocolMvid,
    int CardCount,
    int HeroCount,
    bool KeepAliveEnabled,
    int KeepAliveIdleSeconds,
    int ActiveKeepAliveSessions,
    int AvailableAccounts,
    int TotalAccounts,
    int ObservedServerVersion1,
    int ObservedServerVersion2);
