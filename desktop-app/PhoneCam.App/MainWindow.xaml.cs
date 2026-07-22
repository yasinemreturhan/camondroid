using System.ComponentModel;
using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using PhoneCam.Core;
using PhoneCam.Media;
using PhoneCam.Network;
using PhoneCam.Obs;
using PhoneCam.Security;
using QRCoder;

namespace PhoneCam.App;

public partial class MainWindow : Window
{
    private readonly CancellationTokenSource _lifetime = new();
    private readonly DispatcherTimer _previewStatsTimer;
    private readonly List<ConnectedPhoneSession> _sessions = new();
    private readonly Dictionary<ConnectedPhoneSession, WebRtcMediaTransport> _webRtcTransports = new();
    private PhoneCamServer? _server;
    private ConnectedPhoneSession? _activeSession;
    private bool _refreshingSessions;
    private FfmpegVideoPipeline? _videoPipeline;
    private FfmpegAudioPipeline? _audioPipeline;
    private WriteableBitmap? _previewBitmap;
    private VideoConfig? _lastVideoConfig;
    private int _rotationDegrees;
    private bool _mirrorHorizontal;
    private bool _torchEnabled;
    private bool _microphoneEnabled;
    private long _lastRenderedSequence;
    private long _presentedFrames;
    private long _supersededPreviewFrames;
    private DecodedVideoFrame? _latestDecodedFrame;
    private long _previousDecodedFrames;
    private long _previousPresentedFrames;
    private long _previousSupersededFrames;
    private bool _refreshingPairingAddresses;

    public MainWindow()
    {
        InitializeComponent();
        RefreshPairingAddresses();
        ObsUrlText.Text = ObsIntegration.MediaSourceUrl;
        ObsAudioUrlText.Text = ObsIntegration.AudioSourceUrl;
        ObsStatusText.Text = ObsIntegration.IsObsRunning() ? "OBS çalışıyor" : "OBS çalışmıyor";
        Loaded += Window_Loaded;
        CompositionTarget.Rendering += CompositionTarget_Rendering;
        _previewStatsTimer = new DispatcherTimer(TimeSpan.FromSeconds(1), DispatcherPriority.Background, ShowPreviewStats, Dispatcher);
        _previewStatsTimer.Start();
    }

    private async void Window_Loaded(object sender, RoutedEventArgs e)
    {
        try
        {
            var identity = new DesktopIdentityStore().LoadOrCreate();
            _server = new PhoneCamServer(identity, new DpapiPairedDeviceStore(), new PairingOfferManager());
            _server.PairingCompleted += _ => OnUi(() =>
            {
                StatusText.Text = "Telefon eşleştirildi; Android'den yayını başlatın.";
            });
            _server.SessionStarted += session => OnUi(() => HandleSessionStarted(session));
            _server.SessionEnded += session => OnUi(() => HandleSessionEnded(session));
            _server.ServerError += exception => OnUi(() => StatusText.Text = $"Alıcı hatası: {FriendlyError(exception)}");
            await _server.StartAsync(45820, _lifetime.Token);
            ShowNewPairingOffer();
            StatusText.Text = "Alıcı hazır. QR kodunu Android uygulamasıyla tarayın.";
        }
        catch (Exception exception)
        {
            StatusText.Text = $"Başlatılamadı: {FriendlyError(exception)}";
        }
    }

    /// <summary>
    /// Multiple phones can be paired and connected at once (docs/transport-evolution.md phase
    /// T4); exactly one is "active" and feeds the preview/OBS relay/controls at a time, chosen
    /// via <see cref="ActiveSessionBox"/>. Each session gets its own event subscriptions here so
    /// only the active one's frames reach the shared pipeline below.
    /// </summary>
    private void HandleSessionStarted(ConnectedPhoneSession session)
    {
        _sessions.Add(session);
        session.VideoConfigured += config => { if (session == _activeSession) OnUiAsync(() => ConfigureVideoAsync(config)); };
        session.VideoNalReceived += frame =>
        {
            if (session == _activeSession) _videoPipeline?.TryWrite(frame.Payload, (frame.Flags & ProtocolFrameFlags.KeyFrame) != 0);
        };
        session.AudioConfigured += config => { if (session == _activeSession) OnUiAsync(() => ConfigureAudioAsync(config)); };
        session.AudioPcmReceived += frame => { if (session == _activeSession) _audioPipeline?.TryWrite(frame.Payload); };
        session.TelemetryReceived += telemetry => { if (session == _activeSession) OnUi(() => ShowTelemetry(telemetry)); };
        session.RemoteError += error => { if (session == _activeSession) OnUi(() => HandleRemoteError(error)); };
        session.SdpOfferReceived += offer => OnUiAsync(() => HandleWebRtcOfferAsync(session, offer));
        session.IceCandidateReceived += candidate =>
        {
            if (_webRtcTransports.TryGetValue(session, out var transport)) transport.AddRemoteIceCandidate(candidate);
        };

        RefreshSessionList();
        if (_activeSession is null) SetActiveSession(session);
        UpdatePhoneSummary();
        StatusText.Text = "Güvenli telefon bağlantısı kuruldu.";
    }

