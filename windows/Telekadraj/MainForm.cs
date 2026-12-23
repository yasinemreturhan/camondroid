using System.Runtime.InteropServices;
using System.Text.Json;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;
using QRCoder;

namespace Telekadraj;

public sealed class MainForm : Form
{
    public const int Cameras = 4;
    const int SlotBytes = 1920 * 1088 * 4, Slots = 3, AudioBytes = 64 * 1024;

    sealed unsafe class Camera
    {
        public required FrameHub Hub;
        public required CoreWebView2SharedBuffer Buffer;
        public string? PhoneId;
        public string? Session;
        public byte* Memory;
    }

    readonly WebView2 _web = new() { Dock = DockStyle.Fill, DefaultBackgroundColor = Color.FromArgb(16, 17, 20) };
    readonly Camera?[] _cameras = new Camera?[Cameras + 1];
    readonly System.Windows.Forms.Timer _beat = new() { Interval = 500 };
    readonly CancellationTokenSource _stop = new();
    readonly string _data;
    readonly int _port;
    Store _store = null!;
    Server _server = null!;
    UsbMic? _mic;
    static readonly uint ShowMessage = RegisterWindowMessage("Telekadraj.Show");

    public MainForm(string data, int port)
    {
        (_data, _port) = (data, port);
        Text = "Telekadraj";
        BackColor = Color.FromArgb(16, 17, 20);
        ClientSize = new Size(LogicalToDeviceUnits(1080), LogicalToDeviceUnits(700));
        MinimumSize = new Size(LogicalToDeviceUnits(760), LogicalToDeviceUnits(560));
        StartPosition = FormStartPosition.CenterScreen;
        Icon = new Icon(Path.Combine(AppContext.BaseDirectory, "telekadraj.ico"));
        Controls.Add(_web);
        var dark = 1;
        DwmSetWindowAttribute(Handle, 20, ref dark, 4);
        _beat.Tick += (_, _) => { foreach (var c in _cameras) if (c?.Session is not null) c.Hub.Beat(); };
        _beat.Start();
        Load += async (_, _) => await Run();
        FormClosing += (_, _) =>
        {
            _stop.Cancel();
            _mic?.Dispose();
            foreach (var c in _cameras) c?.Hub.Dispose();
        };
    }

    async Task Run()
    {
        try
        {
            _store = new Store(_data);
            _server = new Server(_store, _port);
            _server.Offer += (id, phone, sdp) => BeginInvoke(() => OnOffer(id, phone, sdp));

            // Keep decoding at full speed while minimised or covered by OBS, and use real LAN addresses.
            var env = await CoreWebView2Environment.CreateAsync(null, Path.Combine(_data, "WebView2"), new CoreWebView2EnvironmentOptions(
                "--disable-features=WebRtcHideLocalIpsWithMdns,CalculateNativeWinOcclusion --disable-background-timer-throttling " +
                "--disable-renderer-backgrounding --disable-backgrounding-occluded-windows --autoplay-policy=no-user-gesture-required " +
                Environment.GetEnvironmentVariable("TELEKADRAJ_BROWSER_ARGS")));
            await _web.EnsureCoreWebView2Async(env);
            env.ProcessInfosChanged += (_, _) => Prioritise(env);
            Prioritise(env);
            var core = _web.CoreWebView2;
            core.Settings.AreDefaultContextMenusEnabled = false;
            core.Settings.AreDevToolsEnabled = false;
            core.Settings.IsStatusBarEnabled = false;
            core.Settings.IsZoomControlEnabled = false;
            core.Settings.AreBrowserAcceleratorKeysEnabled = false;
            core.SetVirtualHostNameToFolderMapping("telekadraj.app", Path.Combine(AppContext.BaseDirectory, "ui"), CoreWebView2HostResourceAccessKind.DenyCors);
            core.NavigationStarting += (_, e) => e.Cancel = !e.Uri.StartsWith("https://telekadraj.app/");
            core.NewWindowRequested += (_, e) => e.Handled = true;
            core.WebMessageReceived += (_, e) => OnMessage(e.WebMessageAsJson);
            core.ProcessFailed += (_, e) =>
            {
                if (e.ProcessFailedKind is CoreWebView2ProcessFailedKind.RenderProcessExited or CoreWebView2ProcessFailedKind.RenderProcessUnresponsive) core.Reload();
            };
            await _server.Start();
            _ = Net.AnswerDiscovery(_port, _store.Fingerprint, _stop.Token);
            StartMic();
            core.Navigate("https://telekadraj.app/index.html");
        }
        catch (WebView2RuntimeNotFoundException)
        {
            Fail("Microsoft Edge WebView2 bulunamadı. Telekadraj kurulumunu yeniden çalıştırın.\n\nMicrosoft Edge WebView2 is missing. Run Telekadraj setup again.");
        }
        catch (IOException e)
        {
            Fail($"{_port} numaralı bağlantı noktası kullanılamıyor.\nPort {_port} is not available.\n\n{e.Message}");
        }
    }

