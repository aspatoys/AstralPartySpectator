using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using StandaloneSpectator;
using StandaloneSpectator.Services;

var root = Path.Combine(Path.GetTempPath(), "spectator-credentials-smoke-" + Guid.NewGuid().ToString("N"));
Directory.CreateDirectory(root);
try
{
    var store = new CredentialStore(Path.Combine(root, "account.auth"));
    Check(!store.Exists && !File.Exists(store.KeyFilePath), "empty store generates no key");
    var auth = new AuthHandoff("", DateTime.UtcNow, "localhost", 1234, "synthetic", "AQID", 3, 3, 0);
    store.Save(auth);
    Check(store.Load() == auth, "plain round trip");
    Check(File.Exists(store.JsonFilePath) && !File.Exists(store.KeyFilePath) && !File.Exists(store.FilePath), "JSON is the only generated file");
    Check(File.ReadAllText(store.JsonFilePath).Contains("\"connectRequestBase64\""), "camelCase schema");
    if (!OperatingSystem.IsWindows())
        Check(File.GetUnixFileMode(store.JsonFilePath) == (UnixFileMode.UserRead | UnixFileMode.UserWrite), "owner-only JSON");
    var key = RandomNumberGenerator.GetBytes(32);
    var nonce = RandomNumberGenerator.GetBytes(12);
    var plain = JsonSerializer.SerializeToUtf8Bytes(auth); // old PascalCase format
    var cipher = new byte[plain.Length];
    var tag = new byte[16];
    using (var aes = new AesGcm(key, 16)) aes.Encrypt(nonce, plain, cipher, tag, "APSC1"u8);
    var envelope = "APSC1"u8.ToArray().Concat(nonce).Concat(tag).Concat(cipher).ToArray();
    File.WriteAllBytes(store.FilePath, envelope); File.WriteAllBytes(store.KeyFilePath, key);
    File.Delete(store.JsonFilePath);
    Check(store.Load() == auth, "legacy encrypted round trip");
    Check(new CredentialStore(Path.Combine(root, "account.json")).Load() == auth, "JSON path also reads legacy pair");
    store.WriteRawFiles(envelope, key);
    Check(store.Load() == auth && File.Exists(store.JsonFilePath), "old upload converts to JSON");
    var wrongKey = RandomNumberGenerator.GetBytes(32);
    Reject(() => store.WriteRawFiles(envelope, wrongKey), "wrong key");
    Check(store.Load() == auth, "failed legacy upload preserves active credentials");
    Reject(() => CredentialStore.ReadJson(Encoding.UTF8.GetBytes("{\"connectRequestBase64\":\"RAW_SECRET_MARKER\"")), "malformed JSON");
    Reject(() => store.Save(auth with { ConnectRequestBase64 = " " }), "empty decoded protobuf");
    Reject(() => store.Save(auth with { ProtocolVersion1 = 256 }), "invalid resource version");
    File.WriteAllText(store.JsonFilePath, "invalid");
    Reject(() => store.Load(), "invalid JSON does not fall back to stale legacy file");
    File.Delete(store.JsonFilePath);
    using (var pool = new AccountPool(Path.Combine(root, "accounts"), store, Path.Combine(root, "handoff")))
    {
        Check(pool.DefaultHandoff == auth, "legacy pool migration");
        Check(File.Exists(Path.Combine(root, "accounts", "default", "account.json")), "pool migration creates JSON");
        pool.Create("second", null);
        pool.UploadHandoff("second", auth with { Port = 4321 });
        Check(pool.GetSlot("second")!.Handoff!.Port == 4321, "JSON hot reload");
    }
    using (var pool = new AccountPool(Path.Combine(root, "accounts"), store, Path.Combine(root, "handoff")))
        Check(pool.GetSlot("second")!.Handoff!.Port == 4321, "pool reload after restart");
    Console.WriteLine("PASS: plaintext store, case compatibility, legacy decryption/upload/migration, non-destructive rejection, validation, hot reload and restart.");
}
finally { Directory.Delete(root, true); }

static void Check(bool ok, string name) { if (!ok) throw new Exception("Credential smoke failed: " + name); }
static void Reject(Action action, string name)
{
    try { action(); }
    catch (InvalidDataException e)
    {
        Check(!e.Message.Contains("RAW_SECRET_MARKER"), "secret-free error");
        return;
    }
    throw new Exception("Expected rejection: " + name);
}
