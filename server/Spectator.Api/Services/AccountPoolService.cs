using System.Diagnostics;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Spectator.Api.Engine;
using Spectator.Shared.Models;
using Spectator.Shared.Storage;

namespace Spectator.Api.Services;

/// <summary>
/// Runtime pool of official spectator accounts.
/// Coordinates per-account single-session gates, 1s pacing windows, optional keep-alive sessions,
/// hot reload from SQLite/disk, and account connectivity testing.
/// </summary>
public sealed class AccountPoolService : IHostedService, IAsyncDisposable
{
    public sealed class RuntimeSlot
    {
        public string Id { get; }
        public SemaphoreSlim Gate { get; } = new(1, 1);
        public object PacingGate { get; } = new();
        public long NextAdmitTicks;
        public int InFlight;

        private AccountRecord meta;
        private AuthHandoff? handoff;
        private SpectatorSession? keepAliveSession;

        public RuntimeSlot(AccountRecord meta, AuthHandoff? handoff)
        {
            Id = meta.Id;
            this.meta = meta;
            this.handoff = handoff;
        }

        public AccountRecord Meta => Volatile.Read(ref meta);
        public AuthHandoff? Handoff => Volatile.Read(ref handoff);
        public SpectatorSession? KeepAliveSession => Volatile.Read(ref keepAliveSession);

        public void UpdateMeta(AccountRecord next) => Volatile.Write(ref meta, next);
        public void UpdateHandoff(AuthHandoff? next) => Volatile.Write(ref handoff, next);

        public SpectatorSession? SwapKeepAliveSession(SpectatorSession? next) =>
            Interlocked.Exchange(ref keepAliveSession, next);

        public bool IsAvailable
        {
            get
            {
                var m = Meta;
                return m.Enabled && Handoff is not null &&
                       (m.CooldownUntilUtc is null || m.CooldownUntilUtc <= DateTime.UtcNow);
            }
        }

        public bool TryReservePacing(out long waitMs)
        {
            lock (PacingGate)
            {
                long now = Stopwatch.GetTimestamp();
                long next = Volatile.Read(ref NextAdmitTicks);
                if (now < next)
                {
                    waitMs = Math.Max(1, (next - now) * 1000L / Stopwatch.Frequency + 1);
                    return false;
                }
                Volatile.Write(ref NextAdmitTicks, now + Stopwatch.Frequency);
                waitMs = 0;
                return true;
            }
        }

        public AccountStatusDto ToStatus(int serverV1, int serverV2)
        {
            var m = Meta;
            var h = Handoff;
            var ka = KeepAliveSession;
            return new AccountStatusDto(
                Id: Id,
                Label: m.Label,
                Enabled: m.Enabled,
                HasCredentials: h is not null,
                Host: h?.Host,
                Port: h?.Port,
                ClientVersion: h?.ClientVersion,
                CapturedUtc: h?.CapturedUtc,
                CreatedUtc: m.CreatedUtc,
                LastTestUtc: m.LastTestUtc,
                LastSuccessUtc: m.LastSuccessUtc,
                LastFailureUtc: m.LastFailureUtc,
                CooldownUntilUtc: m.CooldownUntilUtc,
                LastError: m.LastError,
                SuccessCount: m.SuccessCount,
                FailureCount: m.FailureCount,
                KickCount: m.KickCount,
                ConsecutiveFailures: m.ConsecutiveFailures,
                InFlight: Volatile.Read(ref InFlight),
                KeepAliveConnected: ka is { IsHealthy: true },
                AcceptedVersion1: h?.ProtocolVersion1 ?? 0,
                AcceptedVersion2: h?.ProtocolVersion2 ?? 0,
                ServerVersion1: serverV1,
                ServerVersion2: serverV2,
                IsAvailable: IsAvailable);
        }
    }

    private static readonly TimeSpan ResourceVersionBlockLifetime = TimeSpan.FromMinutes(10);

    private readonly SpectatorStore store;
    private readonly CredentialStore credentials;
    private readonly ProtocolMessages protocol;
    private readonly PolicyCacheService policyCache;
    private readonly ILogger<AccountPoolService> logger;
    private readonly object gate = new();
    private readonly Dictionary<string, RuntimeSlot> slots = new(StringComparer.OrdinalIgnoreCase);

