namespace StandaloneSpectator;

/// <summary>
/// Owns the single extracted-schema load for the process. The generated game assembly is large and
/// JIT-heavy, so it is loaded once and reused instead of creating a collectible
/// <see cref="ProtocolMessages"/> (and a new set of JIT code pages) for every spectator query.
/// </summary>
public sealed class ProtocolSchema : IDisposable
{
    readonly string directory;
    readonly object gate = new();
    ProtocolMessages? messages;
    bool disposed;

    public ProtocolSchema(string directory)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(directory);
        this.directory = directory;
    }

    public ProtocolMessages Get()
    {
        lock (gate)
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            return messages ??= new ProtocolMessages(directory);
        }
    }

    public void Dispose()
    {
        ProtocolMessages? loaded;
        lock (gate)
        {
            if (disposed) return;
            disposed = true;
            loaded = messages;
            messages = null;
        }
        loaded?.Dispose();
    }
}
