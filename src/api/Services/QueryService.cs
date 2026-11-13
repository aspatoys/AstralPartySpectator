using System.Diagnostics;
using StandaloneSpectator.Services;

namespace StandaloneSpectator;

/// <summary>Multi-account dispatcher: per-account 1 session + 1/s admission, global bounded slots, single-account fallback.</summary>
public sealed class QueryService : IDisposable
{
    readonly ProtocolSchema schema;
    readonly SpectatorCatalog? catalog;
    readonly AccountPool pool;
    readonly Action<string> log;
    readonly SemaphoreSlim slots = new(30, 30);
    readonly object rateGate = new();
    long nextQueryAt;

    public QueryService(ProtocolSchema schema, SpectatorCatalog? catalog, AuthSession auth, Action<string> log)
    {
        this.schema = schema; this.catalog = catalog; this.pool = auth.Pool; this.log = log;
    }
    public QueryService(ProtocolSchema schema, SpectatorCatalog? catalog, AccountPool pool, Action<string> log)
    {
        this.schema = schema; this.catalog = catalog; this.pool = pool; this.log = log;
    }

    public AccountPool Pool => pool;

    // Scaled by available accounts so N accounts admit ~N queries/sec globally, each still 1/s per-account inside ExecuteAsync.
    public bool TryAdmit()
    {
        lock (rateGate)
        {
            long now = Stopwatch.GetTimestamp();
            if (now < nextQueryAt) return false;
            int n = Math.Max(1, pool.AvailableCount);
            nextQueryAt = now + Stopwatch.Frequency / n;
            return true;
        }
    }

    public Task<object> QueryAsync(string code, CancellationToken ct) =>
        ExecuteAsync((oneShot, token) => oneShot.QueryOnce(code, token),
            snapshot => catalog == null ? snapshot : catalog.Enrich(snapshot), ct);

    public Task<object> QueryPlayerAsync(long playerId, CancellationToken ct) =>
        ExecuteAsync((oneShot, token) => oneShot.QueryPlayerOnce(playerId, token),
            profile => catalog == null ? profile : catalog.EnrichPlayer(profile), ct);

    async Task<object> ExecuteAsync(Func<SpectatorClient, CancellationToken, Task<object>> query,
        Func<object, object> enrich, CancellationToken ct)
    {
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(ct);
        deadline.CancelAfter(TimeSpan.FromSeconds(75));
        var queryToken = deadline.Token;
        if (!await slots.WaitAsync(0, queryToken)) throw new QueryBusyException();
        try
        {
            var tried = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            Exception? lastError = null;
            int maxAttempts = Math.Max(1, Math.Min(3, Math.Max(1, pool.AvailableCount)));
            for (int attempt = 0; attempt < maxAttempts; attempt++)
            {
                var slot = pool.PickAvailable(tried);
                if (slot == null)
                {
                    if (tried.Count == 0) throw Unavailable();
                    throw new QueryBusyException();
                }
                tried.Add(slot.Id);
                if (!slot.TryAdmit()) continue; // this account hit its 1/s window, try the next one
                Interlocked.Increment(ref slot.InFlight);
                bool gotGate = false;
                try
                {
                    if (!await slot.Gate.WaitAsync(TimeSpan.FromSeconds(10), queryToken)) continue;
                    gotGate = true;
                    var credentials = slot.Handoff ?? throw new AccountUnavailableException("no_credentials");
                    await using var oneShot = new SpectatorClient(schema.Get(), credentials, log);
                    var result = enrich(await query(oneShot, queryToken));
                    pool.RecordSuccess(slot);
                    return result;
                }
                catch (OperationCanceledException) when (!ct.IsCancellationRequested && deadline.IsCancellationRequested)
                {
                    throw new TimeoutException("The query exceeded its 75-second deadline.");
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    lastError = ex;
                    bool isKickOrTransport = ex is IOException || ex is InvalidDataException || (ex is InvalidOperationException && (ex.Message.Contains("Login", StringComparison.OrdinalIgnoreCase) || ex.Message.Contains("session", StringComparison.OrdinalIgnoreCase) || ex.Message.Contains("snapshot", StringComparison.OrdinalIgnoreCase)));
                    bool isFreq = ex is OfficialRpcException rpc && rpc.Code == 12014;
                    bool isKick = isKickOrTransport && ex.Message.Contains("kick", StringComparison.OrdinalIgnoreCase);
                    TimeSpan? cooldown = isFreq ? TimeSpan.FromSeconds(10) : isKickOrTransport ? TimeSpan.FromSeconds(60) : null;
                    string errorTag = ex is OfficialRpcException r2 ? r2.Code.ToString() : ex.GetType().Name;
                    if (ex is UnsupportedResourceVersionException version)
                    {
                        // Stale credentials usually affect every account, but another account may still
                        // carry a newer export, so keep the pool trying before reporting the mismatch.
                        log($"resource version unsupported server={version.ServerVersion1}.{version.ServerVersion2} accepted={version.AcceptedVersion1}.{version.AcceptedVersion2}; re-export the account credentials");
                        pool.RecordResourceVersionFailure(slot, version, TimeSpan.FromSeconds(15));
                        if (attempt + 1 >= maxAttempts) throw;
                        continue;
                    }
                    pool.RecordFailure(slot, errorTag, kick: isKick, cooldown: cooldown);
                    if (!ShouldRetry(ex) || attempt + 1 >= maxAttempts) throw;
                    log($"account {slot.Id} failed {ex.GetType().Name} retrying on another account");
                }
                finally
                {
                    Interlocked.Decrement(ref slot.InFlight);
                    if (gotGate) slot.Gate.Release();
                }
            }
            if (lastError != null) System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(lastError).Throw();
            throw new QueryBusyException();
        }
        finally { slots.Release(); }
    }

    /// <summary>Explains why no account could serve the request instead of blaming the credential file.</summary>
    Exception Unavailable()
    {
        var block = pool.ResourceVersionBlock;
        if (block != null) return block;
        if (!pool.AnyCredentialedAccount) return new AccountUnavailableException("no_credentials");
        if (!pool.AnyEnabledAccount) return new AccountUnavailableException("accounts_disabled");
        var next = pool.NextCooldownUtc;
        return next == null
            ? new AccountUnavailableException("accounts_busy", TimeSpan.FromSeconds(1))
            : new AccountUnavailableException("accounts_cooling_down", next.Value - DateTime.UtcNow);
    }

    static bool ShouldRetry(Exception ex) => ex is IOException || ex is InvalidDataException ||
        (ex is InvalidOperationException && ex.Message.IndexOf("Login", StringComparison.OrdinalIgnoreCase) >= 0) ||
        (ex is InvalidOperationException && ex.Message.IndexOf("snapshot", StringComparison.OrdinalIgnoreCase) >= 0) ||
        (ex is OfficialRpcException rpc && rpc.Code == 12014);
    public void Dispose() => slots.Dispose();
}

public sealed class QueryBusyException : Exception { }