    // Video must not stutter while OBS, a game or a virus scan keeps the CPU busy.
    static void Prioritise(CoreWebView2Environment env)
    {
        foreach (var id in env.GetProcessInfos().Select(p => p.ProcessId).Append(Environment.ProcessId))
            try
            {
                using var p = System.Diagnostics.Process.GetProcessById(id);
                p.PriorityClass = System.Diagnostics.ProcessPriorityClass.AboveNormal;
            }
            catch (Exception e) when (e is ArgumentException or InvalidOperationException or System.ComponentModel.Win32Exception) { }
    }

    void Fail(string text)
    {
        MessageBox.Show(this, text, "Telekadraj", MessageBoxButtons.OK, MessageBoxIcon.Error);
        Close();
    }

    unsafe void OnOffer(string id, Phone phone, string sdp)
    {
        var slot = Array.FindIndex(_cameras, 1, c => c?.PhoneId == phone.Id && c.Session is not null);
        bool Free(int i) => _cameras[i]?.Session is null;
        if (slot < 1 && phone.Camera is >= 1 and <= Cameras && Free(phone.Camera)) slot = phone.Camera;
        if (slot < 1) slot = Enumerable.Range(1, Cameras).FirstOrDefault(Free);
        if (slot < 1) { _server.Answer(id, null); return; }

        if (_cameras[slot] is not { } cam)
        {
            var buffer = _web.CoreWebView2.Environment.CreateSharedBuffer(SlotBytes * Slots + AudioBytes);
            _cameras[slot] = cam = new Camera { Hub = new FrameHub(slot), Buffer = buffer, Memory = (byte*)buffer.Buffer };
            ShareBuffer(slot);
        }
        cam.Hub.SetDelay(0, 0);
        cam.PhoneId = phone.Id;
        cam.Session = id;
        if (phone.Camera != slot) _store.Update(() => phone.Camera = slot);
        Post(new { t = "offer", id, slot, sdp, phone = phone.Id, name = phone.Name, rotation = phone.Rotation, mirror = phone.Mirror, locked = phone.Locked });
    }

    void ShareBuffer(int slot) => _web.CoreWebView2.PostSharedBufferToScript(_cameras[slot]!.Buffer,
        CoreWebView2SharedBufferAccess.ReadWrite, JsonSerializer.Serialize(new { slot, slotBytes = SlotBytes, slots = Slots }));

    unsafe void OnMessage(string json)
    {
        using var doc = JsonDocument.Parse(json);
        var m = doc.RootElement;
        int Int(string n) => m.GetProperty(n).GetInt32();
        string? Str(string n) => m.GetProperty(n).GetString();
        Camera? Cam() => Int("slot") is >= 1 and <= Cameras and var s ? _cameras[s] : null;

        switch (Str("t"))
        {
            case "frame":
                if (Cam() is { } c && Int("i") is >= 0 and < Slots and var i)
                {
                    int w = Int("w"), h = Int("h");
                    if (w > 0 && h > 0 && (long)w * h * 4 <= SlotBytes &&
                        c.Hub.Write(c.Memory + (long)i * SlotBytes, Str("f")!, w, h, Int("r"), m.GetProperty("m").GetBoolean(), m.GetProperty("hd").GetBoolean(), m.GetProperty("full").GetBoolean()) &&
                        !c.Hub.Live) c.Hub.Live = true;
                    Post(new { t = "free", slot = Int("slot"), i });
                }
                break;
            case "audio":
                if (Cam() is { } a && Int("o") is >= 0 and var o && Int("n") is > 0 and var n && o + n * 4 <= AudioBytes)
                {
                    var sound = new ReadOnlySpan<float>(a.Memory + (long)Slots * SlotBytes + o, n);
                    a.Hub.WriteAudio(sound);
                    _mic?.Write(Int("slot"), sound);
                }
                break;
            case "delay":
                if (Cam() is { } d) d.Hub.SetDelay(Math.Clamp(Int("video"), 1, 1000), Math.Clamp(Int("lag"), -500, 500));
                break;
            case "ready":
                for (var k = 1; k <= Cameras; k++)
                    if (_cameras[k] is { } old) { old.Session = null; old.Hub.Live = false; ShareBuffer(k); }
                SendPairing(null);
                TellMic();
                break;
            case "pairing": SendPairing(Str("ip")); break;
            case "answer": _server.Answer(Str("id")!, Str("sdp")); break;
            case "closed":
                if (Cam() is { } g && g.Session == Str("id")) { g.Session = null; g.Hub.Live = false; }
                break;
            case "view":
                if (_store.Find(Str("phone")!) is { } p)
                    _store.Update(() =>
                    {
                        p.Rotation = Int("rotation"); p.Mirror = m.GetProperty("mirror").GetBoolean();
                        p.Locked = m.TryGetProperty("locked", out var l) && l.ValueKind == JsonValueKind.Number ? l.GetInt32() : null;
                    });
                break;
            case "installMic": _ = InstallMic(); break;
            case "forget": _store.Forget(Str("phone")!); break;
        }
    }

