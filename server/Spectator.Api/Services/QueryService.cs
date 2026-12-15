using System.Collections.Concurrent;
using System.Runtime.ExceptionServices;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Spectator.Api.Engine;
using Spectator.Shared.Models;
using Spectator.Shared.Storage;

namespace Spectator.Api.Services;

public sealed record QueryExecutionResult(SpectatorSnapshotDto Snapshot, bool FromCache);

/// <summary>
/// Streamlined 3-stage watch query dispatcher:
/// 1. Bounded IMemoryCache (positive micro-cache + negative rejection cache) + watchCode Single-Flight coalescing.
/// 2. Multi-account pool leasing with per-account 1s pacing and optional keep-alive session reuse.
/// 3. Clean failover on transport/kick/rate/version errors without penalizing healthy accounts for room rejections.
/// </summary>
public sealed class QueryService(
    ProtocolMessages protocol,
    SpectatorCatalog catalog,
    AccountPoolService pool,
    IMemoryCache cache,
    IOptions<SpectatorOptions> options,
    ILogger<QueryService> logger) : IDisposable
{
    private const int MaxConcurrency = 30;
    private const int MaxPacingWaitMs = 2400;
    private const int SinglePacingCapMs = 1500;
    private static readonly TimeSpan TerminalRejectCacheTtl = TimeSpan.FromSeconds(8);
    private static readonly TimeSpan TransientRejectCacheTtl = TimeSpan.FromMilliseconds(2500);

    private sealed record CachedNegative(short? OfficialCode, short OfficialCommand, bool UnsupportedMode)
    {
        public Exception ToException() => UnsupportedMode
            ? new UnsupportedSpectatorModeException()
            : new OfficialRpcException(OfficialCode ?? 0, OfficialCommand);
    }

    private readonly SemaphoreSlim globalSlots = new(MaxConcurrency, MaxConcurrency);
    private readonly ConcurrentDictionary<string, Task<SpectatorSnapshotDto>> inFlight = new(StringComparer.Ordinal);
    private readonly SpectatorOptions opts = options.Value;

    public Task<QueryExecutionResult> QueryWatchCodeAsync(string watchCode, CancellationToken ct) =>
        QueryWatchCodeAsync(watchCode, SpectatorRegion.China, ct);

    public async Task<QueryExecutionResult> QueryWatchCodeAsync(string watchCode, string region, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        var scopeKey = region + ":" + watchCode;
        var posKey = "pos:" + scopeKey;
        var negKey = "neg:" + scopeKey;

        if (cache.TryGetValue(posKey, out SpectatorSnapshotDto? cachedSnap) && cachedSnap is not null)
            return new QueryExecutionResult(cachedSnap, FromCache: true);

        if (cache.TryGetValue(negKey, out CachedNegative? cachedNeg) && cachedNeg is not null)
            throw cachedNeg.ToException();

        // Single-flight coalescing per (region, watchCode)
        while (true)
        {
            ct.ThrowIfCancellationRequested();
            if (inFlight.TryGetValue(scopeKey, out var existing))
            {
                var snap = await existing.WaitAsync(ct).ConfigureAwait(false);
                return new QueryExecutionResult(snap, FromCache: true);
            }

            var tcs = new TaskCompletionSource<SpectatorSnapshotDto>(TaskCreationOptions.RunContinuationsAsynchronously);
            if (!inFlight.TryAdd(scopeKey, tcs.Task)) continue;

            _ = ExecuteCoalescedAsync(watchCode, region, scopeKey, posKey, negKey, tcs);
            var result = await tcs.Task.WaitAsync(ct).ConfigureAwait(false);
            return new QueryExecutionResult(result, FromCache: false);
        }
    }

    private async Task ExecuteCoalescedAsync(
        string watchCode,
        string region,
        string scopeKey,
        string posKey,
        string negKey,
        TaskCompletionSource<SpectatorSnapshotDto> tcs)
    {
        try
        {
            var snap = await DispatchToAccountPoolAsync(watchCode, region).ConfigureAwait(false);
            cache.Remove(negKey);
            if (opts.ClampedCacheTtlMilliseconds > 0)
            {
                cache.Set(posKey, snap, new MemoryCacheEntryOptions
                {
                    AbsoluteExpirationRelativeToNow = TimeSpan.FromMilliseconds(opts.ClampedCacheTtlMilliseconds),
                    Size = 1,
                });
            }
            tcs.TrySetResult(snap);
        }
        catch (Exception ex)
        {
            CacheNegativeIfEligible(negKey, ex);
            tcs.TrySetException(ex);
        }
        finally
        {
            inFlight.TryRemove(new KeyValuePair<string, Task<SpectatorSnapshotDto>>(scopeKey, tcs.Task));
        }
    }

    private async Task<SpectatorSnapshotDto> DispatchToAccountPoolAsync(string watchCode, string region)
    {
        var block = pool.GetResourceVersionBlock(region);
        if (block is not null) throw block;
        if (!pool.AnyCredentialed(region)) throw new AccountUnavailableException("no_credentials");
        if (!pool.AnyEnabled(region)) throw new AccountUnavailableException("accounts_disabled");
        if (!pool.AnyNonExpiredOrLive(region)) throw new AccountUnavailableException("credentials_expired");

        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(opts.ClampedQueryTimeoutSeconds));
        var ct = deadline.Token;

        if (!await globalSlots.WaitAsync(0, ct).ConfigureAwait(false))
            throw new QueryBusyException();

        try
        {
            var tried = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            Exception? lastError = null;
            int waitedMs = 0;

            while (true)
            {
                var candidates = pool.PickOrderedAvailable(region, tried);
                if (candidates.Count == 0)
                {
                    if (tried.Count == 0) throw BuildUnavailableException(region);
                    break;
                }

                AccountPoolService.RuntimeSlot? selected = null;
                long minWaitMs = long.MaxValue;
                foreach (var candidate in candidates)
                {
                    if (candidate.TryReservePacing(out long waitMs))
                    {
                        selected = candidate;
                        break;
                    }
                    if (waitMs < minWaitMs) minWaitMs = waitMs;
                }

                if (selected is null)
                {
                    if (minWaitMs <= SinglePacingCapMs && waitedMs + minWaitMs <= MaxPacingWaitMs)
                    {
                        int delay = (int)Math.Clamp(minWaitMs, 10, 500);
                        await Task.Delay(delay, ct).ConfigureAwait(false);
                        waitedMs += delay;
                        continue;
                    }
                    if (lastError is not null) break;
                    throw new QueryBusyException();
                }

                tried.Add(selected.Id);
                Interlocked.Increment(ref selected.InFlight);
                bool acquiredGate = false;
                try
                {
                    if (!await selected.Gate.WaitAsync(TimeSpan.FromSeconds(10), ct).ConfigureAwait(false))
                        continue;
                    acquiredGate = true;

                    var handoff = selected.Handoff ?? throw new AccountUnavailableException("no_credentials");
                    var snapshot = await RunWithSessionAsync(selected, handoff, watchCode, ct).ConfigureAwait(false);
                    pool.RecordSuccess(selected, countAsQuerySuccess: true);
                    return snapshot;
                }
                catch (OperationCanceledException) when (deadline.IsCancellationRequested)
                {
                    throw new TimeoutException($"Query exceeded its {opts.ClampedQueryTimeoutSeconds}-second deadline.");
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    if (IsClientOrRoomRejection(ex))
                    {
                        if (ex is not ArgumentException) pool.RecordSuccess(selected, countAsQuerySuccess: false);
                        throw;
                    }

                    lastError = ex;
                    if (ex is UnsupportedResourceVersionException v)
                    {
                        pool.RecordResourceVersionFailure(selected, v);
                        if (tried.Count >= 3) throw;
                        continue;
                    }

                    bool isKick = ex is SessionKickedException;
                    bool isExpired = ex is CredentialExpiredException;
                    bool isFreq = ex is OfficialRpcException rpc && rpc.Code == 12014;
                    bool isTransport = ex is IOException or InvalidDataException;
                    TimeSpan? cooldown = isExpired
                        ? null
                        : isFreq ? TimeSpan.FromSeconds(10) : (isKick || isTransport) ? TimeSpan.FromSeconds(60) : null;
                    string tag = isExpired
                        ? "credential_expired"
                        : ex is OfficialRpcException rpc2 ? rpc2.Code.ToString() : ex.GetType().Name;

                    pool.RecordFailure(selected, tag, kick: isKick, cooldown: cooldown);
                    if (!IsRetryableAccountError(ex) || tried.Count >= 3) throw;
                    logger.LogInformation("Account {Id} failed ({Error}); failing over to next account.", selected.Id, tag);
                }
                finally
                {
                    Interlocked.Decrement(ref selected.InFlight);
                    if (acquiredGate) selected.Gate.Release();
                }
            }

            if (lastError is not null) ExceptionDispatchInfo.Capture(lastError).Throw();
            throw new QueryBusyException();
        }
        finally
        {
            globalSlots.Release();
        }
    }

    private async Task<SpectatorSnapshotDto> RunWithSessionAsync(
        AccountPoolService.RuntimeSlot slot,
        AuthHandoff handoff,
        string watchCode,
        CancellationToken ct)
    {
        if (!pool.EffectiveKeepAliveEnabled)
        {
            // One-shot mode: no heartbeat thread, clean immediate dispose.
            var stale = slot.SwapKeepAliveSession(null);
            if (stale is not null) await stale.DisposeAsync().ConfigureAwait(false);

            await using var oneShot = new SpectatorSession(protocol, handoff, keepAlive: false);
            await oneShot.LoginAsync(ct).ConfigureAwait(false);
            return await oneShot.WatchOnceAsync(watchCode, catalog, ct).ConfigureAwait(false);
        }

        // Keep-alive mode: reuse healthy session if present; on stale transport failure, reconnect once transparently.
        var session = slot.KeepAliveSession;
        if (session is { IsHealthy: true })
        {
            try
            {
                return await session.WatchOnceAsync(watchCode, catalog, ct).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is IOException or InvalidOperationException && ex is not UnsupportedSpectatorModeException and not OfficialRpcException)
            {
                // Stale keep-alive TCP connection: dispose and reconnect cleanly once.
                var dead = slot.SwapKeepAliveSession(null);
                if (dead is not null) await dead.DisposeAsync().ConfigureAwait(false);
            }
        }
        else if (session is not null)
        {
            var dead = slot.SwapKeepAliveSession(null);
            if (dead is not null) await dead.DisposeAsync().ConfigureAwait(false);
        }

        var fresh = new SpectatorSession(protocol, handoff, keepAlive: true);
        try
        {
            await fresh.LoginAsync(ct).ConfigureAwait(false);
            slot.SwapKeepAliveSession(fresh);
            return await fresh.WatchOnceAsync(watchCode, catalog, ct).ConfigureAwait(false);
        }
        catch
        {
            if (ReferenceEquals(slot.KeepAliveSession, fresh))
                slot.SwapKeepAliveSession(null);
            await fresh.DisposeAsync().ConfigureAwait(false);
            throw;
        }
    }

    private void CacheNegativeIfEligible(string negKey, Exception ex)
    {
        TimeSpan ttl;
        CachedNegative entry;
        if (ex is UnsupportedSpectatorModeException)
        {
            ttl = TerminalRejectCacheTtl;
            entry = new CachedNegative(null, 0, UnsupportedMode: true);
        }
        else if (ex is OfficialRpcException rpc && rpc.Command != 5002)
        {
            ttl = rpc.Code switch
            {
                11001 or 11080 or 11081 => TerminalRejectCacheTtl,
                11079 or 11082 => TransientRejectCacheTtl,
                _ => TimeSpan.Zero,
            };
            if (ttl == TimeSpan.Zero) return;
            entry = new CachedNegative(rpc.Code, rpc.Command, UnsupportedMode: false);
        }
        else
        {
            return;
        }

        cache.Set(negKey, entry, new MemoryCacheEntryOptions
        {
            AbsoluteExpirationRelativeToNow = ttl,
            Size = 1,
        });
    }

    public static bool IsClientOrRoomRejection(Exception ex)
    {
        if (ex is ArgumentException or UnsupportedSpectatorModeException) return true;
        if (ex is not OfficialRpcException rpc) return false;
        if (rpc.Command == 5002) return false; // ConnectS2C auth error belongs to account
        if (rpc.Code == 12014) return false;
        if (rpc.Code is >= 1000 and < 2000) return false;
        if (rpc.Code is (>= 10000 and <= 10009) or 10012 or 10020) return false;
        return rpc.Code is (>= 11000 and <= 11999) or 10013 or 10015 or 10016;
    }

    private static bool IsRetryableAccountError(Exception ex) =>
        ex is IOException or InvalidDataException or SessionKickedException or CredentialExpiredException ||
        (ex is OfficialRpcException rpc && (rpc.Code == 12014 || (rpc.Command == 5002 && rpc.Code == 10000)));

    private Exception BuildUnavailableException(string region)
    {
        var block = pool.GetResourceVersionBlock(region);
        if (block is not null) return block;
        if (!pool.AnyCredentialed(region)) return new AccountUnavailableException("no_credentials");
        if (!pool.AnyEnabled(region)) return new AccountUnavailableException("accounts_disabled");
        if (!pool.AnyNonExpiredOrLive(region)) return new AccountUnavailableException("credentials_expired");
        var next = pool.GetNextCooldownUtc(region);
        return next is null
            ? new AccountUnavailableException("accounts_busy", TimeSpan.FromSeconds(1))
            : new AccountUnavailableException("accounts_cooling_down", next.Value - DateTime.UtcNow);
    }

    public void Dispose() => globalSlots.Dispose();
}