    private void HandleSessionEnded(ConnectedPhoneSession session)
    {
        _sessions.Remove(session);
        if (_webRtcTransports.Remove(session, out var transport)) _ = transport.DisposeAsync();
        RefreshSessionList();
        UpdatePhoneSummary();
        if (session != _activeSession) return;
        SetActiveSession(_sessions.FirstOrDefault());
        StatusText.Text = _activeSession is null
            ? "Bağlantı kesildi; Android otomatik yeniden bağlanacak."
            : $"{session.PhoneName} bağlantısı kesildi; {_activeSession.PhoneName} gösteriliyor.";
    }

    private void UpdatePhoneSummary()
    {
        ConnectionText.Text = _sessions.Count switch
        {
            0 => "Telefon bekleniyor",
            1 => "Bağlı",
            _ => $"{_sessions.Count} telefon bağlı",
        };
        PhoneText.Text = _sessions.Count == 0
            ? "Henüz bağlı cihaz yok"
            : string.Join("\n", _sessions.Select(s => $"{s.PhoneName} · {s.RemoteAddress}"));
    }

    private void RefreshSessionList()
    {
        _refreshingSessions = true;
        try
        {
            ActiveSessionBox.ItemsSource = null;
            ActiveSessionBox.ItemsSource = _sessions;
            ActiveSessionBox.SelectedItem = _activeSession is not null && _sessions.Contains(_activeSession) ? _activeSession : null;
        }
        finally
        {
            _refreshingSessions = false;
        }
    }

    private void SetActiveSession(ConnectedPhoneSession? session)
    {
        _activeSession = session;
        if (!_refreshingSessions) ActiveSessionBox.SelectedItem = session;
        _lastVideoConfig = null;
        WaitingPanel.Visibility = Visibility.Visible;
        PreviewStatusText.Text = session is null ? "Telefon bekleniyor" : "Video bekleniyor";
    }

    private void ActiveSessionBox_SelectionChanged(object sender, System.Windows.Controls.SelectionChangedEventArgs e)
    {
        if (_refreshingSessions) return;
        if (ActiveSessionBox.SelectedItem is ConnectedPhoneSession session && session != _activeSession) SetActiveSession(session);
    }

    private void HandleRemoteError(WireError error)
    {
        if (error.Code == "TORCH_UNAVAILABLE")
        {
            _torchEnabled = false;
            TorchButton.Content = "Flaşı aç";
        }
        if (error.Code is "MICROPHONE_CAPTURE_FAILED" or "MICROPHONE_PERMISSION_REQUIRED")
        {
            _microphoneEnabled = false;
            MicrophoneButton.Content = "Mikrofonu aç";
        }
        StatusText.Text = error.Message;
    }

    /// <summary>
    /// Experimental WebRTC video path (T2 spike, see docs/transport-evolution.md). The phone
    /// always offers; we answer and relay ICE over the existing pinned-TLS signaling channel.
    /// Video frames arrive through the same VideoNalReceived-style callback as the PCP1 path,
    /// so the decode/preview/OBS pipeline below is unchanged either way.
    /// </summary>
    private async Task HandleWebRtcOfferAsync(ConnectedPhoneSession session, SdpMessage offer)
    {
        if (_webRtcTransports.Remove(session, out var previous)) await previous.DisposeAsync();
        var transport = new WebRtcMediaTransport();
        _webRtcTransports[session] = transport;
        transport.VideoNalReceived += frame =>
        {
            if (session == _activeSession) _videoPipeline?.TryWrite(frame.Payload, (frame.Flags & ProtocolFrameFlags.KeyFrame) != 0);
        };
        transport.LocalIceCandidateGathered += candidate => _ = session.SendIceCandidateAsync(candidate, _lifetime.Token);
        try
        {
            var answerSdp = await transport.CreateAnswerAsync(offer.Sdp);
            await session.SendSdpAnswerAsync(answerSdp, _lifetime.Token);
            if (session == _activeSession) StatusText.Text = "WebRTC (deneysel) bağlantısı kuruluyor…";
        }
        catch (Exception exception)
        {
            StatusText.Text = $"{session.PhoneName}: WebRTC (deneysel) başarısız: {FriendlyError(exception)}";
        }
    }