    // Plugs the virtual microphone in, so that Meet, Zoom or Discord can pick it at any time.
    void StartMic()
    {
        if (_mic is not null || !UsbMic.DriverInstalled) return;
        try
        {
            var mic = new UsbMic();
            mic.Changed += () => { if (!_stop.IsCancellationRequested) BeginInvoke(() => TellMic()); };
            mic.Start();
            _mic = mic;
        }
        catch (Exception e) when (e is System.Net.Sockets.SocketException or System.ComponentModel.Win32Exception) { }
    }

    void TellMic(string? state = null) => Post(new { t = "mic", state = state ?? (_mic is null ? "none" : _mic.Connected ? "ready" : "waiting") });

    async Task InstallMic()
    {
        TellMic("busy");
        try
        {
            var installed = await MicDriver.Install();
            StartMic();
            TellMic(installed ? null : "none");
        }
        catch (Exception e) when (e is HttpRequestException or IOException or InvalidDataException or OperationCanceledException or UnauthorizedAccessException or System.ComponentModel.Win32Exception)
        {
            TellMic("failed");
            Open(MicDriver.HomePage);
        }
    }

    static void Open(string address)
    {
        try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(address) { UseShellExecute = true })?.Dispose(); }
        catch (System.ComponentModel.Win32Exception) { }
    }

    void SendPairing(string? ip)
    {
        var all = Net.Addresses();
        var chosen = all.Find(a => a.Ip.ToString() == ip) ?? all.FirstOrDefault();
        if (chosen is null) { Post(new { t = "pairing", qr = (string?)null }); return; }
        var url = $"https://{chosen.Ip}:{_port}/#k={_store.PairingKey}&f={_store.Fingerprint}&a={string.Join(',', all.Select(a => a.Ip))}";
        using var data = QRCodeGenerator.GenerateQrCode(url, QRCodeGenerator.ECCLevel.L);
        Post(new
        {
            t = "pairing",
            qr = "data:image/png;base64," + Convert.ToBase64String(new PngByteQRCode(data).GetGraphic(8)),
            url,
            ip = chosen.Ip.ToString(),
            addresses = all.Select(a => new { ip = a.Ip.ToString(), label = a.Label }),
        });
    }

    void Post(object message)
    {
        if (!IsDisposed) _web.CoreWebView2?.PostWebMessageAsJson(JsonSerializer.Serialize(message));
    }

    protected override void WndProc(ref Message m)
    {
        if (m.Msg == ShowMessage)
        {
            if (WindowState == FormWindowState.Minimized) WindowState = FormWindowState.Normal;
            Activate();
        }
        base.WndProc(ref m);
    }

    public static void ShowRunning() => PostMessage(0xffff, ShowMessage, 0, 0);

    [DllImport("user32", CharSet = CharSet.Unicode)] static extern uint RegisterWindowMessage(string name);
    [DllImport("user32")] static extern bool PostMessage(nint wnd, uint msg, nint w, nint l);
    [DllImport("dwmapi")] static extern int DwmSetWindowAttribute(nint wnd, int attribute, ref int value, int size);
}
