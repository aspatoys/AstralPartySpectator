using System.Globalization;
using System.Text.RegularExpressions;

namespace StandaloneSpectator.Services;

/// <summary>Untrusted client metadata; identification never grants authentication or exemptions.</summary>
public sealed record ModClientIdentity(string Client, string Version)
{
    static readonly Regex ClientToken = new(@"(?:^|[\s;(])(?<client>AstralParty\.Toys(?:\s+Mod)?|HandViewerMod)(?![A-Za-z0-9_.-])(?:/(?<version>[^\s();]+))?",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, TimeSpan.FromMilliseconds(50));

    public static ModClientIdentity Parse(string ua)
    {
        if (string.IsNullOrWhiteSpace(ua) || ua.Length > 8192) return new("unknown", "unknown");
        try
        {
            var matches = ClientToken.Matches(ua).Cast<Match>().ToArray();
            // The Toys product/version takes precedence over the parenthesized compatibility name.
            var match = matches.FirstOrDefault(m => m.Groups["client"].Value.StartsWith("AstralParty.Toys", StringComparison.OrdinalIgnoreCase))
                ?? matches.FirstOrDefault();
            if (match == null) return new("unknown", "unknown");
            var client = match.Groups["client"].Value.StartsWith("AstralParty.Toys", StringComparison.OrdinalIgnoreCase)
                ? "AstralParty.Toys" : "HandViewerMod";
            return new(client, TryNormalizeVersion(match.Groups["version"].Value, out var version) ? version : "unknown");
        }
        catch (RegexMatchTimeoutException) { return new("unknown", "unknown"); }
    }

    public static string NormalizeVersion(string version) => TryNormalizeVersion(version, out var normalized)
        ? normalized : throw new ArgumentException("Version must contain three or four numeric components (0..65535).");

    static bool TryNormalizeVersion(string? value, out string normalized)
    {
        normalized = "unknown";
        if (string.IsNullOrEmpty(value) || value.Length > 23) return false;
        var parts = value.Split('.');
        if (parts.Length is not (3 or 4)) return false;
        var numbers = new int[parts.Length];
        for (var i = 0; i < parts.Length; i++)
        {
            if (parts[i].Length is < 1 or > 5 || parts[i].Any(c => c is < '0' or > '9') ||
                !int.TryParse(parts[i], NumberStyles.None, CultureInfo.InvariantCulture, out numbers[i]) || numbers[i] > 65535)
                return false;
        }
        normalized = string.Join('.', numbers.Select(n => n.ToString(CultureInfo.InvariantCulture)));
        return true;
    }
}