    private async Task ConfigureAudioAsync(AudioConfig config)
    {
        if (_audioPipeline is not null) await _audioPipeline.DisposeAsync();
        try
        {
            _audioPipeline = new FfmpegAudioPipeline(config);
            _audioPipeline.PipelineError += exception =>
                OnUi(() => AudioStatusText.Text = $"Ses hatası: {exception.Message}");
            _microphoneEnabled = true;
            MicrophoneButton.IsEnabled = true;
            MicrophoneButton.Content = "Mikrofonu kapat";
            AudioStatusText.Text = $"Telefon mikrofonu · {config.SampleRate / 1_000} kHz mono · OBS Opus çıkışı aktif";
        }
        catch (Exception exception)
        {
            AudioStatusText.Text = $"Ses başlatılamadı: {FriendlyError(exception)}";
        }
    }

    private async Task ConfigureVideoAsync(VideoConfig config)
    {
        _lastVideoConfig = config;
        Interlocked.Exchange(ref _latestDecodedFrame, null)?.Dispose();
        _previousDecodedFrames = 0;
        _previousPresentedFrames = Interlocked.Read(ref _presentedFrames);
        _previousSupersededFrames = Interlocked.Read(ref _supersededPreviewFrames);
        if (_videoPipeline is not null) await _videoPipeline.DisposeAsync();
        try
        {
            _videoPipeline = new FfmpegVideoPipeline(config, new VideoTransform(_rotationDegrees, _mirrorHorizontal));
            _previewBitmap = new WriteableBitmap(
                _videoPipeline.OutputWidth,
                _videoPipeline.OutputHeight,
                96,
                96,
                PixelFormats.Bgra32,
                null);
            PreviewImage.Source = _previewBitmap;
            _videoPipeline.FrameDecoded += QueueLatestPreviewFrame;
            _videoPipeline.PipelineError += exception => OnUi(() => StatusText.Text = $"Video hatası: {exception.Message}");
            _videoPipeline.PipelineWarning += warning => OnUi(() => ObsStatusText.Text = warning);
            _videoPipeline.RecoveryRequested += reason => _ = RequestDecoderRecoveryAsync(reason);
            VideoText.Text = $"{config.Width}×{config.Height} · {config.Fps} FPS\nH.264 · {config.BitrateKbps:N0} kbps · dönüş {_rotationDegrees}° · ayna {(_mirrorHorizontal ? "açık" : "kapalı")}";
            WaitingPanel.Visibility = Visibility.Collapsed;
            StatusText.Text = "H.264 akışı alınıyor; OBS yerel çıkışı aktif.";
        }
        catch (Exception exception)
        {
            WaitingPanel.Visibility = Visibility.Visible;
            PreviewStatusText.Text = "Decoder başlatılamadı";
            StatusText.Text = FriendlyError(exception);
        }
    }

    private void RenderFrame(DecodedVideoFrame frame)
    {
        try
        {
            if (_previewBitmap is null || frame.Width != _previewBitmap.PixelWidth || frame.Height != _previewBitmap.PixelHeight) return;
            _previewBitmap.WritePixels(
                new Int32Rect(0, 0, frame.Width, frame.Height),
                frame.Bgra,
                checked(frame.Width * 4),
                0);
            _lastRenderedSequence = frame.Sequence;
            Interlocked.Increment(ref _presentedFrames);
        }
        finally
        {
            frame.Dispose();
        }
    }

    private void QueueLatestPreviewFrame(DecodedVideoFrame frame)
    {
        var superseded = Interlocked.Exchange(ref _latestDecodedFrame, frame);
        if (superseded is null) return;
        Interlocked.Increment(ref _supersededPreviewFrames);
        superseded.Dispose();
    }

    private void CompositionTarget_Rendering(object? sender, EventArgs e)
    {
        var frame = Interlocked.Exchange(ref _latestDecodedFrame, null);
        if (frame is not null) RenderFrame(frame);
    }

