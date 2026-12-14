using System.Net.Sockets;
using System.Runtime.ExceptionServices;

namespace Spectator.Api.Engine;

/// <summary>
/// Lean single-connection RPC TCP client.
/// Eliminates the unused unsolicited-frame channel pump; processes frames synchronously in wire order.
/// </summary>
public sealed class NativeTcpClient : IAsyncDisposable
{
    private sealed record Pending(short Command, TaskCompletionSource<Frame> Result);

    private readonly object gate = new();
    private readonly Dictionary<long, Pending> pending = new();
    private readonly TcpClient tcp = new() { NoDelay = true };
    private readonly SemaphoreSlim writes = new(1, 1);
    private readonly CancellationTokenSource lifetime = new();
    private readonly TimeSpan rpcTimeout;
    private readonly Func<short, short> responseCommand;

    private NetworkStream? stream;
    private Task connectTask = Task.CompletedTask;
    private Task readerTask = Task.CompletedTask;
    private Exception? terminalError;
    private bool started;
    private long sequence = 100;
    private long sessionId;

    public NativeTcpClient(TimeSpan? rpcTimeout = null, Func<short, short>? responseCommand = null)
    {
        this.rpcTimeout = rpcTimeout ?? TimeSpan.FromSeconds(15);
        this.responseCommand = responseCommand ?? (cmd => checked((short)(cmd + 1)));
    }

    public long SessionId
    {
        get => Interlocked.Read(ref sessionId);
        set => Interlocked.Exchange(ref sessionId, value);
    }

    public event Action<Frame>? FrameReceived;

    public Exception? TerminalError
    {
        get { lock (gate) return terminalError; }
    }

    public bool IsAlive
    {
        get { lock (gate) return started && stream is not null && terminalError is null; }
    }

    public Task ConnectAsync(string host, int port, CancellationToken cancellationToken = default)
    {
        lock (gate)
        {
            ThrowIfTerminated();
            if (started) throw new InvalidOperationException("One connection attempt per client.");
            started = true;
            return connectTask = ConnectCoreAsync(host, port, cancellationToken);
        }
    }

    private async Task ConnectCoreAsync(string host, int port, CancellationToken cancellationToken)
    {
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, lifetime.Token, deadline.Token);
        try
        {
            await tcp.ConnectAsync(host, port, linked.Token).ConfigureAwait(false);
            lock (gate)
            {
                ThrowIfTerminated();
                stream = tcp.GetStream();
                readerTask = Task.Run(ReadLoopAsync);
            }
        }
        catch (OperationCanceledException) when (deadline.IsCancellationRequested && !cancellationToken.IsCancellationRequested && !lifetime.IsCancellationRequested)
        {
            var error = new TimeoutException("TCP connection timed out after 10 seconds.");
            Terminate(error);
            throw error;
        }
        catch (Exception ex)
        {
            Terminate(ex);
            throw;
        }
    }

    public async Task<Frame> CallAsync(short cmd, byte[] payload, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(payload);
        cancellationToken.ThrowIfCancellationRequested();

        short expected = responseCommand(cmd);
        long upsn = Interlocked.Increment(ref sequence);
        var frame = new Frame(SessionId, cmd, upsn, 0, 0, payload);
        var call = new Pending(expected, new TaskCompletionSource<Frame>(TaskCreationOptions.RunContinuationsAsynchronously));

        NetworkStream connection;
        lock (gate)
        {
            ThrowIfTerminated();
            connection = stream ?? throw new InvalidOperationException("ConnectAsync must complete before calling RPCs.");
            pending.Add(upsn, call);
        }

        using var timeout = new CancellationTokenSource(rpcTimeout);
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, timeout.Token, lifetime.Token);
        bool acquired = false;
        try
        {
            await writes.WaitAsync(linked.Token).ConfigureAwait(false);
            acquired = true;
            lock (gate) ThrowIfTerminated();
            try
            {
                await connection.WriteAsync(frame.Encode(), linked.Token).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                Terminate(ex);
                throw;
            }
            writes.Release();
            acquired = false;
            return await call.Result.Task.WaitAsync(linked.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw new OperationCanceledException(cancellationToken);
        }
        catch (OperationCanceledException) when (timeout.IsCancellationRequested)
        {
            throw new TimeoutException($"RPC command {cmd} timed out after {rpcTimeout.TotalSeconds:0}s.");
        }
        catch (OperationCanceledException)
        {
            Exception? error;
            lock (gate) error = terminalError;
            if (error is not null) ExceptionDispatchInfo.Capture(error).Throw();
            throw;
        }
        finally
        {
            if (acquired) writes.Release();
            lock (gate) pending.Remove(upsn);
            if (call.Result.Task.IsFaulted) _ = call.Result.Task.Exception;
        }
    }

    private async Task ReadLoopAsync()
    {
        try
        {
            while (true)
            {
                var frame = await Frame.ReadAsync(stream!, lifetime.Token).ConfigureAwait(false);
                Pending? call;
                lock (gate)
                {
                    pending.TryGetValue(frame.Upsn, out call);
                    if (call is not null && frame.Command != call.Command)
                        throw new InvalidDataException($"RPC response command {frame.Command} does not match expected {call.Command}.");
                }

                FrameReceived?.Invoke(frame);

                if (call is not null)
                {
                    lock (gate) pending.Remove(frame.Upsn);
                    call.Result.TrySetResult(frame);
                }
            }
        }
        catch (Exception ex)
        {
            Terminate(ex);
        }
    }

    private void ThrowIfTerminated()
    {
        if (terminalError is not null)
            throw new IOException("Transport has terminated.", terminalError);
    }

    private void Terminate(Exception error)
    {
        lock (gate)
        {
            if (terminalError is not null) return;
            terminalError = error;
            foreach (var call in pending.Values)
                call.Result.TrySetException(error);
            pending.Clear();
        }
        lifetime.Cancel();
        tcp.Dispose();
    }

    public async ValueTask DisposeAsync()
    {
        Terminate(new ObjectDisposedException(nameof(NativeTcpClient)));
        Task connect, reader;
        lock (gate) { connect = connectTask; reader = readerTask; }
        try { await connect.ConfigureAwait(false); } catch { /* ignore */ }
        await reader.ConfigureAwait(false);
    }
}
