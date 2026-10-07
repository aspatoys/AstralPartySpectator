using System.Security.Cryptography;
using System.Text.Json;

namespace StandaloneSpectator;

/// <summary>
/// Portable encrypted file cache. It deliberately does not use Windows DPAPI,
/// so the same cache format works with Docker/Linux when the key file is mounted.
/// Keep the key file separate from the credential file and protect both with OS ACLs.
/// </summary>
public sealed class CredentialStore
{
    const int KeyBytes = 32;
    const int NonceBytes = 12;
    const int TagBytes = 16;
    static readonly byte[] Magic = "APSC1"u8.ToArray();
    readonly string path;
    readonly string keyPath;
    readonly byte[] key;

    public CredentialStore(string path, string? keyPath = null)
    {
        this.path = Path.GetFullPath(path);
        this.keyPath = Path.GetFullPath(keyPath ?? Path.ChangeExtension(this.path, ".key"));
        Directory.CreateDirectory(Path.GetDirectoryName(this.path)!);
        Directory.CreateDirectory(Path.GetDirectoryName(this.keyPath)!);
        key = LoadOrCreateKey(this.keyPath);
    }

    public bool Exists => File.Exists(path);

    public void Save(AuthHandoff auth)
    {
        var plaintext = JsonSerializer.SerializeToUtf8Bytes(auth);
        var nonce = RandomNumberGenerator.GetBytes(NonceBytes);
        var ciphertext = new byte[plaintext.Length];
        var tag = new byte[TagBytes];
        try
        {
            using var aes = new AesGcm(key, TagBytes);
            aes.Encrypt(nonce, plaintext, ciphertext, tag, Magic);
            var envelope = new byte[Magic.Length + nonce.Length + tag.Length + ciphertext.Length];
            Magic.CopyTo(envelope, 0);
            nonce.CopyTo(envelope, Magic.Length);
            tag.CopyTo(envelope, Magic.Length + nonce.Length);
            ciphertext.CopyTo(envelope, Magic.Length + nonce.Length + tag.Length);
            AtomicWrite(path, envelope);
            CryptographicOperations.ZeroMemory(envelope);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(plaintext);
            CryptographicOperations.ZeroMemory(ciphertext);
            CryptographicOperations.ZeroMemory(nonce);
            CryptographicOperations.ZeroMemory(tag);
        }
    }

    public AuthHandoff Load()
    {
        var envelope = File.ReadAllBytes(path);
        var headerLength = Magic.Length + NonceBytes + TagBytes;
        if (envelope.Length < headerLength || envelope.Length > 128 * 1024 || !envelope.AsSpan(0, Magic.Length).SequenceEqual(Magic))
            throw new InvalidDataException("Invalid encrypted credential file.");
        var nonce = envelope.AsSpan(Magic.Length, NonceBytes).ToArray();
        var tag = envelope.AsSpan(Magic.Length + NonceBytes, TagBytes).ToArray();
        var ciphertext = envelope.AsSpan(headerLength).ToArray();
        var plaintext = new byte[ciphertext.Length];
        try
        {
            using var aes = new AesGcm(key, TagBytes);
            aes.Decrypt(nonce, ciphertext, tag, plaintext, Magic);
            return JsonSerializer.Deserialize<AuthHandoff>(plaintext)
                ?? throw new InvalidDataException("Invalid decrypted credential file.");
        }
        catch (CryptographicException)
        {
            throw new InvalidDataException("Credential file authentication failed.");
        }
        finally
        {
            CryptographicOperations.ZeroMemory(envelope);
            CryptographicOperations.ZeroMemory(nonce);
            CryptographicOperations.ZeroMemory(tag);
            CryptographicOperations.ZeroMemory(ciphertext);
            CryptographicOperations.ZeroMemory(plaintext);
        }
    }

    static byte[] LoadOrCreateKey(string path)
    {
        if (File.Exists(path))
        {
            var existing = File.ReadAllBytes(path);
            if (existing.Length != KeyBytes) throw new InvalidDataException("Credential key must be exactly 32 bytes.");
            return existing;
        }
        var key = RandomNumberGenerator.GetBytes(KeyBytes);
        AtomicWrite(path, key);
        return key;
    }

    static void AtomicWrite(string destination, byte[] bytes)
    {
        var temp = destination + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try { File.WriteAllBytes(temp, bytes); File.Move(temp, destination, true); }
        finally { if (File.Exists(temp)) File.Delete(temp); }
    }
}
