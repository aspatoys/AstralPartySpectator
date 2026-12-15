using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;
using Spectator.Shared.Models;

namespace Spectator.Shared.Storage;

/// <summary>
/// Manages per-account credentials on disk ({DataDirectory}/credentials/{accountId}/account.json).
/// Keeps read compatibility with legacy APSC1 (.auth + .key) files when migrating existing deployments.
/// Never logs or exposes credential contents.
/// </summary>
public sealed partial class CredentialStore
{
    private const int MaximumBytes = 128 * 1024;
    private const int KeyBytes = 32;
    private const int NonceBytes = 12;
    private const int TagBytes = 16;
    private static readonly byte[] LegacyMagic = "APSC1"u8.ToArray();
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web) { WriteIndented = true };

    private readonly string rootDir;
    private readonly object gate = new();

    public CredentialStore(string credentialsDirectory)
    {
        rootDir = Path.GetFullPath(credentialsDirectory);
        Directory.CreateDirectory(rootDir);
    }

    public string GetAccountDirectory(string accountId) => Path.Combine(rootDir, ValidateAccountId(accountId));
    public string GetJsonPath(string accountId) => Path.Combine(GetAccountDirectory(accountId), "account.json");

    public bool HasCredentials(string accountId)
    {
        var dir = GetAccountDirectory(accountId);
        return File.Exists(Path.Combine(dir, "account.json"))
            || (File.Exists(Path.Combine(dir, "account.auth")) && File.Exists(Path.Combine(dir, "account.key")));
    }

    public AuthHandoff? TryLoad(string accountId)
    {
        var dir = GetAccountDirectory(accountId);
        var jsonPath = Path.Combine(dir, "account.json");
        var authPath = Path.Combine(dir, "account.auth");
        var keyPath = Path.Combine(dir, "account.key");

        lock (gate)
        {
            if (File.Exists(jsonPath))
            {
                var bytes = ReadBounded(jsonPath);
                try { return ParseJson(bytes); }
                finally { CryptographicOperations.ZeroMemory(bytes); }
            }

            if (File.Exists(authPath) && File.Exists(keyPath))
            {
                var envelope = ReadBounded(authPath);
                var key = ReadBounded(keyPath);
                try { return ParseLegacy(envelope, key); }
                finally
                {
                    CryptographicOperations.ZeroMemory(envelope);
                    CryptographicOperations.ZeroMemory(key);
                }
            }

            return null;
        }
    }

    public void Save(string accountId, AuthHandoff handoff)
    {
        ValidateHandoff(handoff);
        var dir = GetAccountDirectory(accountId);
        Directory.CreateDirectory(dir);
        var destination = Path.Combine(dir, "account.json");
        var bytes = JsonSerializer.SerializeToUtf8Bytes(handoff, JsonOptions);
        try
        {
            if (bytes.Length > MaximumBytes)
                throw new InvalidDataException("Credential file size exceeds 128 KB.");
            lock (gate) AtomicWrite(destination, bytes);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(bytes);
        }
    }

    public void DeleteAccountFiles(string accountId)
    {
        var dir = GetAccountDirectory(accountId);
        lock (gate)
        {
            if (Directory.Exists(dir))
            {
                try { Directory.Delete(dir, recursive: true); } catch { /* ignore */ }
            }
        }
    }

    public static AuthHandoff ParseJson(byte[] bytes)
    {
        if (bytes.Length == 0 || bytes.Length > MaximumBytes)
            throw new InvalidDataException("Credential file size invalid.");
        try
        {
            var handoff = JsonSerializer.Deserialize<AuthHandoff>(bytes, JsonOptions)
                ?? throw new InvalidDataException("Invalid credential JSON.");
            ValidateHandoff(handoff);
            return handoff;
        }
        catch (JsonException)
        {
            throw new InvalidDataException("Invalid credential JSON.");
        }
    }

    public static AuthHandoff ParseLegacy(byte[] envelope, byte[] key)
    {
        int headerLength = LegacyMagic.Length + NonceBytes + TagBytes;
        if (key.Length != KeyBytes || envelope.Length < headerLength || envelope.Length > MaximumBytes ||
            !envelope.AsSpan(0, LegacyMagic.Length).SequenceEqual(LegacyMagic))
        {
            throw new InvalidDataException("Invalid legacy credential files.");
        }

        var plaintext = new byte[envelope.Length - headerLength];
        try
        {
            using var aes = new AesGcm(key, TagBytes);
            aes.Decrypt(
                envelope.AsSpan(LegacyMagic.Length, NonceBytes),
                envelope.AsSpan(headerLength),
                envelope.AsSpan(LegacyMagic.Length + NonceBytes, TagBytes),
                plaintext,
                LegacyMagic);
            return ParseJson(plaintext);
        }
        catch (CryptographicException)
        {
            throw new InvalidDataException("Legacy credential decryption failed.");
        }
        finally
        {
            CryptographicOperations.ZeroMemory(plaintext);
        }
    }

    public static void ValidateHandoff(AuthHandoff handoff)
    {
        ArgumentNullException.ThrowIfNull(handoff);
        if (string.IsNullOrWhiteSpace(handoff.Host))
            throw new InvalidDataException("host missing");
        if (string.IsNullOrWhiteSpace(handoff.ClientVersion))
            throw new InvalidDataException("clientVersion missing");
        if (handoff.Port is < 1 or > 65535)
            throw new InvalidDataException("port invalid");
        if (string.IsNullOrEmpty(handoff.ConnectRequestBase64))
            throw new InvalidDataException("connectRequestBase64 missing");

        byte[] decoded;
        try { decoded = Convert.FromBase64String(handoff.ConnectRequestBase64); }
        catch (FormatException) { throw new InvalidDataException("connectRequestBase64 is not valid base64"); }
        try
        {
            if (decoded.Length is 0 or > 65536)
                throw new InvalidDataException("connectRequestBase64 decoded size invalid");
        }
        finally
        {
            CryptographicOperations.ZeroMemory(decoded);
        }

        if (handoff.ProtocolVersion1 is < 0 or > 255 ||
            handoff.ProtocolVersion2 is < 0 or > 255 ||
            handoff.ProtocolVersion3 is < 0 or > 255)
        {
            throw new InvalidDataException("protocolVersion out of range (0..255)");
        }

        if (!SpectatorRegion.TryNormalizeCredentialField(handoff.Region, out _))
        {
            throw new InvalidDataException("region invalid (expected china, abroad, or empty)");
        }
    }

    public static string ValidateAccountId(string id)
    {
        var normalized = (id ?? "").Trim();
        if (!AccountIdRegex().IsMatch(normalized))
            throw new ArgumentException("Account ID must match ^[A-Za-z0-9_-]{1,32}$.");
        return normalized;
    }

    private static byte[] ReadBounded(string file)
    {
        using var stream = File.OpenRead(file);
        if (stream.Length > MaximumBytes)
            throw new InvalidDataException("Credential file size exceeds 128 KB.");
        var bytes = new byte[(int)stream.Length];
        stream.ReadExactly(bytes);
        return bytes;
    }

    private static void AtomicWrite(string destination, byte[] bytes)
    {
        var temp = $"{destination}.{Guid.NewGuid():N}.tmp";
        try
        {
            var options = new FileStreamOptions { Mode = FileMode.CreateNew, Access = FileAccess.Write };
            if (!OperatingSystem.IsWindows())
                options.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
            using (var stream = new FileStream(temp, options))
                stream.Write(bytes);
            File.Move(temp, destination, overwrite: true);
            if (!OperatingSystem.IsWindows())
                File.SetUnixFileMode(destination, UnixFileMode.UserRead | UnixFileMode.UserWrite);
        }
        finally
        {
            if (File.Exists(temp)) File.Delete(temp);
        }
    }

    [GeneratedRegex("^[A-Za-z0-9_-]{1,32}$", RegexOptions.CultureInvariant)]
    private static partial Regex AccountIdRegex();
}
