using System.Text.Json;

namespace StandaloneSpectator.Services;

/// <summary>Single-account facade backed by <see cref="AccountPool"/> (kept for compatibility).</summary>
public sealed class AuthSession : IDisposable
{
    public AccountPool Pool { get; }
    public AuthHandoff? LoadedAuth => Pool.DefaultHandoff;

    public AuthSession(CredentialStore? credentialStore, string handoffDirectory, string? accountsRoot = null, Action<string>? log = null)
    {
        string root = accountsRoot ?? DeriveRoot(credentialStore, handoffDirectory);
        Pool = new AccountPool(root, credentialStore, handoffDirectory, log);
    }

    static string DeriveRoot(CredentialStore? store, string handoffDirectory)
    {
        var env = Environment.GetEnvironmentVariable("SPECTATOR_ACCOUNTS_DIR");
        if (!string.IsNullOrWhiteSpace(env)) return env;
        if (store != null) return Path.Combine(Path.GetDirectoryName(Path.GetFullPath(store.FilePath)) ?? Path.GetFullPath("."), "accounts");
        // Tests / legacy: keep accounts next to the handoff dir so a fresh temp dir works.
        var parent = Path.GetDirectoryName(Path.GetFullPath(handoffDirectory));
        return Path.Combine(parent ?? Path.GetFullPath("."), "accounts");
    }

    public Task ImportAsync(CancellationToken cancellationToken) => Pool.ImportAsync("default", cancellationToken);
    public void Dispose() => Pool.Dispose();
}
