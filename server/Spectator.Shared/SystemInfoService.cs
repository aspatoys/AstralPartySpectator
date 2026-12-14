using System.Runtime.InteropServices;

namespace Spectator.Shared;

public sealed class SystemInfoService(ServiceIdentity identity, TimeProvider time)
{
    public SystemInfoSnapshot GetSnapshot()
    {
        var now = time.GetUtcNow();
        return new SystemInfoSnapshot(
            Service: identity.Name,
            Version: identity.Version,
            Framework: RuntimeInformation.FrameworkDescription,
            Os: RuntimeInformation.OSDescription,
            StartedAtUtc: identity.StartedAtUtc,
            UptimeSeconds: Math.Max(0, (long)(now - identity.StartedAtUtc).TotalSeconds),
            TimestampUtc: now);
    }
}

public sealed record SystemInfoSnapshot(
    string Service,
    string Version,
    string Framework,
    string Os,
    DateTimeOffset StartedAtUtc,
    long UptimeSeconds,
    DateTimeOffset TimestampUtc);
