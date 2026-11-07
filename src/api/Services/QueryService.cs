using System.Diagnostics;
using StandaloneSpectator.Services;

namespace StandaloneSpectator;

/// <summary>One official session at a time, with two bounded waiters and one admission per second.</summary>
public sealed class QueryService : IDisposable
{
    readonly ProtocolSchema schema;
    readonly SpectatorCatalog? catalog;
    readonly AuthSession auth;
    readonly Action<string> log;
    readonly SemaphoreSlim queryGate = new(1, 1);
    readonly SemaphoreSlim slots = new(3, 3);
    readonly object rateGate = new();
    long nextQueryAt;

    public QueryService(ProtocolSchema schema, SpectatorCatalog? catalog, AuthSession auth, Action<string> log)
    {
        this.schema = schema;
        this.catalog = catalog;
        this.auth = auth;
        this.log = log;
    }

    // The monotonic clock avoids wall-clock adjustments and fixed-window boundary bursts.
    public bool TryAdmit()
    {
        lock (rateGate)
        {
            long now = Stopwatch.GetTimestamp();
            if (now < nextQueryAt) return false;
            nextQueryAt = now + Stopwatch.Frequency;
            return true;
        }
    }

    public async Task<object> QueryAsync(string code, CancellationToken ct)
    {
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(ct);
        deadline.CancelAfter(TimeSpan.FromSeconds(75));
        var queryToken = deadline.Token;
        try
        {
            if (!await slots.WaitAsync(0, queryToken)) throw new QueryBusyException();
            try
            {
                if (!await queryGate.WaitAsync(TimeSpan.FromSeconds(10), queryToken)) throw new QueryBusyException();
                try
                {
                    var credentials = auth.LoadedAuth ?? throw new InvalidOperationException("Authentication file is not loaded.");
                    // The schema is process-wide; the one-shot client must not unload it on dispose.
                    await using var oneShot = new SpectatorClient(schema.Get(), credentials, log);
                    var snapshot = await oneShot.QueryOnce(code, queryToken);
                    return catalog == null ? snapshot : catalog.Enrich(snapshot);
                }
                finally { queryGate.Release(); }
            }
            finally { slots.Release(); }
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested && deadline.IsCancellationRequested)
        {
            throw new TimeoutException("The query exceeded its 75-second deadline.");
        }
    }

    public void Dispose() { queryGate.Dispose(); slots.Dispose(); }
}

public sealed class QueryBusyException : Exception { }
