namespace StandaloneSpectator;

/// <summary>
/// The official server announced a resource version newer than the exported credentials accept.
/// The game rejects such connections as well, so the credentials have to be exported again.
/// </summary>
public sealed class UnsupportedResourceVersionException : Exception
{
    public UnsupportedResourceVersionException(int serverVersion1, int serverVersion2, int acceptedVersion1, int acceptedVersion2)
        : base($"Official server resource version {serverVersion1}.{serverVersion2} exceeds the accepted {acceptedVersion1}.{acceptedVersion2}.")
    {
        ServerVersion1 = serverVersion1; ServerVersion2 = serverVersion2;
        AcceptedVersion1 = acceptedVersion1; AcceptedVersion2 = acceptedVersion2;
    }

    public int ServerVersion1 { get; }
    public int ServerVersion2 { get; }
    public int AcceptedVersion1 { get; }
    public int AcceptedVersion2 { get; }
}

/// <summary>No account can serve the request right now (cooling down, disabled, or still busy).</summary>
public sealed class AccountUnavailableException : InvalidOperationException
{
    public AccountUnavailableException(string reason, TimeSpan? retryAfter = null) : base(reason)
    {
        Reason = reason; RetryAfter = retryAfter;
    }

    public string Reason { get; }
    public TimeSpan? RetryAfter { get; }
}
