using System.Buffers.Binary;
using PhoneCam.Core;

namespace PhoneCam.Tests;

public sealed class ProtocolTests
{
    [Fact]
    public async Task FrameRoundTripPreservesHeaderAndPayload()
    {
        var expected = new ProtocolFrame(
            ProtocolFrameType.VideoNal,
            ProtocolFrameFlags.KeyFrame,
            123_456,
            42,
            [0, 0, 0, 1, 0x65, 0x88]);
        await using var stream = new MemoryStream();

        await PhoneCamProtocol.WriteAsync(stream, expected, CancellationToken.None);
        Assert.Equal(0x50435031, BinaryPrimitives.ReadInt32BigEndian(stream.ToArray()));
        stream.Position = 0;
        var actual = await PhoneCamProtocol.ReadAsync(stream, CancellationToken.None);

        Assert.Equal(expected.Type, actual.Type);
        Assert.Equal(expected.Flags, actual.Flags);
        Assert.Equal(expected.TimestampUs, actual.TimestampUs);
        Assert.Equal(expected.Sequence, actual.Sequence);
        Assert.Equal(expected.Payload, actual.Payload);
    }

    [Fact]
    public async Task OversizedPayloadIsRejectedBeforeAllocation()
    {
        var bytes = new byte[28];
        BinaryPrimitives.WriteInt32BigEndian(bytes, 0x50435031);
        bytes[4] = PhoneCamProtocol.Version;
        bytes[5] = (byte)ProtocolFrameType.VideoNal;
        BinaryPrimitives.WriteInt32BigEndian(bytes.AsSpan(8), PhoneCamProtocol.MaximumPayloadBytes + 1);
        await using var stream = new MemoryStream(bytes);

        await Assert.ThrowsAsync<ProtocolException>(async () =>
            await PhoneCamProtocol.ReadAsync(stream, CancellationToken.None));
    }

    [Fact]
    public void JsonMessagesUseTheAndroidWireNames()
    {
        var frame = ProtocolFrame.Json(
            ProtocolFrameType.Control,
            new ControlMessage(1, "set_bitrate", BitrateKbps: 2_500));
        var json = System.Text.Encoding.UTF8.GetString(frame.Payload);

        Assert.Contains("\"version\":1", json, StringComparison.Ordinal);
        Assert.Contains("\"type\":\"set_bitrate\"", json, StringComparison.Ordinal);
        Assert.Contains("\"bitrateKbps\":2500", json, StringComparison.Ordinal);

        var torchFrame = ProtocolFrame.Json(
            ProtocolFrameType.Control,
            new ControlMessage(1, "set_torch", TorchEnabled: true));
        var torchJson = System.Text.Encoding.UTF8.GetString(torchFrame.Payload);
        Assert.Contains("\"torchEnabled\":true", torchJson, StringComparison.Ordinal);

        var microphoneFrame = ProtocolFrame.Json(
            ProtocolFrameType.Control,
            new ControlMessage(1, "set_microphone", MicrophoneEnabled: true));
        var microphoneJson = System.Text.Encoding.UTF8.GetString(microphoneFrame.Payload);
        Assert.Contains("\"microphoneEnabled\":true", microphoneJson, StringComparison.Ordinal);
    }
}
