using System.Collections.Concurrent;
using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Security.Cryptography;
using System.Text;
using PhoneCam.Core;
using PhoneCam.Security;

namespace PhoneCam.Network;

/// <summary>
/// Accepts phone connections and hands each authenticated one its own
/// <see cref="ConnectedPhoneSession"/>. Multiple phones can be connected and streaming
/// concurrently (docs/transport-evolution.md phase T4) — this class no longer enforces a
/// single active connection; picking which session feeds a preview/OBS/virtual-camera output
/// is the consumer's job (see MainWindow's session list).
/// </summary>
public sealed class PhoneCamServer : IAsyncDisposable
{
    private readonly DesktopIdentity _identity;
    private readonly IPairedDeviceStore _pairedDevices;
    private readonly PairingOfferManager _offers;
    private readonly ConcurrentDictionary<int, Task> _clients = new();
    private readonly ConcurrentDictionary<string, ConnectedPhoneSession> _sessions = new();
    private TcpListener? _listener;
    private CancellationTokenSource? _lifetime;
    private int _clientSequence;

    public PhoneCamServer(DesktopIdentity identity, IPairedDeviceStore pairedDevices, PairingOfferManager offers)
    {
        _identity = identity;
        _pairedDevices = pairedDevices;
        _offers = offers;
    }

    public event Action<PairedDevice>? PairingCompleted;
    public event Action<ConnectedPhoneSession>? SessionStarted;
    public event Action<ConnectedPhoneSession>? SessionEnded;
    public event Action<Exception>? ServerError;

    public int Port { get; private set; }

    /// <summary>Snapshot of currently connected phone sessions.</summary>
    public IReadOnlyCollection<ConnectedPhoneSession> Sessions => _sessions.Values.ToArray();

    public Task StartAsync(int port, CancellationToken cancellationToken = default)
    {
        if (_listener is not null) throw new InvalidOperationException("Server is already running.");
        _lifetime = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        _listener = new TcpListener(IPAddress.Any, port);
        _listener.Start();
        Port = ((IPEndPoint)_listener.LocalEndpoint).Port;
        _ = AcceptLoopAsync(_lifetime.Token);
        return Task.CompletedTask;
    }

    public PairingOffer CreatePairingOffer(TimeSpan? lifetime = null) => _offers.Create(
        PairingOfferManager.FindLocalIpv4(), Port, _identity.CertificateSha256, lifetime);

    public PairingOffer CreatePairingOffer(string advertisedHost, TimeSpan? lifetime = null)
    {
        if (!IPAddress.TryParse(advertisedHost, out var address) || address.AddressFamily != AddressFamily.InterNetwork)
            throw new ArgumentException("Pairing host must be a valid IPv4 address.", nameof(advertisedHost));
        if (IPAddress.IsLoopback(address))
            throw new ArgumentException("Pairing host cannot be a loopback address.", nameof(advertisedHost));
        return _offers.Create(address.ToString(), Port, _identity.CertificateSha256, lifetime);
    }

