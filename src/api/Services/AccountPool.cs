using System.Collections.Concurrent;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace StandaloneSpectator.Services;

/// <summary>Persisted account metadata (no secrets).</summary>
public sealed class AccountMetadata
{
    public string Id { get; set; } = "default";
    public string Label { get; set; } = "默认账号";
    public bool Enabled { get; set; } = true;
    public DateTime CreatedUtc { get; set; } = DateTime.UtcNow;
    public DateTime? LastTestUtc { get; set; }
    public DateTime? LastSuccessUtc { get; set; }
    public DateTime? LastFailureUtc { get; set; }
    public DateTime? CooldownUntilUtc { get; set; }
    public string? LastError { get; set; }
    public long SuccessCount { get; set; }
    public long FailureCount { get; set; }
    public long KickCount { get; set; }
    public int ConsecutiveFailures { get; set; }
}

/// <summary>Admin-facing account state (no secrets).</summary>
public sealed class AccountStatus
{
    public string Id { get; init; } = "";
    public string Label { get; init; } = "";
    public bool Enabled { get; init; }
    public bool HasCredentials { get; init; }
    public string? Host { get; init; }
    public int? Port { get; init; }
    public string? ClientVersion { get; init; }
    public DateTime? CapturedUtc { get; init; }
    public DateTime CreatedUtc { get; init; }
    public DateTime? LastTestUtc { get; init; }
    public DateTime? LastSuccessUtc { get; init; }
    public DateTime? LastFailureUtc { get; init; }
    public DateTime? CooldownUntilUtc { get; init; }
    public string? LastError { get; init; }
    public long SuccessCount { get; init; }
    public long FailureCount { get; init; }
    public long KickCount { get; init; }
    public int ConsecutiveFailures { get; init; }
    public int InFlight { get; init; }
    public int AcceptedVersion1 { get; init; }
    public int AcceptedVersion2 { get; init; }
    /// <summary>Resource version observed on the server; 0 when the server has not refused a connection yet.</summary>
    public int ServerVersion1 { get; set; }
    public int ServerVersion2 { get; set; }
    public bool IsAvailable => Enabled && HasCredentials && (CooldownUntilUtc == null || CooldownUntilUtc <= DateTime.UtcNow);
}

/// <summary>One official account: credentials + 1-session gate + health.</summary>
public sealed class AccountSlot
{
    public string Id { get; }
    public AccountMetadata Meta { get; }
    CredentialStore store;
    public CredentialStore Store => Volatile.Read(ref store);
    public SemaphoreSlim Gate { get; } = new(1, 1);
    public object RateGate { get; } = new();
    public long NextAdmitAt;
    public int InFlight;
    AuthHandoff? handoff;

    public AccountSlot(string id, AccountMetadata meta, CredentialStore store, AuthHandoff? handoff)
    {
        Id = id; Meta = meta; this.store = store; this.handoff = handoff;
    }
    public AuthHandoff? Handoff => Volatile.Read(ref handoff);
    public void SetHandoff(AuthHandoff? value) => Volatile.Write(ref handoff, value);
    public void ReplaceStore(CredentialStore value) => Volatile.Write(ref store, value);
    public bool TryAdmit()
    {
        lock (RateGate)
        {
            long now = System.Diagnostics.Stopwatch.GetTimestamp();
            if (now < NextAdmitAt) return false;
            NextAdmitAt = now + System.Diagnostics.Stopwatch.Frequency;
            return true;
        }
    }
    public AccountStatus ToStatus() => new()
    {
        Id = Id, Label = Meta.Label, Enabled = Meta.Enabled, HasCredentials = Handoff != null,
        Host = Handoff?.Host, Port = Handoff?.Port, ClientVersion = Handoff?.ClientVersion,
        CapturedUtc = Handoff?.CapturedUtc,
        CreatedUtc = Meta.CreatedUtc, LastTestUtc = Meta.LastTestUtc, LastSuccessUtc = Meta.LastSuccessUtc,
        LastFailureUtc = Meta.LastFailureUtc, CooldownUntilUtc = Meta.CooldownUntilUtc, LastError = Meta.LastError,
        SuccessCount = Meta.SuccessCount, FailureCount = Meta.FailureCount, KickCount = Meta.KickCount,
        ConsecutiveFailures = Meta.ConsecutiveFailures, InFlight = Volatile.Read(ref InFlight),
        AcceptedVersion1 = Handoff?.ProtocolVersion1 ?? 0, AcceptedVersion2 = Handoff?.ProtocolVersion2 ?? 0
    };
    public bool IsAvailable => Meta.Enabled && Handoff != null && (Meta.CooldownUntilUtc == null || Meta.CooldownUntilUtc <= DateTime.UtcNow);
}