    private void ShowPreviewStats(object? sender, EventArgs e)
    {
        var metrics = _videoPipeline?.Metrics;
        if (metrics is null) return;
        var presented = Interlocked.Read(ref _presentedFrames);
        var superseded = Interlocked.Read(ref _supersededPreviewFrames);
        var decodedFps = metrics.DecodedFrames - _previousDecodedFrames;
        var presentedFps = presented - _previousPresentedFrames;
        var supersededFps = superseded - _previousSupersededFrames;
        _previousDecodedFrames = metrics.DecodedFrames;
        _previousPresentedFrames = presented;
        _previousSupersededFrames = superseded;
        FrameText.Text =
            $"decode {decodedFps} FPS · ekran {presentedFps} FPS · UI birleştirilen {supersededFps}/sn · decoder kaybı {metrics.DecoderQueueDrops:N0}";
        if (_audioPipeline?.Metrics is { } audioMetrics)
        {
            AudioStatusText.Text =
                $"Telefon mikrofonu · seviye %{audioMetrics.PeakPercent} · OBS Opus · alınan {audioMetrics.ReceivedFrames:N0} · ses kuyruk kaybı {audioMetrics.QueueDrops:N0}";
        }
    }

    private void ShowTelemetry(DeviceTelemetry telemetry)
    {
        var battery = telemetry.BatteryPercent is null ? "bilinmiyor" : $"%{telemetry.BatteryPercent}";
        var headroom = telemetry.ThermalHeadroom is null ? "yok" : telemetry.ThermalHeadroom.Value.ToString("0.00");
        TelemetryText.Text =
            $"Batarya: {battery}{(telemetry.Charging ? " · şarj oluyor" : string.Empty)}\n" +
            $"Termal: {telemetry.ThermalStatus} · headroom {headroom}\n" +
            $"Encode: {telemetry.EncodedFrames:N0} · düşen: {telemetry.DroppedFrames:N0}";
    }

    private void ShowNewPairingOffer()
    {
        if (_server is null) return;
        var offer = PairingAddressBox.SelectedItem is PairingNetworkCandidate candidate
            ? _server.CreatePairingOffer(candidate.Address)
            : _server.CreatePairingOffer();
        PairingQrImage.Source = CreateQrImage(offer.ToUri());
        var link = PairingAddressBox.SelectedItem is PairingNetworkCandidate selected
            ? selected.DisplayName
            : "Otomatik adres";
        PairingText.Text = $"{link}\nSunucu: {offer.Host}:{offer.Port}\nSüre sonu: {offer.ExpiresAt.ToLocalTime():HH:mm:ss}";
    }

    private void RefreshPairingAddresses()
    {
        _refreshingPairingAddresses = true;
        try
        {
            var previousAddress = (PairingAddressBox.SelectedItem as PairingNetworkCandidate)?.Address;
            var candidates = PairingNetworkInterfaces.EnumerateIpv4();
            PairingAddressBox.ItemsSource = candidates;
            PairingAddressBox.SelectedItem = candidates.FirstOrDefault(candidate => candidate.Address == previousAddress)
                ?? candidates.FirstOrDefault();
        }
        finally
        {
            _refreshingPairingAddresses = false;
        }
    }

    private static BitmapImage CreateQrImage(string value)
    {
        using var generator = new QRCodeGenerator();
        using var data = generator.CreateQrCode(value, QRCodeGenerator.ECCLevel.Q);
        using var qr = new PngByteQRCode(data);
        using var stream = new MemoryStream(qr.GetGraphic(8));
        var bitmap = new BitmapImage();
        bitmap.BeginInit();
        bitmap.CacheOption = BitmapCacheOption.OnLoad;
        bitmap.StreamSource = stream;
        bitmap.EndInit();
        bitmap.Freeze();
        return bitmap;
    }

    private void NewPairingCode_Click(object sender, RoutedEventArgs e) => ShowNewPairingOffer();

    private void RefreshPairingAddresses_Click(object sender, RoutedEventArgs e)
    {
        RefreshPairingAddresses();
        ShowNewPairingOffer();
    }

    private void PairingAddressBox_SelectionChanged(object sender, System.Windows.Controls.SelectionChangedEventArgs e)
    {
        if (!_refreshingPairingAddresses && _server is not null) ShowNewPairingOffer();
    }

    private async void SwitchCamera_Click(object sender, RoutedEventArgs e) =>
        await SendControlAsync(new ControlMessage(PhoneCamProtocol.Version, "switch_camera"));

