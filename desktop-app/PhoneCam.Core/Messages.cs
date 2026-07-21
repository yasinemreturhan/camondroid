namespace PhoneCam.Core;

public sealed record PairRequest(int Version, string Nonce, string OneTimeSecret, string PhoneId, string PhoneName);
public sealed record PairAck(int Version, string ComputerId, string ComputerName, string DeviceToken);
public sealed record AuthRequest(int Version, string PhoneId, string DeviceToken, string PhoneName);
public sealed record AuthAck(bool Accepted, string SessionId, string ComputerName, string? Reason = null);
public sealed record VideoConfig(string Codec, int Width, int Height, int Fps, int BitrateKbps);
public sealed record AudioConfig(string Codec, int SampleRate, int Channels, int BitsPerSample);
public sealed record DeviceTelemetry(
    int? BatteryPercent,
    bool Charging,
    string ThermalStatus,
    float? ThermalHeadroom,
    bool PowerSaveMode,
    long EncodedFrames,
    long DroppedFrames,
    int ReconnectAttempt);
public sealed record ControlMessage(
    int Version,
    string Type,
    string? CameraId = null,
    int? BitrateKbps = null,
    bool? TorchEnabled = null,
    bool? MicrophoneEnabled = null);
public sealed record WireError(string Code, string Message, bool Retryable);
public sealed record SdpMessage(int Version, string Sdp);
public sealed record IceCandidateMessage(int Version, string? SdpMid, int SdpMLineIndex, string Candidate);

public sealed record ConnectedPhone(
    string PhoneId,
    string PhoneName,
    DateTimeOffset ConnectedAt,
    string RemoteAddress);

public sealed record PairingOffer(
    string Host,
    int Port,
    string CertificateSha256,
    string Nonce,
    string OneTimeSecret,
    DateTimeOffset ExpiresAt)
{
    public string ToUri() =>
        $"phonecam://pair?host={Uri.EscapeDataString(Host)}&port={Port}" +
        $"&fp={CertificateSha256}&nonce={Uri.EscapeDataString(Nonce)}" +
        $"&secret={Uri.EscapeDataString(OneTimeSecret)}&expires={ExpiresAt.ToUnixTimeSeconds()}";
}