/// <summary>
/// Multi-account pool. Each account keeps its own account.json and its own
/// 1-session gate, so different accounts may query in parallel while one account never
/// holds more than one official session. Uploads hot-swap the in-memory handoff without restart.
/// </summary>
public sealed class AccountPool : IDisposable
{
    static readonly Regex IdPattern = new("^[A-Za-z0-9_-]{1,32}$", RegexOptions.Compiled);
    static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { WriteIndented = true };
    readonly string rootDir;
    readonly string handoffDirectory;
    readonly Action<string>? log;
    readonly object gate = new();
    readonly Dictionary<string, AccountSlot> slots = new(StringComparer.OrdinalIgnoreCase);
    readonly string metaPath;
    readonly SemaphoreSlim importGate = new(1, 1);
    UnsupportedResourceVersionException? resourceVersionBlock;
    DateTime resourceVersionBlockedAt;
    int disposed;

    public AccountPool(string rootDir, CredentialStore? legacyStore, string handoffDirectory, Action<string>? log = null)
    {
        this.rootDir = Path.GetFullPath(rootDir);
        this.handoffDirectory = handoffDirectory;
        this.log = log;
        Directory.CreateDirectory(this.rootDir);
        metaPath = Path.Combine(this.rootDir, "accounts.json");
        var metas = LoadMeta();
        if (metas.Count == 0)
        {
            // Fresh start: migrate the single-account store into JSON, otherwise an empty default account.
            var meta = new AccountMetadata { Id = "default", Label = "默认账号", CreatedUtc = DateTime.UtcNow, Enabled = true };
            var slotDir = Path.Combine(this.rootDir, meta.Id);
            Directory.CreateDirectory(slotDir);
            MigrateLegacy(slotDir, legacyStore);
            var store = CreateStore(slotDir);
            AuthHandoff? loaded = null;
            if (store.Exists) { try { loaded = store.Load(); } catch (Exception e) { log?.Invoke($"account default load failed {e.GetType().Name}"); } }
            slots[meta.Id] = new AccountSlot(meta.Id, meta, store, loaded);
            SaveMeta();
        }
        else
        {
            foreach (var pair in metas)
            {
                var meta = pair.Value;
                var slotDir = Path.Combine(this.rootDir, meta.Id);
                Directory.CreateDirectory(slotDir);
                if (meta.Id == "default") MigrateLegacy(slotDir, legacyStore);
                var store = CreateStore(slotDir);
                AuthHandoff? loaded = null;
                if (store.Exists) { try { loaded = store.Load(); } catch (Exception e) { log?.Invoke($"account {meta.Id} load failed {e.GetType().Name}"); } }
                slots[meta.Id] = new AccountSlot(meta.Id, meta, store, loaded);
            }
        }
        log?.Invoke($"accounts pool ready count={slots.Count} dir={this.rootDir}");
    }

    static void MigrateLegacy(string slotDir, CredentialStore? legacyStore)
    {
        string slotAuth = Path.Combine(slotDir, "account.auth");
        string slotKey = Path.Combine(slotDir, "account.key");
        if (legacyStore?.Exists == true && !File.Exists(slotAuth) && !File.Exists(Path.Combine(slotDir, "account.json")))
        {
            try { new CredentialStore(slotAuth, slotKey).Save(legacyStore.Load()); } catch { }
        }
    }

    static CredentialStore CreateStore(string slotDir)
    {
        Directory.CreateDirectory(slotDir);
        return new CredentialStore(Path.Combine(slotDir, "account.auth"), Path.Combine(slotDir, "account.key"));
    }