    private UnsupportedResourceVersionException? resourceVersionBlock;
    private DateTime resourceVersionBlockedAt;
    private CancellationTokenSource? sweeperCts;
    private Task sweeperTask = Task.CompletedTask;

    public AccountPoolService(
        SpectatorStore store,
        CredentialStore credentials,
        ProtocolMessages protocol,
        PolicyCacheService policyCache,
        ILogger<AccountPoolService> logger)
    {
        this.store = store;
        this.credentials = credentials;
        this.protocol = protocol;
        this.policyCache = policyCache;
        this.logger = logger;
        ReloadFromDisk();
    }

    public bool EffectiveKeepAliveEnabled => policyCache.GetSecurityConfig().EffectiveKeepAliveEnabled;
    public int EffectiveKeepAliveIdleSeconds => policyCache.GetSecurityConfig().EffectiveKeepAliveIdleSeconds;

    public int TotalCount { get { lock (gate) return slots.Count; } }
    public int AvailableCount { get { lock (gate) return slots.Values.Count(s => s.IsAvailable); } }
    public int ActiveKeepAliveCount { get { lock (gate) return slots.Values.Count(s => s.KeepAliveSession is { IsHealthy: true }); } }
    public bool AnyCredentialed { get { lock (gate) return slots.Values.Any(s => s.Handoff is not null); } }
    public bool AnyEnabled { get { lock (gate) return slots.Values.Any(s => s.Meta.Enabled && s.Handoff is not null); } }

    public UnsupportedResourceVersionException? ResourceVersionBlock
    {
        get
        {
            lock (gate)
            {
                return resourceVersionBlock is not null && DateTime.UtcNow - resourceVersionBlockedAt < ResourceVersionBlockLifetime
                    ? resourceVersionBlock
                    : null;
            }
        }
    }

    public DateTime? NextCooldownUtc
    {
        get
        {
            var now = DateTime.UtcNow;
            lock (gate)
            {
                return slots.Values
                    .Where(s => s.Meta.Enabled && s.Handoff is not null && s.Meta.CooldownUntilUtc > now)
                    .Select(s => s.Meta.CooldownUntilUtc!.Value)
                    .OrderBy(t => t)
                    .FirstOrDefault();
            }
        }
    }

    public AccountPoolSummaryDto GetSummary()
    {
        var sec = policyCache.GetSecurityConfig();
        var block = ResourceVersionBlock;
        int sv1 = block?.ServerVersion1 ?? 0;
        int sv2 = block?.ServerVersion2 ?? 0;

        AccountStatusDto[] list;
        lock (gate)
        {
            list = slots.Values
                .OrderBy(s => s.Id, StringComparer.OrdinalIgnoreCase)
                .Select(s => s.ToStatus(sv1, sv2))
                .ToArray();
        }

        return new AccountPoolSummaryDto(
            TotalAccounts: list.Length,
            AvailableAccounts: list.Count(a => a.IsAvailable),
            KeepAliveEnabled: sec.EffectiveKeepAliveEnabled,
            KeepAliveIdleSeconds: sec.EffectiveKeepAliveIdleSeconds,
            ObservedServerVersion1: sv1,
            ObservedServerVersion2: sv2,
            Accounts: list);
    }

    public IReadOnlyList<RuntimeSlot> PickOrderedAvailable(ISet<string>? exclude = null)
    {
        long now = Stopwatch.GetTimestamp();
        lock (gate)
        {
            return slots.Values
                .Where(s => s.IsAvailable && (exclude is null || !exclude.Contains(s.Id)))
                .OrderByDescending(s => now >= Volatile.Read(ref s.NextAdmitTicks))
                .ThenByDescending(s => s.KeepAliveSession is { IsHealthy: true })
                .ThenBy(s => Volatile.Read(ref s.InFlight))
                .ThenBy(s => Volatile.Read(ref s.NextAdmitTicks))
                .ThenBy(s => s.Meta.ConsecutiveFailures)
                .ToArray();
        }
    }

