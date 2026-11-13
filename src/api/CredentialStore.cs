using System.Security.Cryptography;
using System.Text.Json;
using StandaloneSpectator.Services;

namespace StandaloneSpectator;

/// <summary>Portable plaintext account.json, with read/import compatibility for legacy APSC1 files.</summary>
public sealed class CredentialStore
{
    const int MaximumBytes = 128 * 1024;
    const int KeyBytes = 32;
    const int NonceBytes = 12;
    const int TagBytes = 16;
    static readonly byte[] Magic = "APSC1"u8.ToArray();
    static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { WriteIndented = true };
    readonly string path;
    readonly string keyPath;
    readonly object gate = new();

    public CredentialStore(string path, string? keyPath = null)
    {
        var fullPath = Path.GetFullPath(path);
        this.path = string.Equals(Path.GetExtension(fullPath), ".json", StringComparison.OrdinalIgnoreCase)
            ? Path.ChangeExtension(fullPath, ".auth") : fullPath;
        this.keyPath = Path.GetFullPath(keyPath ?? Path.ChangeExtension(this.path, ".key"));
        JsonFilePath = Path.ChangeExtension(this.path, ".json");
        Directory.CreateDirectory(Path.GetDirectoryName(this.path)!);
        // Do not generate a key merely by constructing an empty account slot.
    }

    public bool Exists => File.Exists(JsonFilePath) || File.Exists(path);
    public string FilePath => path;
    public string KeyFilePath => keyPath;
    public string JsonFilePath { get; }

    /// <summary>Validate legacy uploads before replacing the active JSON. Leave the old files untouched.</summary>
    public void WriteRawFiles(byte[] authEnvelope, byte[] keyBytes) => Save(ReadLegacy(authEnvelope, keyBytes));

    public void Save(AuthHandoff auth)
    {
        AccountPool.ValidateHandoff(auth);
        var bytes = JsonSerializer.SerializeToUtf8Bytes(auth, Json);
        try
        {
            if (bytes.Length > MaximumBytes) throw new InvalidDataException("Credential file size invalid.");
            lock (gate) AtomicWrite(JsonFilePath, bytes);
        }
        finally { CryptographicOperations.ZeroMemory(bytes); }
    }

    public AuthHandoff Load()
    {
        lock (gate)
        {
            // An invalid new file must not silently revive stale legacy credentials.
            if (File.Exists(JsonFilePath))
            {
                var bytes = ReadBounded(JsonFilePath);
                try { return ReadJson(bytes); }
                finally { CryptographicOperations.ZeroMemory(bytes); }
            }
            var envelope = ReadBounded(path);
            byte[]? key = null;
            try { key = ReadBounded(keyPath); return ReadLegacy(envelope, key); }
            finally
            {
                CryptographicOperations.ZeroMemory(envelope);
                if (key != null) CryptographicOperations.ZeroMemory(key);
            }
        }
    }

    public static AuthHandoff ReadJson(byte[] bytes)
    {
        if (bytes.Length == 0 || bytes.Length > MaximumBytes) throw new InvalidDataException("Credential file size invalid.");
        try
        {
            // Accept the old PascalCase serializer and the Mod's camelCase schema.
            var auth = JsonSerializer.Deserialize<AuthHandoff>(bytes, Json)
                ?? throw new InvalidDataException("Invalid credential JSON.");
            AccountPool.ValidateHandoff(auth);
            return auth;
        }
        catch (JsonException) { throw new InvalidDataException("Invalid credential JSON."); }
    }

    static AuthHandoff ReadLegacy(byte[] envelope, byte[] key)
    {
        int headerLength = Magic.Length + NonceBytes + TagBytes;
        if (key.Length != KeyBytes || envelope.Length < headerLength || envelope.Length > MaximumBytes ||
            !envelope.AsSpan(0, Magic.Length).SequenceEqual(Magic))
            throw new InvalidDataException("Invalid legacy credential files.");
        var plaintext = new byte[envelope.Length - headerLength];
        try
        {
            using var aes = new AesGcm(key, TagBytes);
            aes.Decrypt(envelope.AsSpan(Magic.Length, NonceBytes), envelope.AsSpan(headerLength),
                envelope.AsSpan(Magic.Length + NonceBytes, TagBytes), plaintext, Magic);
            return ReadJson(plaintext);
        }
        catch (CryptographicException) { throw new InvalidDataException("Credential file authentication failed."); }
        finally { CryptographicOperations.ZeroMemory(plaintext); }
    }

    static byte[] ReadBounded(string file)
    {
        using var stream = File.OpenRead(file);
        if (stream.Length > MaximumBytes) throw new InvalidDataException("Credential file size invalid.");
        var bytes = new byte[(int)stream.Length];
        stream.ReadExactly(bytes);
        return bytes;
    }

    static void AtomicWrite(string destination, byte[] bytes)
    {
        var temp = destination + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            var options = new FileStreamOptions { Mode = FileMode.CreateNew, Access = FileAccess.Write };
            if (!OperatingSystem.IsWindows()) options.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
            using (var stream = new FileStream(temp, options)) stream.Write(bytes);
            File.Move(temp, destination, true);
            if (!OperatingSystem.IsWindows()) File.SetUnixFileMode(destination, UnixFileMode.UserRead | UnixFileMode.UserWrite);
        }
        finally { if (File.Exists(temp)) File.Delete(temp); }
    }
}