    public string RootDir => rootDir;
    public IReadOnlyList<AccountStatus> List() { lock (gate) return slots.Values.OrderBy(s => s.Id, StringComparer.OrdinalIgnoreCase).Select(StatusOf).ToArray(); }
    public AccountStatus? Get(string id) { lock (gate) return slots.TryGetValue(ValidateId(id), out var slot) ? StatusOf(slot) : null; }
    public AccountSlot? GetSlot(string id) { lock (gate) return slots.TryGetValue(ValidateId(id), out var slot) ? slot : null; }
    public AuthHandoff? DefaultHandoff => GetSlot("default")?.Handoff;
    public int AvailableCount { get { lock (gate) return slots.Values.Count(s => s.IsAvailable); } }
    public int Count { get { lock (gate) return slots.Count; } }
    public bool AnyCredentialedAccount { get { lock (gate) return slots.Values.Any(s => s.Handoff != null); } }
    public bool AnyEnabledAccount { get { lock (gate) return slots.Values.Any(s => s.Meta.Enabled && s.Handoff != null); } }

    /// <summary>When the earliest cooling account becomes usable again.</summary>
    public DateTime? NextCooldownUtc
    {
        get
        {
            var now = DateTime.UtcNow;
            lock (gate) return slots.Values
                .Where(s => s.Meta.Enabled && s.Handoff != null && s.Meta.CooldownUntilUtc > now)
                .Select(s => s.Meta.CooldownUntilUtc!.Value).OrderBy(t => t).FirstOrDefault();
        }
    }

    /// <summary>The last resource version mismatch, kept until the credentials are refreshed.</summary>
    public UnsupportedResourceVersionException? ResourceVersionBlock
    {
        get { lock (gate) return resourceVersionBlock != null && DateTime.UtcNow - resourceVersionBlockedAt < ResourceVersionBlockLifetime ? resourceVersionBlock : null; }
    }

    /// <summary>Adds the server resource version observed during a refusal, so the admin can align the account.</summary>
    AccountStatus StatusOf(AccountSlot slot)
    {
        var status = slot.ToStatus();
        if (resourceVersionBlock != null) { status.ServerVersion1 = resourceVersionBlock.ServerVersion1; status.ServerVersion2 = resourceVersionBlock.ServerVersion2; }
        return status;
    }

    static readonly TimeSpan ResourceVersionBlockLifetime = TimeSpan.FromMinutes(10);

    public AccountSlot? PickAvailable() => PickAvailable(null);
    public AccountSlot? PickAvailable(ISet<string>? exclude)
    {
        lock (gate)
        {
            return slots.Values.Where(s => s.IsAvailable && (exclude == null || !exclude.Contains(s.Id))).OrderBy(s => Volatile.Read(ref s.InFlight)).ThenBy(s => s.Meta.ConsecutiveFailures).FirstOrDefault();
        }
    }

    public void RecordSuccess(AccountSlot slot)
    {
        var now = DateTime.UtcNow;
        lock (gate)
        {
            slot.Meta.LastSuccessUtc = now; slot.Meta.SuccessCount++; slot.Meta.ConsecutiveFailures = 0;
            slot.Meta.CooldownUntilUtc = null; slot.Meta.LastError = null; resourceVersionBlock = null; SaveMeta();
        }
    }

    /// <summary>Keeps the account cooling briefly and remembers why the server refused the connection.</summary>
    public void RecordResourceVersionFailure(AccountSlot slot, UnsupportedResourceVersionException error, TimeSpan cooldown)
    {
        var now = DateTime.UtcNow;
        lock (gate)
        {
            slot.Meta.LastFailureUtc = now; slot.Meta.FailureCount++; slot.Meta.ConsecutiveFailures++;
            slot.Meta.LastError = "resource_version"; slot.Meta.CooldownUntilUtc = now + cooldown;
            resourceVersionBlock = error; resourceVersionBlockedAt = now; SaveMeta();
        }
        log?.Invoke($"account {slot.Id} blocked resource version server={error.ServerVersion1}.{error.ServerVersion2} accepted={error.AcceptedVersion1}.{error.AcceptedVersion2}");
    }