    public void ReloadFromDisk()
    {
        var records = store.ListAccounts();
        var activeIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var sessionsToDispose = new List<SpectatorSession>();

        lock (gate)
        {
            foreach (var rec in records)
            {
                activeIds.Add(rec.Id);
                AuthHandoff? loaded = null;
                try { loaded = credentials.TryLoad(rec.Id); }
                catch (Exception ex) { logger.LogWarning(ex, "Failed to load credential for account {Id}.", rec.Id); }

                if (slots.TryGetValue(rec.Id, out var existing))
                {
                    bool credChanged = existing.Handoff != loaded;
                    existing.UpdateMeta(rec);
                    existing.UpdateHandoff(loaded);
                    if (credChanged || !rec.Enabled)
                    {
                        var old = existing.SwapKeepAliveSession(null);
                        if (old is not null) sessionsToDispose.Add(old);
                    }
                }
                else
                {
                    slots[rec.Id] = new RuntimeSlot(rec, loaded);
                }
            }

            foreach (var id in slots.Keys.Where(k => !activeIds.Contains(k)).ToArray())
            {
                if (slots.Remove(id, out var removed))
                {
                    var old = removed.SwapKeepAliveSession(null);
                    if (old is not null) sessionsToDispose.Add(old);
                }
            }

            // Reloading fresh credentials/resource versions clears any cached version block
            resourceVersionBlock = null;
        }

        foreach (var s in sessionsToDispose) _ = s.DisposeAsync();
    }

    public void RecordSuccess(RuntimeSlot slot, bool countAsQuerySuccess)
    {
        store.RecordAccountSuccess(slot.Id, countAsQuerySuccess);
        RefreshSlotMeta(slot);
        lock (gate) resourceVersionBlock = null;
    }

    public void RecordFailure(RuntimeSlot slot, string error, bool kick, TimeSpan? cooldown)
    {
        DateTime? until = cooldown.HasValue ? DateTime.UtcNow + cooldown.Value : null;
        store.RecordAccountFailure(slot.Id, error, kick, until);
        RefreshSlotMeta(slot);
        logger.LogWarning("Account {Id} failure error={Error} kick={Kick}", slot.Id, error, kick);
    }

    public void RecordResourceVersionFailure(RuntimeSlot slot, UnsupportedResourceVersionException ex)
    {
        store.RecordAccountFailure(slot.Id, "resource_version", kick: false, DateTime.UtcNow.AddSeconds(15));
        RefreshSlotMeta(slot);
        lock (gate)
        {
            resourceVersionBlock = ex;
            resourceVersionBlockedAt = DateTime.UtcNow;
        }
        logger.LogWarning("Server resource version {Sv1}.{Sv2} exceeds account {Id} accepted {Av1}.{Av2}.",
            ex.ServerVersion1, ex.ServerVersion2, slot.Id, ex.AcceptedVersion1, ex.AcceptedVersion2);
    }

    public async Task<AccountTestResultDto> TestAccountAsync(string id, CancellationToken ct)
    {
        ReloadFromDisk();
        RuntimeSlot? slot;
        lock (gate) slots.TryGetValue(id, out slot);
        if (slot is null) throw new KeyNotFoundException($"Account '{id}' not found.");
        var handoff = slot.Handoff;
        if (handoff is null)
            return new AccountTestResultDto(false, "该账号尚未上传凭据文件。", "no_credentials", 0, slot.ToStatus(0, 0));

        if (!await slot.Gate.WaitAsync(TimeSpan.FromSeconds(5), ct).ConfigureAwait(false))
            return new AccountTestResultDto(false, "账号当前正在执行查询，请稍后再试。", "account_busy", 0, slot.ToStatus(0, 0));

        var sw = Stopwatch.StartNew();
        try
        {
            using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeoutCts.CancelAfter(TimeSpan.FromSeconds(20));

            // Close any existing keep-alive session before testing login to avoid self-kick
            var existing = slot.SwapKeepAliveSession(null);
            if (existing is not null) await existing.DisposeAsync().ConfigureAwait(false);

            await using var session = new SpectatorSession(protocol, handoff, keepAlive: false);
            await session.LoginAsync(timeoutCts.Token).ConfigureAwait(false);
            sw.Stop();

            store.RecordAccountTest(slot.Id);
            RefreshSlotMeta(slot);
            lock (gate) resourceVersionBlock = null;
            var block = ResourceVersionBlock;
            return new AccountTestResultDto(true, $"登录测试通过（耗时 {sw.ElapsedMilliseconds} ms）。", null, sw.ElapsedMilliseconds,
                slot.ToStatus(block?.ServerVersion1 ?? 0, block?.ServerVersion2 ?? 0));
        }
        catch (UnsupportedResourceVersionException v)
        {
            sw.Stop();
            RecordResourceVersionFailure(slot, v);
            return new AccountTestResultDto(false,
                $"服务端资源版本（{v.ServerVersion1}.{v.ServerVersion2}）高于凭据版本（{v.AcceptedVersion1}.{v.AcceptedVersion2}），请同步资源版本或重新导出凭据。",
                "resource_version_unsupported", sw.ElapsedMilliseconds,
                slot.ToStatus(v.ServerVersion1, v.ServerVersion2));
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            sw.Stop();
            string tag = ex is OfficialRpcException rpc ? rpc.Code.ToString() : ex.GetType().Name;
            RecordFailure(slot, tag, kick: ex is SessionKickedException, TimeSpan.FromSeconds(20));
            return new AccountTestResultDto(false, $"登录失败：{ex.Message}", tag, sw.ElapsedMilliseconds,
                slot.ToStatus(0, 0));
        }
        finally
        {
            slot.Gate.Release();
        }
    }

