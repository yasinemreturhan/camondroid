using System.Buffers.Binary;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace PhoneCam.Core;

public static class PhoneCamProtocol
{
    public const int Version = 1;
    public const int MaximumPayloadBytes = 16 * 1024 * 1024;
    private const int Magic = 0x50435031;
    private const int HeaderLength = 28;

    public static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        PropertyNameCaseInsensitive = false,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Skip,
    };

    public static async ValueTask<ProtocolFrame> ReadAsync(Stream input, CancellationToken cancellationToken)
    {
        var header = new byte[HeaderLength];
        await input.ReadExactlyAsync(header, cancellationToken).ConfigureAwait(false);
        if (BinaryPrimitives.ReadInt32BigEndian(header) != Magic)
            throw new ProtocolException("Invalid protocol magic.");
        if (header[4] != Version)
            throw new ProtocolException($"Unsupported protocol version {header[4]}.");
        var type = Enum.IsDefined(typeof(ProtocolFrameType), header[5])
            ? (ProtocolFrameType)header[5]
            : throw new ProtocolException($"Unknown frame type {header[5]}.");
        var flags = BinaryPrimitives.ReadUInt16BigEndian(header.AsSpan(6, 2));
        var payloadLength = BinaryPrimitives.ReadInt32BigEndian(header.AsSpan(8, 4));
        if (payloadLength is < 0 or > MaximumPayloadBytes)
            throw new ProtocolException($"Invalid payload length {payloadLength}.");
        var payload = new byte[payloadLength];
        await input.ReadExactlyAsync(payload, cancellationToken).ConfigureAwait(false);
        return new ProtocolFrame(
            type,
            flags,
            BinaryPrimitives.ReadInt64BigEndian(header.AsSpan(12, 8)),
            BinaryPrimitives.ReadInt64BigEndian(header.AsSpan(20, 8)),
            payload);
    }

    public static async ValueTask WriteAsync(Stream output, ProtocolFrame frame, CancellationToken cancellationToken)
    {
        if (frame.Payload.Length > MaximumPayloadBytes)
            throw new ProtocolException("Payload exceeds the protocol limit.");
        var header = new byte[HeaderLength];
        BinaryPrimitives.WriteInt32BigEndian(header, Magic);
        header[4] = Version;
        header[5] = (byte)frame.Type;
        BinaryPrimitives.WriteUInt16BigEndian(header.AsSpan(6, 2), frame.Flags);
        BinaryPrimitives.WriteInt32BigEndian(header.AsSpan(8, 4), frame.Payload.Length);
        BinaryPrimitives.WriteInt64BigEndian(header.AsSpan(12, 8), frame.TimestampUs);
        BinaryPrimitives.WriteInt64BigEndian(header.AsSpan(20, 8), frame.Sequence);
        await output.WriteAsync(header, cancellationToken).ConfigureAwait(false);
        await output.WriteAsync(frame.Payload, cancellationToken).ConfigureAwait(false);
        await output.FlushAsync(cancellationToken).ConfigureAwait(false);
    }
}

public enum ProtocolFrameType : byte
{
    PairRequest = 1,
    PairAck = 2,
    AuthRequest = 3,
    AuthAck = 4,
    VideoConfig = 10,
    VideoNal = 11,
    Telemetry = 12,
    AudioConfig = 13,
    AudioPcm = 14,
    Control = 20,
    Ping = 30,
    Pong = 31,
    Error = 40,
    End = 41,
    SdpOffer = 50,
    SdpAnswer = 51,
    IceCandidate = 52,
}

public static class ProtocolFrameFlags
{
    public const ushort None = 0;
    public const ushort KeyFrame = 1;
    public const ushort CodecConfig = 1 << 1;
}

public sealed record ProtocolFrame(
    ProtocolFrameType Type,
    ushort Flags,
    long TimestampUs,
    long Sequence,
    byte[] Payload)
{
    public static ProtocolFrame Json<T>(ProtocolFrameType type, T payload) =>
        new(type, ProtocolFrameFlags.None, 0, 0, JsonSerializer.SerializeToUtf8Bytes(payload, PhoneCamProtocol.JsonOptions));

    public T Deserialize<T>() => JsonSerializer.Deserialize<T>(Payload, PhoneCamProtocol.JsonOptions)
        ?? throw new ProtocolException($"Invalid {typeof(T).Name} payload.");
}

public sealed class ProtocolConnection(Stream stream) : IAsyncDisposable
{
    private readonly SemaphoreSlim _writeLock = new(1, 1);

    public ValueTask<ProtocolFrame> ReadAsync(CancellationToken cancellationToken) =>
        PhoneCamProtocol.ReadAsync(stream, cancellationToken);

    public async ValueTask WriteAsync(ProtocolFrame frame, CancellationToken cancellationToken)
    {
        await _writeLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try { await PhoneCamProtocol.WriteAsync(stream, frame, cancellationToken).ConfigureAwait(false); }
        finally { _writeLock.Release(); }
    }

    public async ValueTask DisposeAsync()
    {
        _writeLock.Dispose();
        await stream.DisposeAsync().ConfigureAwait(false);
    }
}

public sealed class ProtocolException(string message) : Exception(message);
