using System.Buffers.Binary;
using System.Collections.Immutable;

namespace Spectator.Api.Engine;

/// <summary>35-byte big-endian game wire frame.</summary>
public sealed record Frame
{
    public const int HeaderLength = 35;
    public const int MaxPayloadLength = 8 * 1024 * 1024;

    public long SessionId { get; }
    public short Command { get; }
    public byte Version1 { get; }
    public byte Version2 { get; }
    public byte Version3 { get; }
    public long Upsn { get; }
    public long Downsn { get; }
    public short Error { get; }
    public ImmutableArray<byte> Payload { get; }

    public Frame(long sessionId, short command, long upsn, long downsn, short error,
        ReadOnlySpan<byte> payload, byte version1 = 1, byte version2 = 0, byte version3 = 0)
    {
        if (payload.Length > MaxPayloadLength) throw new ArgumentOutOfRangeException(nameof(payload));
        SessionId = sessionId;
        Command = command;
        Upsn = upsn;
        Downsn = downsn;
        Error = error;
        Version1 = version1;
        Version2 = version2;
        Version3 = version3;
        Payload = ImmutableArray.Create(payload.ToArray());
    }

    public byte[] Encode()
    {
        var bytes = new byte[HeaderLength + Payload.Length];
        BinaryPrimitives.WriteInt32BigEndian(bytes, Payload.Length);
        BinaryPrimitives.WriteInt64BigEndian(bytes.AsSpan(4), SessionId);
        BinaryPrimitives.WriteInt16BigEndian(bytes.AsSpan(12), Command);
        bytes[14] = Version1;
        bytes[15] = Version2;
        bytes[16] = Version3;
        BinaryPrimitives.WriteInt64BigEndian(bytes.AsSpan(17), Upsn);
        BinaryPrimitives.WriteInt64BigEndian(bytes.AsSpan(25), Downsn);
        BinaryPrimitives.WriteInt16BigEndian(bytes.AsSpan(33), Error);
        Payload.AsSpan().CopyTo(bytes.AsSpan(HeaderLength));
        return bytes;
    }

    public static async Task<Frame> ReadAsync(Stream stream, CancellationToken cancellationToken = default)
    {
        var header = new byte[HeaderLength];
        await stream.ReadExactlyAsync(header.AsMemory(0, 4), cancellationToken).ConfigureAwait(false);
        int length = BinaryPrimitives.ReadInt32BigEndian(header);
        if (length < 0 || length > MaxPayloadLength)
            throw new InvalidDataException($"Invalid frame payload length: {length}.");
        await stream.ReadExactlyAsync(header.AsMemory(4), cancellationToken).ConfigureAwait(false);
        var payload = new byte[length];
        await stream.ReadExactlyAsync(payload, cancellationToken).ConfigureAwait(false);
        return new Frame(
            BinaryPrimitives.ReadInt64BigEndian(header.AsSpan(4)),
            BinaryPrimitives.ReadInt16BigEndian(header.AsSpan(12)),
            BinaryPrimitives.ReadInt64BigEndian(header.AsSpan(17)),
            BinaryPrimitives.ReadInt64BigEndian(header.AsSpan(25)),
            BinaryPrimitives.ReadInt16BigEndian(header.AsSpan(33)),
            payload,
            header[14],
            header[15],
            header[16]);
    }
}
