using System.ComponentModel;
using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Threading;
using PhoneCam.Core;
using PhoneCam.Media;
using PhoneCam.Network;
using PhoneCam.Obs;
using PhoneCam.Security;
using QRCoder;

namespace PhoneCam.Linux;

/// <summary>Linux composition root for secure pairing, preview, telemetry, and camera controls.</summary>
public sealed class MainWindow : Window
{
    private readonly CancellationTokenSource _lifetime = new();
    private readonly DispatcherTimer _previewTimer;
    private readonly Image _preview = new() { Stretch = Stretch.Uniform };
    private readonly Image _pairingQr = new() { Width = 220, Height = 220, Stretch = Stretch.Uniform };
    private readonly TextBox _host = new() { Text = PairingOfferManager.FindLocalIpv4() };
    private readonly ComboBox _networkCandidates = new();
    private readonly ComboBox _sessionSelector = new() { DisplayMemberBinding = new Avalonia.Data.Binding(nameof(ConnectedPhoneSession.PhoneName)) };
    private readonly TextBlock _pairingText = Label("Alıcı başlatılıyor…");
    private readonly TextBlock _connectionText = Label("Telefon bekleniyor");
    private readonly TextBlock _videoText = Label("Video yapılandırması bekleniyor");
    private readonly TextBlock _telemetryText = Label("Telemetri bekleniyor");
    private readonly TextBlock _audioText = Label("Telefon mikrofonu bekleniyor");
    private readonly TextBlock _statusText = Label("PhoneCam Pro Linux başlatılıyor…");
    private readonly TextBlock _frameText = Label("0 kare");
    private readonly Button _mirrorButton = ActionButton("Yatay ayna");
    private readonly Button _torchButton = ActionButton("Flaşı aç");
    private readonly Button _microphoneButton = ActionButton("Mikrofon kapalı");
    private readonly List<ConnectedPhoneSession> _sessions = new();
    private PhoneCamServer? _server;
    private ConnectedPhoneSession? _activeSession;
    private bool _refreshingSessions;
    private FfmpegVideoPipeline? _videoPipeline;
    private FfmpegAudioPipeline? _audioPipeline;
    private WriteableBitmap? _previewBitmap;
    private Bitmap? _qrBitmap;
    private DecodedVideoFrame? _latestFrame;
    private VideoConfig? _lastVideoConfig;
    private int _rotationDegrees;
    private bool _mirrorHorizontal;
    private bool _torchEnabled;
    private bool _microphoneEnabled;
    private long _presentedFrames;
    private long _coalescedFrames;
    private long _previousDecodedFrames;
    private long _previousPresentedFrames;
    private long _previousCoalescedFrames;
    private int _statsTicks;