    private async Task AcceptLoopAsync(CancellationToken cancellationToken)
    {
        try
        {
            while (!cancellationToken.IsCancellationRequested)
            {
                var client = await _listener!.AcceptTcpClientAsync(cancellationToken).ConfigureAwait(false);
                client.NoDelay = true;
                var id = Interlocked.Increment(ref _clientSequence);
                var task = HandleClientAsync(client, cancellationToken);
                _clients[id] = task;
                _ = task.ContinueWith(
                    completed =>
                    {
                        _clients.TryRemove(id, out _);
                        if (completed.Exception is not null) ServerError?.Invoke(completed.Exception.GetBaseException());
                    },
                    CancellationToken.None,
                    TaskContinuationOptions.ExecuteSynchronously,
                    TaskScheduler.Default);
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { }
        catch (ObjectDisposedException) when (cancellationToken.IsCancellationRequested) { }
        catch (Exception exception) { ServerError?.Invoke(exception); }
    }

    private async Task HandleClientAsync(TcpClient tcpClient, CancellationToken cancellationToken)
    {
        await using var networkStream = tcpClient.GetStream();
        await using var sslStream = new SslStream(networkStream, leaveInnerStreamOpen: false);
        using (tcpClient)
        {
            await sslStream.AuthenticateAsServerAsync(
                new SslServerAuthenticationOptions
                {
                    ServerCertificate = _identity.Certificate,
                    EnabledSslProtocols = SslProtocols.Tls12 | SslProtocols.Tls13,
                    ClientCertificateRequired = false,
                },
                cancellationToken).ConfigureAwait(false);

            await using var connection = new ProtocolConnection(sslStream);
            var first = await connection.ReadAsync(cancellationToken).ConfigureAwait(false);
            switch (first.Type)
            {
                case ProtocolFrameType.PairRequest:
                    await HandlePairingAsync(connection, first, cancellationToken).ConfigureAwait(false);
                    break;
                case ProtocolFrameType.AuthRequest:
                    await HandleAuthenticatedSessionAsync(connection, first, tcpClient, cancellationToken).ConfigureAwait(false);
                    break;
                default:
                    await connection.WriteAsync(
                        ProtocolFrame.Json(ProtocolFrameType.Error, new WireError("AUTH_REQUIRED", "Pairing or authentication is required.", false)),
                        cancellationToken).ConfigureAwait(false);
                    break;
            }
        }
    }

    private async Task HandlePairingAsync(ProtocolConnection connection, ProtocolFrame frame, CancellationToken cancellationToken)
    {
        var request = frame.Deserialize<PairRequest>();
        if (request.Version != PhoneCamProtocol.Version || !_offers.TryConsume(request.Nonce, request.OneTimeSecret))
        {
            await connection.WriteAsync(
                ProtocolFrame.Json(ProtocolFrameType.Error, new WireError("PAIRING_REJECTED", "Pairing offer is invalid or expired.", false)),
                cancellationToken).ConfigureAwait(false);
            return;
        }

        var token = PairingOfferManager.RandomToken(32);
        var paired = new PairedDevice(
            request.PhoneId,
            SanitizeName(request.PhoneName),
            PairingOfferManager.Sha256(token),
            DateTimeOffset.UtcNow);
        _pairedDevices.Save(paired);
        await connection.WriteAsync(
            ProtocolFrame.Json(
                ProtocolFrameType.PairAck,
                new PairAck(PhoneCamProtocol.Version, _identity.ComputerId, _identity.ComputerName, token)),
            cancellationToken).ConfigureAwait(false);
        PairingCompleted?.Invoke(paired);
    }

    private async Task HandleAuthenticatedSessionAsync(
        ProtocolConnection connection,
        ProtocolFrame first,
        TcpClient tcpClient,
        CancellationToken cancellationToken)
    {
        var request = first.Deserialize<AuthRequest>();
        var paired = _pairedDevices.Find(request.PhoneId);
        var tokenHash = PairingOfferManager.Sha256(request.DeviceToken);
        var accepted = request.Version == PhoneCamProtocol.Version && paired is not null &&
            CryptographicOperations.FixedTimeEquals(
                Encoding.ASCII.GetBytes(paired.TokenSha256),
                Encoding.ASCII.GetBytes(tokenHash));
        var acknowledgement = ProtocolFrame.Json(
            ProtocolFrameType.AuthAck,
            new AuthAck(
                accepted,
                accepted ? Guid.NewGuid().ToString("N") : string.Empty,
                _identity.ComputerName,
                accepted ? null : "Device token was rejected."));
        if (!accepted)
        {
            await connection.WriteAsync(acknowledgement, cancellationToken).ConfigureAwait(false);
            return;
        }

        var session = new ConnectedPhoneSession(
            request.PhoneId,
            SanitizeName(request.PhoneName),
            tcpClient.Client.RemoteEndPoint?.ToString() ?? "unknown",
            connection);
        _sessions[session.SessionId] = session;
        var started = false;
        try
        {
            await connection.WriteAsync(acknowledgement, cancellationToken).ConfigureAwait(false);
            SessionStarted?.Invoke(session);
            started = true;
            while (!cancellationToken.IsCancellationRequested)
            {
                var frame = await session.ReadAsync(cancellationToken).ConfigureAwait(false);
                switch (frame.Type)
                {
                    case ProtocolFrameType.VideoConfig:
                        session.RaiseVideoConfigured(frame.Deserialize<VideoConfig>());
                        break;
                    case ProtocolFrameType.VideoNal:
                        session.RaiseVideoNalReceived(frame);
                        break;
                    case ProtocolFrameType.Telemetry:
                        session.RaiseTelemetryReceived(frame.Deserialize<DeviceTelemetry>());
                        break;
                    case ProtocolFrameType.AudioConfig:
                        session.RaiseAudioConfigured(frame.Deserialize<AudioConfig>());
                        break;
                    case ProtocolFrameType.AudioPcm:
                        session.RaiseAudioPcmReceived(frame);
                        break;
                    case ProtocolFrameType.SdpOffer:
                        session.RaiseSdpOfferReceived(WebRtcSignalingCodec.DecodeSdp(frame));
                        break;
                    case ProtocolFrameType.IceCandidate:
                        session.RaiseIceCandidateReceived(WebRtcSignalingCodec.DecodeIceCandidate(frame));
                        break;
                    case ProtocolFrameType.Ping:
                        await session.WriteAsync(
                            new ProtocolFrame(ProtocolFrameType.Pong, frame.Flags, frame.TimestampUs, frame.Sequence, frame.Payload),
                            cancellationToken).ConfigureAwait(false);
                        break;
                    case ProtocolFrameType.End:
                        return;
                    case ProtocolFrameType.Error:
                        session.RaiseRemoteError(frame.Deserialize<WireError>());
                        break;
                }
            }
        }
        finally
        {
            _sessions.TryRemove(session.SessionId, out _);
            if (started) SessionEnded?.Invoke(session);
        }
    }

    private static string SanitizeName(string value)
    {
        var clean = new string(value.Where(character => !char.IsControl(character)).Take(80).ToArray()).Trim();
        return string.IsNullOrWhiteSpace(clean) ? "Android phone" : clean;
    }

    public async ValueTask DisposeAsync()
    {
        _lifetime?.Cancel();
        _listener?.Stop();
        var sessions = _sessions.Values.ToArray();
        _sessions.Clear();
        foreach (var session in sessions) await session.DisposeAsync().ConfigureAwait(false);
        if (_clients.Count > 0)
        {
            try { await Task.WhenAll(_clients.Values).ConfigureAwait(false); }
            catch (OperationCanceledException) { }
            catch (IOException) { }
        }
        _lifetime?.Dispose();
    }
}
