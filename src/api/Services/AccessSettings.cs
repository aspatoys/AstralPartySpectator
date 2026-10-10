using System.Security.Cryptography;

namespace StandaloneSpectator;

public sealed class AccessSettings
{
    public const string AdminCookie = "spectator_admin";
    public string Token { get; } = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
    public string AdminSession { get; } = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
    public string AdminPassword { get; }
    public HashSet<string> AllowedHosts { get; }

    public int PublicPort { get; }
    public int AdminPort { get; }

    public AccessSettings(string allowedHosts, string adminPassword, int publicPort = 18743, int adminPort = 18744)
    {
        AllowedHosts = allowedHosts.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        AdminPassword = adminPassword;
        PublicPort = publicPort;
        AdminPort = adminPort;
    }
}
