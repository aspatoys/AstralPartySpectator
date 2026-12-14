using System.Reflection;

namespace Spectator.Shared;

public sealed record ServiceIdentity(
    string Name,
    string Version,
    DateTimeOffset StartedAtUtc)
{
    public static ServiceIdentity ForCurrentProcess(string name)
    {
        var assembly = Assembly.GetEntryAssembly() ?? Assembly.GetExecutingAssembly();
        var version = assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion
            ?? assembly.GetName().Version?.ToString()
            ?? "2.0.0";
        var plus = version.IndexOf('+');
        if (plus > 0) version = version[..plus];
        return new ServiceIdentity(name, version, DateTimeOffset.UtcNow);
    }
}