    public MainWindow()
    {
        Title = "PhoneCam Pro — Linux";
        Width = 1380;
        Height = 840;
        MinWidth = 1050;
        MinHeight = 680;
        Background = Brush.Parse("#0D1117");
        Content = BuildLayout();
        RefreshNetworkCandidates();
        _sessionSelector.SelectionChanged += SessionSelectorChanged;
        _microphoneButton.IsEnabled = false;
        Opened += async (_, _) => await StartReceiverAsync();
        _previewTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(16) };
        _previewTimer.Tick += (_, _) => PresentLatestFrame();
        _previewTimer.Start();
    }

    private Control BuildLayout()
    {
        var root = new Grid
        {
            Margin = new Thickness(12),
            ColumnDefinitions = new ColumnDefinitions("300,*,320"),
            RowDefinitions = new RowDefinitions("*,58"),
        };

        var pairing = Section(
            Header("EŞLEŞTİRME"),
            _connectionText,
            Label("Önizlenen/OBS'e giden telefon:"),
            _sessionSelector,
            Label("Wi-Fi veya USB tethering adaptörü:"),
            _networkCandidates,
            ActionButton("Wi-Fi/USB adaptörlerini yenile", (_, _) =>
            {
                RefreshNetworkCandidates();
                ShowNewPairingOffer();
            }),
            Label("QR'da yayınlanacak IPv4 adresi:"),
            _host,
            ActionButton("Yeni QR oluştur", (_, _) => ShowNewPairingOffer()),
            _pairingQr,
            _pairingText,
            Label("USB için telefonda USB tethering'i açın. QR üç dakika ve tek eşleştirme için geçerlidir."));
        Grid.SetColumn(pairing, 0);
        root.Children.Add(pairing);

        var previewBorder = new Border
        {
            Background = Brush.Parse("#05070A"),
            CornerRadius = new CornerRadius(10),
            Margin = new Thickness(10, 0),
            Child = _preview,
        };
        Grid.SetColumn(previewBorder, 1);
        root.Children.Add(previewBorder);

        var switchCamera = ActionButton("Kamera değiştir", async (_, _) => await SendControlAsync("switch_camera"));
        var rotate = ActionButton("90° saat yönünde çevir", async (_, _) =>
        {
            _rotationDegrees = (_rotationDegrees + 90) % 360;
            await ReconfigureVideoAsync();
        });
        var resetRotation = ActionButton("Döndürmeyi sıfırla", async (_, _) =>
        {
            _rotationDegrees = 0;
            await ReconfigureVideoAsync();
        });
        _mirrorButton.Click += async (_, _) =>
        {
            _mirrorHorizontal = !_mirrorHorizontal;
            _mirrorButton.Content = _mirrorHorizontal ? "Aynayı kapat" : "Yatay ayna";
            await ReconfigureVideoAsync();
        };
        _torchButton.Click += async (_, _) =>
        {
            _torchEnabled = !_torchEnabled;
            _torchButton.Content = _torchEnabled ? "Flaşı kapat" : "Flaşı aç";
            await SendControlAsync("set_torch", torch: _torchEnabled);
        };
        _microphoneButton.Click += async (_, _) =>
        {
            _microphoneEnabled = !_microphoneEnabled;
            _microphoneButton.Content = _microphoneEnabled ? "Mikrofonu kapat" : "Mikrofonu aç";
            await SendControlAsync("set_microphone", microphone: _microphoneEnabled);
        };
        var controls = Section(
            Header("YAYIN KONTROLLERİ"),
            switchCamera,
            rotate,
            resetRotation,
            _mirrorButton,
            _torchButton,
            _microphoneButton,
            ActionButton("Keyframe iste", async (_, _) => await SendControlAsync("request_keyframe")),
            ActionButton("Yayını durdur", async (_, _) => await SendControlAsync("stop")),
            Header("AKIŞ"),
            _videoText,
            _telemetryText,
            Header("OBS SOURCE"),
            Label($"Video: {ObsIntegration.MediaSourceUrl}"),
            Label($"Ses: {ObsIntegration.AudioSourceUrl}"),
            _audioText,
            Label("OBS eklentisinde tek bir PhoneCam Pro kaynağı ekleyin."));
        var controlsScroll = new ScrollViewer
        {
            Content = controls,
            VerticalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Auto,
        };
        Grid.SetColumn(controlsScroll, 2);
        root.Children.Add(controlsScroll);

        var footer = new Grid
        {
            Background = Brush.Parse("#121821"),
            Margin = new Thickness(0, 10, 0, 0),
            ColumnDefinitions = new ColumnDefinitions("*,Auto"),
            Children = { _statusText, _frameText },
        };
        _statusText.Margin = new Thickness(12, 0);
        _statusText.VerticalAlignment = VerticalAlignment.Center;
        _frameText.Margin = new Thickness(12, 0);
        _frameText.VerticalAlignment = VerticalAlignment.Center;
        Grid.SetColumn(_frameText, 1);
        Grid.SetRow(footer, 1);
        Grid.SetColumnSpan(footer, 3);
        root.Children.Add(footer);
        return root;
    }

    private async Task StartReceiverAsync()
    {
        try
        {
            var identity = new DesktopIdentityStore().LoadOrCreate();
            _server = new PhoneCamServer(identity, PairedDeviceStoreFactory.Create(), new PairingOfferManager());
            _server.PairingCompleted += _ => OnUi(() => _statusText.Text = "Android uygulamasından yayını başlatın.");
            _server.SessionStarted += session => OnUi(() => HandleSessionStarted(session));
            _server.SessionEnded += session => OnUi(() => HandleSessionEnded(session));
            _server.ServerError += error => OnUi(() => _statusText.Text = $"Alıcı hatası: {error.Message}");
            await _server.StartAsync(45820, _lifetime.Token);
            ShowNewPairingOffer();
            _statusText.Text = "Alıcı hazır; QR kodunu Android uygulamasıyla tarayın.";
        }
        catch (Exception exception)
        {
            _statusText.Text = $"Başlatılamadı: {exception.Message}";
        }
    }

    /// <summary>Multiple phones can connect at once; exactly one is "active" and feeds the preview/OBS relay/controls.</summary>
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
        session.RemoteError += error => { if (session == _activeSession) OnUi(() => _statusText.Text = error.Message); };

        RefreshSessionSelector();
        if (_activeSession is null) SetActiveSession(session);
        UpdatePhoneSummary();
        _statusText.Text = "Güvenli telefon bağlantısı kuruldu.";
    }

    private void HandleSessionEnded(ConnectedPhoneSession session)
    {
        _sessions.Remove(session);
        RefreshSessionSelector();
        UpdatePhoneSummary();
        if (session != _activeSession) return;
        SetActiveSession(_sessions.FirstOrDefault());
        _statusText.Text = _activeSession is null
            ? "Telefonun yeniden bağlanması bekleniyor."
            : $"{session.PhoneName} bağlantısı kesildi; {_activeSession.PhoneName} gösteriliyor.";
    }

    private void UpdatePhoneSummary()
    {
        _connectionText.Text = _sessions.Count switch
        {
            0 => "Telefon bekleniyor",
            1 => _sessions[0].PhoneName,
            _ => $"{_sessions.Count} telefon bağlı",
        };
    }

    private void RefreshSessionSelector()
    {
        _refreshingSessions = true;
        try
        {
            _sessionSelector.ItemsSource = null;
            _sessionSelector.ItemsSource = _sessions;
            _sessionSelector.SelectedItem = _activeSession is not null && _sessions.Contains(_activeSession) ? _activeSession : null;
        }
        finally
        {
            _refreshingSessions = false;
        }
    }

    private void SetActiveSession(ConnectedPhoneSession? session)
    {
        _activeSession = session;
        if (!_refreshingSessions) _sessionSelector.SelectedItem = session;
        _lastVideoConfig = null;
    }

    private void SessionSelectorChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (_refreshingSessions) return;
        if (_sessionSelector.SelectedItem is ConnectedPhoneSession session && session != _activeSession) SetActiveSession(session);
    }

    private void ShowNewPairingOffer()
    {
        if (_server is null) return;
        try
        {
            var offer = _server.CreatePairingOffer(_host.Text?.Trim() ?? string.Empty);
            using var generator = new QRCodeGenerator();
            using var data = generator.CreateQrCode(offer.ToUri(), QRCodeGenerator.ECCLevel.Q);
            using var qr = new PngByteQRCode(data);
            using var stream = new MemoryStream(qr.GetGraphic(8));
            var bitmap = new Bitmap(stream);
            _qrBitmap?.Dispose();
            _qrBitmap = bitmap;
            _pairingQr.Source = bitmap;
            _pairingText.Text = $"Sunucu: {offer.Host}:{offer.Port}\nSüre sonu: {offer.ExpiresAt.ToLocalTime():HH:mm:ss}";
        }
        catch (Exception exception)
        {
            _statusText.Text = exception.Message;
        }
    }

    private void RefreshNetworkCandidates()
    {
        _networkCandidates.SelectionChanged -= NetworkCandidateChanged;
        var previousAddress = (_networkCandidates.SelectedItem as PairingNetworkCandidate)?.Address;
        var candidates = PairingNetworkInterfaces.EnumerateIpv4();
        _networkCandidates.ItemsSource = candidates;
        _networkCandidates.SelectedItem = candidates.FirstOrDefault(candidate => candidate.Address == previousAddress)
            ?? candidates.FirstOrDefault();
        if (_networkCandidates.SelectedItem is PairingNetworkCandidate selected)
            _host.Text = selected.Address;
        _networkCandidates.SelectionChanged += NetworkCandidateChanged;
    }

    private void NetworkCandidateChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (_networkCandidates.SelectedItem is not PairingNetworkCandidate selected) return;
        _host.Text = selected.Address;
        if (_server is not null) ShowNewPairingOffer();
    }

    private async Task ConfigureVideoAsync(VideoConfig config)
    {
        _lastVideoConfig = config;
        Interlocked.Exchange(ref _latestFrame, null)?.Dispose();
        if (_videoPipeline is not null) await _videoPipeline.DisposeAsync();
        try
        {
            _videoPipeline = new FfmpegVideoPipeline(config, new VideoTransform(_rotationDegrees, _mirrorHorizontal));
            _videoPipeline.FrameDecoded += QueueLatestFrame;
            _videoPipeline.PipelineError += error => OnUi(() => _statusText.Text = $"Video hatası: {error.Message}");
            _videoPipeline.RecoveryRequested += reason => _ = RequestRecoveryAsync(reason);
            _previewBitmap?.Dispose();
            _previewBitmap = new WriteableBitmap(
                new PixelSize(_videoPipeline.OutputWidth, _videoPipeline.OutputHeight),
                new Vector(96, 96),
                PixelFormat.Bgra8888,
                AlphaFormat.Opaque);
            _preview.Source = _previewBitmap;
            _videoText.Text = $"{config.Width}×{config.Height} · {config.Fps} FPS\nH.264 · {config.BitrateKbps:N0} kbps · {_rotationDegrees}° · ayna {(_mirrorHorizontal ? "açık" : "kapalı")}";
            _statusText.Text = "H.264 akışı alınıyor; OBS localhost çıkışı aktif.";
        }
        catch (Exception exception)
        {
            _statusText.Text = $"Decoder başlatılamadı: {exception.Message}";
        }
    }

    private async Task ConfigureAudioAsync(AudioConfig config)
    {
        if (_audioPipeline is not null) await _audioPipeline.DisposeAsync();
        try
        {
            _audioPipeline = new FfmpegAudioPipeline(config);
            _microphoneEnabled = true;
            _microphoneButton.IsEnabled = true;
            _microphoneButton.Content = "Mikrofonu kapat";
            _audioText.Text = $"Telefon mikrofonu · {config.SampleRate / 1_000} kHz mono · OBS Opus aktif";
        }
        catch (Exception exception)
        {
            _audioText.Text = $"Ses başlatılamadı: {exception.Message}";
        }
    }

    private void QueueLatestFrame(DecodedVideoFrame frame)
    {
        var superseded = Interlocked.Exchange(ref _latestFrame, frame);
        if (superseded is null) return;
        Interlocked.Increment(ref _coalescedFrames);
        superseded.Dispose();
    }

    private void PresentLatestFrame()
    {
        var frame = Interlocked.Exchange(ref _latestFrame, null);
        if (frame is not null)
        {
            try
            {
                if (_previewBitmap is not null &&
                    frame.Width == _previewBitmap.PixelSize.Width &&
                    frame.Height == _previewBitmap.PixelSize.Height)
                {
                    using var target = _previewBitmap.Lock();
                    var sourceStride = checked(frame.Width * 4);
                    for (var row = 0; row < frame.Height; row++)
                    {
                        Marshal.Copy(
                            frame.Bgra,
                            row * sourceStride,
                            IntPtr.Add(target.Address, row * target.RowBytes),
                            sourceStride);
                    }
                    Interlocked.Increment(ref _presentedFrames);
                }
            }
            finally
            {
                frame.Dispose();
            }
        }

        if (++_statsTicks < 60) return;
        _statsTicks = 0;
        var metrics = _videoPipeline?.Metrics;
        if (metrics is null) return;
        var presented = Interlocked.Read(ref _presentedFrames);
        var coalesced = Interlocked.Read(ref _coalescedFrames);
        _frameText.Text =
            $"decode {metrics.DecodedFrames - _previousDecodedFrames} · ekran {presented - _previousPresentedFrames} · UI birleştirilen {coalesced - _previousCoalescedFrames} · decoder kaybı {metrics.DecoderQueueDrops}";
        _previousDecodedFrames = metrics.DecodedFrames;
        _previousPresentedFrames = presented;
        _previousCoalescedFrames = coalesced;
        if (_audioPipeline?.Metrics is { } audio)
            _audioText.Text = $"Mikrofon seviye %{audio.PeakPercent} · alınan {audio.ReceivedFrames:N0} · kuyruk kaybı {audio.QueueDrops:N0}";
    }

    private void ShowTelemetry(DeviceTelemetry telemetry)
    {
        var battery = telemetry.BatteryPercent is null ? "bilinmiyor" : $"%{telemetry.BatteryPercent}";
        var headroom = telemetry.ThermalHeadroom?.ToString("0.00") ?? "yok";
        _telemetryText.Text =
            $"Batarya {battery}{(telemetry.Charging ? " · şarj" : string.Empty)}\n" +
            $"Termal {telemetry.ThermalStatus} · headroom {headroom}\n" +
            $"Encode {telemetry.EncodedFrames:N0} · düşen {telemetry.DroppedFrames:N0}";
    }

    private async Task ReconfigureVideoAsync()
    {
        if (_lastVideoConfig is null)
        {
            _statusText.Text = "Önce video akışını başlatın.";
            return;
        }
        await ConfigureVideoAsync(_lastVideoConfig);
        await SendControlAsync("request_keyframe");
    }

    private async Task RequestRecoveryAsync(string reason)
    {
        OnUi(() => _statusText.Text = reason);
        await SendControlAsync("request_keyframe");
    }

    private async Task SendControlAsync(string type, bool? torch = null, bool? microphone = null)
    {
        try
        {
            if (_activeSession is null) throw new InvalidOperationException("Aktif telefon yok.");
            await _activeSession.SendControlAsync(
                new ControlMessage(PhoneCamProtocol.Version, type, TorchEnabled: torch, MicrophoneEnabled: microphone),
                _lifetime.Token);
        }
        catch (Exception exception)
        {
            _statusText.Text = exception.Message;
        }
    }

    private static Border Section(params Control[] children)
    {
        var panel = new StackPanel { Spacing = 9 };
        foreach (var child in children) panel.Children.Add(child);
        return new Border
        {
            Background = Brush.Parse("#161D27"),
            CornerRadius = new CornerRadius(10),
            Padding = new Thickness(16),
            Child = panel,
        };
    }

    private static TextBlock Header(string text) => new()
    {
        Text = text,
        FontWeight = FontWeight.SemiBold,
        Foreground = Brush.Parse("#8FA4BC"),
        Margin = new Thickness(0, 8, 0, 2),
    };

    private static TextBlock Label(string text) => new()
    {
        Text = text,
        TextWrapping = TextWrapping.Wrap,
        Foreground = Brush.Parse("#D9E3ED"),
    };

    private static Button ActionButton(string text, EventHandler<Avalonia.Interactivity.RoutedEventArgs>? handler = null)
    {
        var button = new Button { Content = text, HorizontalContentAlignment = HorizontalAlignment.Center };
        if (handler is not null) button.Click += handler;
        return button;
    }

    private void OnUi(Action action) => Dispatcher.UIThread.Post(action);
    private void OnUiAsync(Func<Task> action) => Dispatcher.UIThread.Post(async () => await action());

    protected override void OnClosing(WindowClosingEventArgs e)
    {
        _lifetime.Cancel();
        base.OnClosing(e);
    }

    protected override async void OnClosed(EventArgs e)
    {
        _previewTimer.Stop();
        Interlocked.Exchange(ref _latestFrame, null)?.Dispose();
        _previewBitmap?.Dispose();
        _qrBitmap?.Dispose();
        if (_videoPipeline is not null) await _videoPipeline.DisposeAsync();
        if (_audioPipeline is not null) await _audioPipeline.DisposeAsync();
        if (_server is not null) await _server.DisposeAsync();
        _lifetime.Dispose();
        base.OnClosed(e);
    }
}