    public void RecordFailure(AccountSlot slot, string error, bool kick = false, TimeSpan? cooldown = null)
    {
        var now = DateTime.UtcNow;
        lock (gate)
        {
            slot.Meta.LastFailureUtc = now; slot.Meta.FailureCount++; slot.Meta.ConsecutiveFailures++;
            if (kick) slot.Meta.KickCount++;
            slot.Meta.LastError = error;
            if (cooldown != null) slot.Meta.CooldownUntilUtc = now + cooldown.Value;
            else if (kick) slot.Meta.CooldownUntilUtc = now.AddSeconds(60);
            else if (slot.Meta.ConsecutiveFailures >= 3) slot.Meta.CooldownUntilUtc = now.AddSeconds(60);
            SaveMeta();
        }
        log?.Invoke($"account {slot.Id} failure error={error} kick={kick} consecutive={slot.Meta.ConsecutiveFailures}");
    }

    public AccountStatus Create(string id, string? label)
    {
        id = ValidateId(id);
        label = (label ?? "").Trim();
        if (label.Length > 64) throw new ArgumentException("label too long");
        lock (gate)
        {
            if (slots.ContainsKey(id)) throw new ArgumentException("account already exists");
            var meta = new AccountMetadata { Id = id, Label = label.Length == 0 ? id : label, CreatedUtc = DateTime.UtcNow, Enabled = true };
            var store = CreateStore(Path.Combine(rootDir, id));
            var slot = new AccountSlot(id, meta, store, null);
            slots[id] = slot; SaveMeta();
            return slot.ToStatus();
        }
    }

    public AccountStatus Update(string id, string? label, bool? enabled)
    {
        id = ValidateId(id);
        lock (gate)
        {
            if (!slots.TryGetValue(id, out var slot)) throw new KeyNotFoundException("account not found");
            if (!string.IsNullOrWhiteSpace(label)) { if (label.Trim().Length > 64) throw new ArgumentException("label too long"); slot.Meta.Label = label.Trim(); }
            if (enabled.HasValue) {
                slot.Meta.Enabled = enabled.Value;
                if (enabled.Value) { slot.Meta.CooldownUntilUtc = null; slot.Meta.ConsecutiveFailures = 0; }
            }
            SaveMeta(); return slot.ToStatus();
        }
    }

    public void Delete(string id)
    {
        id = ValidateId(id);
        lock (gate)
        {
            if (!slots.TryGetValue(id, out var slot)) throw new KeyNotFoundException("account not found");
            if (slots.Count <= 1) throw new InvalidOperationException("保留至少一个账号。");
            slots.Remove(id);
            try { Directory.Delete(Path.Combine(rootDir, id), recursive: true); } catch { }
            SaveMeta();
        }
    }

    /// <summary>Upload raw encrypted cache files (account.auth + account.key) and hot-reload.</summary>
    public AccountStatus UploadFiles(string id, byte[] authEnvelope, byte[] keyBytes)
    {
        id = ValidateId(id);
        if (authEnvelope == null || authEnvelope.Length == 0 || authEnvelope.Length > 128 * 1024) throw new InvalidDataException("account.auth size invalid");
        if (keyBytes == null || keyBytes.Length != 32) throw new InvalidDataException("account.key must be 32 bytes");
        AccountSlot slot;
        lock (gate) { if (!slots.TryGetValue(id, out slot!)) throw new KeyNotFoundException("account not found"); }
        slot.Store.WriteRawFiles(authEnvelope, keyBytes);
        ReloadLocked(id, slot);
        return slot.ToStatus();
    }

    /// <summary>Upload plain AuthHandoff JSON as account.json and hot-reload.</summary>
    public AccountStatus UploadHandoff(string id, AuthHandoff handoff)
    {
        id = ValidateId(id);
        ValidateHandoff(handoff);
        AccountSlot slot;
        lock (gate) { if (!slots.TryGetValue(id, out slot!)) throw new KeyNotFoundException("account not found"); }
        slot.Store.Save(handoff);
        slot.SetHandoff(handoff);
        lock (gate) { slot.Meta.LastTestUtc = DateTime.UtcNow; slot.Meta.CooldownUntilUtc = null; slot.Meta.ConsecutiveFailures = 0; slot.Meta.LastError = null; resourceVersionBlock = null; SaveMeta(); }
        return slot.ToStatus();
    }

