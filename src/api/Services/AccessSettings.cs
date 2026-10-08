using System.Security.Cryptography;

namespace StandaloneSpectator;

public sealed class AccessSettings
{
    public const string AdminPath = "/admin666999";
    public const string AdminCookie = "spectator_admin";
    public string Token { get; } = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
    public string AdminSession { get; } = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
    public string AdminPassword { get; }
    public HashSet<string> AllowedHosts { get; }

    public AccessSettings(string allowedHosts, string adminPassword)
    {
        AllowedHosts = allowedHosts.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        AdminPassword = adminPassword;
    }
}