    public Task StartAsync(CancellationToken cancellationToken)
    {
        sweeperCts = new CancellationTokenSource();
        sweeperTask = SweepLoopAsync(sweeperCts.Token);
        return Task.CompletedTask;
    }

    public async Task StopAsync(CancellationToken cancellationToken)
    {
        if (sweeperCts is not null)
        {
            await sweeperCts.CancelAsync().ConfigureAwait(false);
            try { await sweeperTask.ConfigureAwait(false); } catch { /* ignore */ }
        }
        await DisposeAllKeepAliveSessionsAsync().ConfigureAwait(false);
    }

    private async Task SweepLoopAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            try
            {
                await Task.Delay(TimeSpan.FromSeconds(5), ct).ConfigureAwait(false);
                var sec = policyCache.GetSecurityConfig();
                bool keepAlive = sec.EffectiveKeepAliveEnabled;
                var idleLimit = TimeSpan.FromSeconds(sec.EffectiveKeepAliveIdleSeconds);
                var now = DateTime.UtcNow;

                RuntimeSlot[] snapshot;
                lock (gate) snapshot = slots.Values.ToArray();

                foreach (var slot in snapshot)
                {
                    var session = slot.KeepAliveSession;
                    if (session is null) continue;
                    bool shouldClose = !keepAlive || !session.IsHealthy || (now - session.LastUsedUtc) >= idleLimit;
                    if (!shouldClose) continue;

                    if (await slot.Gate.WaitAsync(0, ct).ConfigureAwait(false))
                    {
                        try
                        {
                            var current = slot.KeepAliveSession;
                            if (current is not null && (!keepAlive || !current.IsHealthy || (DateTime.UtcNow - current.LastUsedUtc) >= idleLimit))
                            {
                                var removed = slot.SwapKeepAliveSession(null);
                                if (removed is not null) await removed.DisposeAsync().ConfigureAwait(false);
                            }
                        }
                        finally { slot.Gate.Release(); }
                    }
                }
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { break; }
            catch (Exception ex) { logger.LogDebug(ex, "Keep-alive sweeper iteration error."); }
        }
    }

    private void RefreshSlotMeta(RuntimeSlot slot)
    {
        var fresh = store.GetAccount(slot.Id);
        if (fresh is not null) slot.UpdateMeta(fresh);
    }

    private async Task DisposeAllKeepAliveSessionsAsync()
    {
        RuntimeSlot[] snapshot;
        lock (gate) snapshot = slots.Values.ToArray();
        foreach (var slot in snapshot)
        {
            var s = slot.SwapKeepAliveSession(null);
            if (s is not null) await s.DisposeAsync().ConfigureAwait(false);
        }
    }

    public async ValueTask DisposeAsync()
    {
        await StopAsync(CancellationToken.None).ConfigureAwait(false);
        sweeperCts?.Dispose();
        lock (gate)
        {
            foreach (var s in slots.Values) s.Gate.Dispose();
            slots.Clear();
        }
    }
}