    /// <summary>Re-aligns the accepted resource version with the server after a game update.</summary>
    public AccountStatus UpdateAcceptedResourceVersion(string id, int version1, int version2)
    {
        id = ValidateId(id);
        if (version1 is < 0 or > 255 || version2 is < 0 or > 255)
            throw new ArgumentException("Resource version out of range.");
        AccountSlot slot;
        lock (gate) { if (!slots.TryGetValue(id, out slot!)) throw new KeyNotFoundException("account not found"); }
        var current = slot.Handoff ?? throw new InvalidDataException("handoff missing");
        var updated = current with { ProtocolVersion1 = version1, ProtocolVersion2 = version2 };
        slot.Store.Save(updated);
        slot.SetHandoff(updated);
        lock (gate)
        {
            slot.Meta.LastTestUtc = DateTime.UtcNow; slot.Meta.CooldownUntilUtc = null;
            slot.Meta.ConsecutiveFailures = 0; slot.Meta.LastError = null; resourceVersionBlock = null; SaveMeta();
        }
        log?.Invoke($"account {id} resource version updated to {version1}.{version2}");
        return slot.ToStatus();
    }

    public AccountStatus Reload(string id)
    {
        id = ValidateId(id);
        AccountSlot slot;
        lock (gate) { if (!slots.TryGetValue(id, out slot!)) throw new KeyNotFoundException("account not found"); }
        ReloadLocked(id, slot);
        return slot.ToStatus();
    }

    void ReloadLocked(string id, AccountSlot slot)
    {
        var store = new CredentialStore(slot.Store.FilePath, slot.Store.KeyFilePath);
        var loaded = store.Load();
        ValidateHandoff(loaded);
        slot.ReplaceStore(store);
        slot.SetHandoff(loaded);
        lock (gate) { slot.Meta.LastTestUtc = DateTime.UtcNow; slot.Meta.CooldownUntilUtc = null; slot.Meta.ConsecutiveFailures = 0; slot.Meta.LastError = null; resourceVersionBlock = null; SaveMeta(); }
        log?.Invoke($"account {id} credential reloaded host={loaded.Host} port={loaded.Port}");
    }

    public static void ValidateHandoff(AuthHandoff handoff)
    {
        if (handoff == null) throw new InvalidDataException("handoff missing");
        if (string.IsNullOrWhiteSpace(handoff.Host)) throw new InvalidDataException("host missing");
        if (string.IsNullOrWhiteSpace(handoff.ClientVersion)) throw new InvalidDataException("client version missing");
        if (handoff.Port < 1 || handoff.Port > 65535) throw new InvalidDataException("port invalid");
        if (string.IsNullOrEmpty(handoff.ConnectRequestBase64)) throw new InvalidDataException("ConnectRequest missing");
        byte[] decoded;
        try { decoded = Convert.FromBase64String(handoff.ConnectRequestBase64); } catch (FormatException) { throw new InvalidDataException("ConnectRequest not base64"); }
        try { if (decoded.Length == 0 || decoded.Length > 65536) throw new InvalidDataException("ConnectRequest size invalid"); }
        finally { Array.Clear(decoded); }
        if (handoff.ProtocolVersion1 is < 0 or > 255 || handoff.ProtocolVersion2 is < 0 or > 255 || handoff.ProtocolVersion3 is < 0 or > 255)
            throw new InvalidDataException("protocol version invalid");
    }

    public static string ValidateId(string id)
    {
        id = (id ?? "").Trim();
        if (!IdPattern.IsMatch(id)) throw new ArgumentException("account id must match ^[A-Za-z0-9_-]{1,32}$");
        return id;
    }

