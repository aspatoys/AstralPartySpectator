namespace Spectator.Api.Engine;

public sealed class OfficialRpcException(short code, short command = 0)
    : InvalidOperationException("Official server rejected the request.")
{
    public short Code { get; } = code;
    public short Command { get; } = command;
}

public sealed class UnsupportedSpectatorModeException()
    : InvalidOperationException("Only multiplayer PVE spectator rooms are supported.");

public sealed class UnsupportedResourceVersionException(
    int serverVersion1,
    int serverVersion2,
    int acceptedVersion1,
    int acceptedVersion2)
    : Exception($"Official server resource version {serverVersion1}.{serverVersion2} exceeds accepted {acceptedVersion1}.{acceptedVersion2}.")
{
    public int ServerVersion1 { get; } = serverVersion1;
    public int ServerVersion2 { get; } = serverVersion2;
    public int AcceptedVersion1 { get; } = acceptedVersion1;
    public int AcceptedVersion2 { get; } = acceptedVersion2;
}

public sealed class AccountUnavailableException(string reason, TimeSpan? retryAfter = null)
    : InvalidOperationException(reason)
{
    public string Reason { get; } = reason;
    public TimeSpan? RetryAfter { get; } = retryAfter;
}

public sealed class SessionKickedException(string message = "Official server disconnected the account.")
    : IOException(message);

public sealed class CredentialExpiredException(DateTime? expiresUtc = null)
    : InvalidOperationException("Account login credential has expired.")
{
    public DateTime? ExpiresUtc { get; } = expiresUtc;
}

public sealed class QueryBusyException() : Exception("Query concurrency capacity reached.");

public static class ServerErrorMessages
{
    public static string? Describe(short? code) => code switch
    {
        11001 => "房间无法加入，请重试。",
        11079 => "房间尚未开始。",
        11080 => "房间已经结束。",
        11081 => "观战码无效、已过期，或对应房间当前不可观战。",
        11082 => "观战人数已满。",
        11083 => "房间内有玩家离线，暂时无法观战。",
        12014 => "请求过于频繁，请稍后重试。",
        _ => code is null ? null : $"官方服务器拒绝请求（{code}）。",
    };
}