    private async void RequestKeyframe_Click(object sender, RoutedEventArgs e) => await RequestKeyFrameAsync();

    private async void StopStream_Click(object sender, RoutedEventArgs e) =>
        await SendControlAsync(new ControlMessage(PhoneCamProtocol.Version, "stop"));

    private async void RotateClockwise_Click(object sender, RoutedEventArgs e)
    {
        _rotationDegrees = (_rotationDegrees + 90) % 360;
        await ReconfigureTransformAsync();
    }

    private async void ResetRotation_Click(object sender, RoutedEventArgs e)
    {
        _rotationDegrees = 0;
        await ReconfigureTransformAsync();
    }

    private async void ToggleMirror_Click(object sender, RoutedEventArgs e)
    {
        _mirrorHorizontal = !_mirrorHorizontal;
        MirrorButton.Content = _mirrorHorizontal ? "Aynayı kapat" : "Yatay ayna";
        await ReconfigureTransformAsync();
    }

    private async void ToggleTorch_Click(object sender, RoutedEventArgs e)
    {
        _torchEnabled = !_torchEnabled;
        TorchButton.Content = _torchEnabled ? "Flaşı kapat" : "Flaşı aç";
        await SendControlAsync(new ControlMessage(
            PhoneCamProtocol.Version,
            "set_torch",
            TorchEnabled: _torchEnabled));
    }

    private async void ToggleMicrophone_Click(object sender, RoutedEventArgs e)
    {
        _microphoneEnabled = !_microphoneEnabled;
        MicrophoneButton.Content = _microphoneEnabled ? "Mikrofonu kapat" : "Mikrofonu aç";
        await SendControlAsync(new ControlMessage(
            PhoneCamProtocol.Version,
            "set_microphone",
            MicrophoneEnabled: _microphoneEnabled));
    }

    private async Task ReconfigureTransformAsync()
    {
        if (_lastVideoConfig is null)
        {
            StatusText.Text = "Döndürmek için önce video akışını başlatın.";
            return;
        }
        await ConfigureVideoAsync(_lastVideoConfig);
        await RequestKeyFrameAsync();
    }

    private async Task SendControlAsync(ControlMessage message)
    {
        try
        {
            if (_activeSession is null) throw new InvalidOperationException("Aktif telefon yok.");
            await _activeSession.SendControlAsync(message, _lifetime.Token);
        }
        catch (Exception exception) { StatusText.Text = FriendlyError(exception); }
    }

    /// <summary>
    /// The PCP1 "request_keyframe" CONTROL message only reaches Android's H264SurfaceEncoder,
    /// which isn't running when WebRTC is the active session's video path -- route to the WebRTC
    /// transport's own RTCP PLI instead when one exists for the active session.
    /// </summary>
    private async Task RequestKeyFrameAsync()
    {
        if (_activeSession is not null && _webRtcTransports.TryGetValue(_activeSession, out var transport))
        {
            transport.RequestKeyFrame();
            return;
        }
        await SendControlAsync(new ControlMessage(PhoneCamProtocol.Version, "request_keyframe"));
    }

    private async Task RequestDecoderRecoveryAsync(string reason)
    {
        OnUi(() => StatusText.Text = reason);
        await RequestKeyFrameAsync();
    }

    private void OnUi(Action action) => Dispatcher.BeginInvoke(action);
    private void OnUiAsync(Func<Task> action) => Dispatcher.BeginInvoke(action);

    private static string FriendlyError(Exception exception) => exception switch
    {
        FileNotFoundException => exception.Message,
        UnauthorizedAccessException => "Güvenli yerel depoya erişilemedi.",
        IOException => "Bağlantı veya medya hattı kapandı.",
        _ => exception.Message,
    };

    protected override void OnClosing(CancelEventArgs e)
    {
        _lifetime.Cancel();
        base.OnClosing(e);
    }

    protected override async void OnClosed(EventArgs e)
    {
        CompositionTarget.Rendering -= CompositionTarget_Rendering;
        _previewStatsTimer.Stop();
        Interlocked.Exchange(ref _latestDecodedFrame, null)?.Dispose();
        if (_videoPipeline is not null) await _videoPipeline.DisposeAsync();
        if (_audioPipeline is not null) await _audioPipeline.DisposeAsync();
        foreach (var transport in _webRtcTransports.Values) await transport.DisposeAsync();
        _webRtcTransports.Clear();
        if (_server is not null) await _server.DisposeAsync();
        _lifetime.Dispose();
        base.OnClosed(e);
    }
}