    /// <summary>Legacy file-handoff import for one account (same nonce protocol as before).</summary>
    public async Task ImportAsync(string id, CancellationToken ct)
    {
        id = ValidateId(id);
        await importGate.WaitAsync(ct);
        try
        {
            AccountSlot slot;
            lock (gate) { if (!slots.TryGetValue(id, out slot!)) throw new KeyNotFoundException("account not found"); }
            Directory.CreateDirectory(handoffDirectory);
            string requestPath = Path.Combine(handoffDirectory, "request.json"),
                responsePath = Path.Combine(handoffDirectory, "response.json");
            if (File.Exists(requestPath) || File.Exists(responsePath))
                throw new InvalidOperationException("Existing handoff must be inspected before use.");
            string nonce = Guid.NewGuid().ToString("N"), temp = requestPath + ".tmp";
            await File.WriteAllTextAsync(temp, JsonSerializer.Serialize(new { nonce }), ct);
            File.Move(temp, requestPath);
            using var deadline = CancellationTokenSource.CreateLinkedTokenSource(ct);
            deadline.CancelAfter(TimeSpan.FromSeconds(20));
            try
            {
                while (!deadline.IsCancellationRequested)
                {
                    if (File.Exists(responsePath))
                    {
                        var bytes = await File.ReadAllBytesAsync(responsePath, deadline.Token);
                        if (bytes.Length > 65536) throw new InvalidDataException("Handoff too large");
                        var handoff = JsonSerializer.Deserialize<AuthHandoff>(bytes, new JsonSerializerOptions { PropertyNameCaseInsensitive = true })
                            ?? throw new InvalidDataException("Handoff missing");
                        if (handoff.Nonce != nonce) throw new InvalidDataException("Nonce mismatch");
                        var age = DateTime.UtcNow - handoff.CapturedUtc.ToUniversalTime();
                        if (age < TimeSpan.FromSeconds(-2) || age > TimeSpan.FromSeconds(30) || handoff.Port < 1 || handoff.Port > 65535 ||
                            string.IsNullOrWhiteSpace(handoff.Host) || string.IsNullOrEmpty(handoff.ConnectRequestBase64))
                            throw new InvalidDataException("Handoff unavailable");
                        if (handoff.ProtocolVersion1 is < 0 or > 255 || handoff.ProtocolVersion2 is < 0 or > 255 || handoff.ProtocolVersion3 is < 0 or > 255)
                            throw new InvalidDataException("Invalid resource version");
                        slot.Store.Save(handoff);
                        slot.SetHandoff(handoff);
                        lock (gate) { slot.Meta.LastTestUtc = DateTime.UtcNow; slot.Meta.CooldownUntilUtc = null; SaveMeta(); }
                        File.Delete(responsePath);
                        Array.Clear(bytes);
                        return;
                    }
                    await Task.Delay(200, deadline.Token);
                }
                throw new TimeoutException("Handoff not ready");
            }
            finally { if (File.Exists(requestPath)) File.Delete(requestPath); }
        }
        finally { importGate.Release(); }
    }

    Dictionary<string, AccountMetadata> LoadMeta()
    {
        if (!File.Exists(metaPath)) return new();
        try { return JsonSerializer.Deserialize<Dictionary<string, AccountMetadata>>(File.ReadAllText(metaPath), new JsonSerializerOptions { PropertyNameCaseInsensitive = true }) ?? new(); }
        catch { return new(); }
    }
    void SaveMeta()
    {
        try
        {
            var dict = slots.ToDictionary(k => k.Key, k => k.Value.Meta, StringComparer.OrdinalIgnoreCase);
            string temp = metaPath + ".tmp";
            File.WriteAllText(temp, JsonSerializer.Serialize(dict, Json));
            File.Move(temp, metaPath, overwrite: true);
        }
        catch (Exception e) { log?.Invoke($"accounts meta save failed {e.GetType().Name}"); }
    }
    public object PoolSnapshot() => new { totalAccounts = slots.Count, availableAccounts = slots.Values.Count(s => s.IsAvailable), accounts = List() };
    public void Dispose() { if (Interlocked.Exchange(ref disposed, 1) == 0) { foreach (var s in slots.Values) s.Gate.Dispose(); importGate.Dispose(); } }
}
