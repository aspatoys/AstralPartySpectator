using System.Diagnostics;
using System.Threading.Channels;
using Microsoft.Data.Sqlite;

namespace StandaloneSpectator;

public sealed partial class StatsCollector
{
    Channel<Entry>? historyQueue;
    Task historyWorker = Task.CompletedTask;
    readonly CancellationTokenSource historyStop = new();
    long historyAccepted, historyProcessed, historyDropped, historyWriteFailures, historyFailedEntries;
    long historyFlushTimeouts;
    int historyShutdown;
    long retainedRows;

    void StartHistoryWorker(SqliteConnection connection)
    {
        historyQueue = Channel.CreateBounded<Entry>(new BoundedChannelOptions(auditOptions.QueueCapacity)
        {
            SingleReader = true, SingleWriter = false, FullMode = BoundedChannelFullMode.Wait,
            AllowSynchronousContinuations = false
        });
        historyWorker = Task.Run(() => WriteHistoryAsync(connection));
    }

    // Called under gate, but only performs a non-blocking memory enqueue. Never waits on SQLite.
    void AppendHistory(Entry entry)
    {
        if (historyQueue == null)
        {
            if (filePath != null) Interlocked.Increment(ref historyDropped);
            return;
        }
        if (historyQueue.Writer.TryWrite(entry)) Interlocked.Increment(ref historyAccepted);
        else Interlocked.Increment(ref historyDropped);
    }

    async Task WriteHistoryAsync(SqliteConnection connection)
    {
        var queue = historyQueue!;
        var batch = new List<Entry>(auditOptions.BatchSize);
        var nextPrune = DateTime.UtcNow.AddMinutes(1);
        try
        {
            while (true)
            {
                if (Volatile.Read(ref historyShutdown) == 0)
                    await Task.Delay(250, historyStop.Token).ConfigureAwait(false);
                historyStop.Token.ThrowIfCancellationRequested();
                batch.Clear();
                while (batch.Count < auditOptions.BatchSize && queue.Reader.TryRead(out var entry))
                    batch.Add(entry);
                if (batch.Count > 0)
                {
                    try
                    {
                        using var transaction = connection.BeginTransaction();
                        foreach (var entry in batch) InsertHistory(connection, transaction, entry);
                        // Enforce the row cap in the same transaction so readers never see an oversized history.
                        using var trim = connection.CreateCommand();
                        trim.Transaction = transaction;
                        trim.CommandText = "DELETE FROM requests WHERE id IN (SELECT id FROM requests ORDER BY time, id LIMIT $excess)";
                        trim.Parameters.AddWithValue("$excess", Math.Max(0, retainedRows + batch.Count - auditOptions.MaxRows));
                        var removed = trim.ExecuteNonQuery();
                        transaction.Commit();
                        retainedRows = retainedRows + batch.Count - removed;
                    }
                    catch (Exception ex)
                    {
                        Interlocked.Add(ref historyFailedEntries, batch.Count);
                        ReportHistoryFailure(ex);
                    }
                    finally { Interlocked.Add(ref historyProcessed, batch.Count); }
                }
                if (DateTime.UtcNow >= nextPrune)
                {
                    try { PruneHistory(connection); }
                    catch (Exception ex) { ReportHistoryFailure(ex); }
                    nextPrune = DateTime.UtcNow.AddMinutes(1);
                }
                if (queue.Reader.Completion.IsCompleted) break;
            }
        }
        catch (OperationCanceledException) when (historyStop.IsCancellationRequested) { }
        catch (Exception ex) { ReportHistoryFailure(ex); }
        finally
        {
            queue.Writer.TryComplete();
            while (queue.Reader.TryRead(out _))
            {
                Interlocked.Increment(ref historyDropped);
                Interlocked.Increment(ref historyProcessed);
            }
            connection.Dispose();
        }
    }

    void ReportHistoryFailure(Exception ex)
    {
        var failures = Interlocked.Increment(ref historyWriteFailures);
        if (failures == 1 || failures % 100 == 0)
            log?.Invoke($"request history write failed: {ex.GetType().Name} (failures={failures}, failedEntries={Interlocked.Read(ref historyFailedEntries)})");
    }

    void PruneHistory(SqliteConnection connection)
    {
        using var transaction = connection.BeginTransaction();
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = "DELETE FROM requests WHERE time < $cutoff";
        command.Parameters.AddWithValue("$cutoff", DateTime.UtcNow.AddDays(-auditOptions.RetentionDays).ToString("O"));
        command.ExecuteNonQuery();
        command.CommandText = "SELECT COUNT(*) FROM requests";
        var count = (long)command.ExecuteScalar()!;
        command.CommandText = "DELETE FROM requests WHERE id IN (SELECT id FROM requests ORDER BY time, id LIMIT $excess)";
        command.Parameters.AddWithValue("$excess", Math.Max(0, count - auditOptions.MaxRows));
        var removed = command.ExecuteNonQuery();
        transaction.Commit();
        retainedRows = count - removed;
    }

    /// <summary>
    /// Waits at most FlushTimeout for all entries accepted before this call to be processed.
    /// SearchRequests is eventually consistent; call this before read-after-write assertions.
    /// False indicates a timeout, rejected entries, or a storage failure; inspect Snapshot().audit.
    /// </summary>
    public async Task<bool> FlushHistoryAsync(CancellationToken cancellationToken = default)
    {
        long target;
        lock (gate) target = historyAccepted;
        var elapsed = Stopwatch.StartNew();
        while (Interlocked.Read(ref historyProcessed) < target)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (elapsed.Elapsed >= auditOptions.FlushTimeout)
            {
                Interlocked.Increment(ref historyFlushTimeouts);
                log?.Invoke("request history flush timed out; queued audit records remain pending");
                return false;
            }
            await Task.Delay(10, cancellationToken).ConfigureAwait(false);
        }
        return Interlocked.Read(ref historyWriteFailures) == 0 && Interlocked.Read(ref historyDropped) == 0;
    }

    /// <summary>Completes admission and drains for a bounded interval. The worker alone owns its connection.</summary>
    public async Task StopHistoryAsync(CancellationToken cancellationToken = default)
    {
        if (Interlocked.Exchange(ref historyShutdown, 1) != 0) return;
        lock (gate) historyQueue?.Writer.TryComplete();
        try { await historyWorker.WaitAsync(auditOptions.FlushTimeout, cancellationToken).ConfigureAwait(false); }
        catch (Exception ex) when (ex is TimeoutException or OperationCanceledException)
        {
            Interlocked.Increment(ref historyFlushTimeouts);
            historyStop.Cancel();
            log?.Invoke($"request history shutdown flush interrupted; pending={Math.Max(0, Interlocked.Read(ref historyAccepted) - Interlocked.Read(ref historyProcessed))}");
        }
    }

    public void Dispose() => StopHistoryAsync().GetAwaiter().GetResult();

    object AuditSnapshot() => new
    {
        enabled = historyQueue != null,
        queueCapacity = auditOptions.QueueCapacity,
        pending = Math.Max(0, Interlocked.Read(ref historyAccepted) - Interlocked.Read(ref historyProcessed)),
        dropped = Interlocked.Read(ref historyDropped),
        writeFailures = Interlocked.Read(ref historyWriteFailures),
        failedEntries = Interlocked.Read(ref historyFailedEntries),
        flushTimeouts = Interlocked.Read(ref historyFlushTimeouts),
        retentionDays = auditOptions.RetentionDays,
        maxRows = auditOptions.MaxRows
    };
}
