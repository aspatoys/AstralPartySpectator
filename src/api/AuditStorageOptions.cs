namespace StandaloneSpectator;

/// <summary>Bounds audit memory, retained history and shutdown waiting. Invalid values fail startup.</summary>
public sealed class AuditStorageOptions
{
    public int QueueCapacity { get; init; } = 2048;
    public int BatchSize { get; init; } = 128;
    public int RetentionDays { get; init; } = 30;
    public int MaxRows { get; init; } = 100_000;
    public TimeSpan FlushTimeout { get; init; } = TimeSpan.FromSeconds(5);

    internal static AuditStorageOptions FromEnvironment() => new()
    {
        QueueCapacity = Read("SPECTATOR_AUDIT_QUEUE_CAPACITY", 2048),
        RetentionDays = Read("SPECTATOR_AUDIT_RETENTION_DAYS", 30),
        MaxRows = Read("SPECTATOR_AUDIT_MAX_ROWS", 100_000),
        FlushTimeout = TimeSpan.FromSeconds(Read("SPECTATOR_AUDIT_FLUSH_TIMEOUT_SECONDS", 5))
    };

    static int Read(string name, int fallback)
    {
        var value = Environment.GetEnvironmentVariable(name);
        if (string.IsNullOrWhiteSpace(value)) return fallback;
        if (int.TryParse(value, out var number) && number > 0) return number;
        throw new ArgumentException($"{name} must be a positive integer.");
    }

    internal void Validate()
    {
        if (QueueCapacity is < 1 or > 100_000 || BatchSize is < 1 or > 4096 ||
            RetentionDays is < 1 or > 3650 || MaxRows is < 1 or > 10_000_000 ||
            FlushTimeout < TimeSpan.FromMilliseconds(1) || FlushTimeout > TimeSpan.FromSeconds(60))
            throw new ArgumentOutOfRangeException(nameof(AuditStorageOptions), "Invalid audit storage bounds.");
    }
}
