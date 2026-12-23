using System.Buffers.Binary;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Text;

namespace Telekadraj;

/// <summary>
/// A microphone that every Windows app can see. This class plays the part of a USB microphone and hands it to
/// the open source usbip-win2 driver, which plugs it into Windows over a local socket (USB/IP protocol 1.1.1).
/// Windows then uses its own USB audio driver. The microphone exists only while Telekadraj runs.
/// </summary>
public sealed class UsbMic : IDisposable
{
    public const string Name = "Telekadraj";
    const string BusId = "1-1";
    const int Rate = 48000, PerMs = Rate / 1000;

    public static string Tool => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "USBip", "usbip.exe");
    public static bool DriverInstalled => File.Exists(Tool);

    readonly TcpListener _listener = new(IPAddress.Loopback, 0);
    readonly CancellationTokenSource _stop = new();
    readonly SoundQueue[] _phones = [.. Enumerable.Range(0, MaxPhones).Select(_ => new SoundQueue())];
    const int MaxPhones = 4;

    /// <summary>True while Windows has the microphone plugged in.</summary>
    public bool Connected { get; private set; }
    public event Action? Changed;

    /// <summary>Adds sound from phone 1-4: mono, 48 kHz.</summary>
    public void Write(int phone, ReadOnlySpan<float> sound) => _phones[phone - 1].Write(sound);

    public void Start()
    {
        _listener.Start();
        _ = Accept();
        Attach();
    }

    void Attach()
    {
        var port = ((IPEndPoint)_listener.LocalEndpoint).Port;
        using var p = Process.Start(new ProcessStartInfo(Tool, ["-t", port.ToString(), "attach", "-r", "127.0.0.1", "-b", BusId, "--once"]) { CreateNoWindow = true, UseShellExecute = false });
    }

    public void Dispose()
    {
        _stop.Cancel();
        _listener.Stop();
    }

    async Task Accept()
    {
        try
        {
            while (true)
            {
                var client = await _listener.AcceptTcpClientAsync(_stop.Token);
                client.NoDelay = true;
                new Thread(() => Serve(client)) { IsBackground = true, Name = "USB microphone" }.Start();
            }
        }
        catch (Exception e) when (e is OperationCanceledException or SocketException or ObjectDisposedException) { }
    }

    void Serve(TcpClient client)
    {
        using var _ = client;
        using var end = _stop.Token.Register(client.Close);
        try
        {
            var s = client.GetStream();
            Span<byte> head = stackalloc byte[8];
            s.ReadExactly(head);
            var code = BinaryPrimitives.ReadUInt16BigEndian(head[2..]);
            if (code == 0x8005) { s.Write([1, 0x11, 0, 5, 0, 0, 0, 0, 0, 0, 0, 1, .. Device(), 1, 1, 0, 0, 1, 2, 0, 0]); return; }
            if (code != 0x8003) return;
            Span<byte> bus = stackalloc byte[32];
            s.ReadExactly(bus);
            if (Encoding.ASCII.GetString(bus).TrimEnd('\0') != BusId) { s.Write([1, 0x11, 0, 3, 0, 0, 0, 1]); return; }
            s.Write([1, 0x11, 0, 3, 0, 0, 0, 0, .. Device()]);
            Set(true);
            using var session = new Session(s, _phones);
            session.Run();
        }
        catch (Exception e) when (e is IOException or ObjectDisposedException or SocketException) { }
        finally { if (Connected) Set(false); }
    }

    void Set(bool connected)
    {
        Connected = connected;
        Changed?.Invoke();
        // Windows lets go of the microphone on sleep or when another program detaches it.
        if (!connected) _ = Task.Delay(2000, _stop.Token).ContinueWith(_ => Attach(), TaskContinuationOptions.OnlyOnRanToCompletion);
    }

    // ---- descriptors --------------------------------------------------------------------------

    // pid.codes test identity.
    const ushort Vendor = 0x1209, Product = 0x0001;

    static readonly byte[] DeviceDescriptor = [18, 1, 0x10, 1, 0, 0, 0, 64, Vendor & 255, Vendor >> 8, Product & 255, Product >> 8, 0, 1, 1, 2, 3, 1];

    static readonly byte[] Configuration =
    [
        9, 2, 100, 0, 2, 1, 0, 0x80, 50,
        9, 4, 0, 0, 0, 1, 1, 0, 0,                      // audio control
        9, 0x24, 1, 0, 1, 30, 0, 1, 1,
        12, 0x24, 2, 1, 1, 2, 0, 1, 0, 0, 0, 0,         // microphone, one channel
        9, 0x24, 3, 2, 1, 1, 0, 1, 0,                   // to USB
        9, 4, 1, 0, 0, 1, 2, 0, 0,                      // streaming, off
        9, 4, 1, 1, 1, 1, 2, 0, 0,                      // streaming, on
        7, 0x24, 1, 2, 1, 1, 0,
        11, 0x24, 2, 1, 1, 2, 16, 1, Rate & 255, Rate >> 8 & 255, Rate >> 16,
        9, 5, 0x81, 5, PerMs * 2 + 2, 0, 1, 0, 0,       // isochronous, one packet per millisecond
        7, 0x25, 1, 0, 0, 0, 0,
    ];

    static byte[] Device()
    {
        var d = new byte[312];
        Encoding.ASCII.GetBytes("/telekadraj/" + BusId, d);
        Encoding.ASCII.GetBytes(BusId, d.AsSpan(256));
        var t = d.AsSpan(288);
        BinaryPrimitives.WriteUInt32BigEndian(t, 1);        // bus
        BinaryPrimitives.WriteUInt32BigEndian(t[4..], 1);   // device
        BinaryPrimitives.WriteUInt32BigEndian(t[8..], 2);   // full speed
        BinaryPrimitives.WriteUInt16BigEndian(t[12..], Vendor);
        BinaryPrimitives.WriteUInt16BigEndian(t[14..], Product);
        BinaryPrimitives.WriteUInt16BigEndian(t[16..], 0x100);
        t[21] = 1;                                          // configuration in use
        t[22] = 1;                                          // configurations
        t[23] = 2;                                          // interfaces
        return d;
    }

    static byte[]? Answer(ReadOnlySpan<byte> setup, ref byte alternate)
    {
        int type = setup[0], request = setup[1], value = setup[2] | setup[3] << 8, index = setup[4];
        switch (type, request)
        {
            case (0x80, 6):
                return (value >> 8) switch
                {
                    1 => DeviceDescriptor,
                    2 => Configuration,
                    3 => (value & 255) switch { 0 => [4, 3, 9, 4], 1 or 2 => Text(Name), 3 => Text("1"), _ => null },
                    _ => null,
                };
            case (0x80 or 0x81 or 0x82, 0): return [0, 0];
            case (0x80, 8): return [1];
            case (0x81, 10): return [index == 1 ? alternate : (byte)0];
            case (0x01, 11): if (index == 1) alternate = (byte)value; return [];
            case (0x00, 9) or (0x00 or 0x01 or 0x02, 1 or 3): return [];
            default: return null;
        }
    }

    static byte[] Text(string s) => [(byte)(2 + s.Length * 2), 3, .. Encoding.Unicode.GetBytes(s)];

    // ---- one plugged-in microphone --------------------------------------------------------------

    sealed class Session(NetworkStream stream, SoundQueue[] phones) : IDisposable
    {
        sealed class Request { public uint Id; public int Length, Packets; public byte[] Iso = []; public bool Cancelled; }

        const int Submit = 1, Unlink = 2, Stall = -32, Reset = -104;
        readonly BlockingCollection<Request> _sound = [];
        readonly HashSet<Request> _waiting = [];
        byte _alternate;

        public void Run()
        {
            new Thread(Play) { IsBackground = true, Name = "USB microphone sound", Priority = ThreadPriority.Highest }.Start();
            var h = new byte[48];
            while (true)
            {
                stream.ReadExactly(h);
                int U(int at) => BinaryPrimitives.ReadInt32BigEndian(h.AsSpan(at));
                var id = (uint)U(4);
                if (U(0) == Unlink)
                {
                    Request? found;
                    lock (_waiting)
                    {
                        found = _waiting.FirstOrDefault(r => r.Id == (uint)U(20));
                        if (found is not null) { found.Cancelled = true; _waiting.Remove(found); }
                    }
                    Reply(4, id, found is null ? 0 : Reset, 0, 0, 0, [], []);
                    continue;
                }
                if (U(0) != Submit) return;
                bool toPc = U(12) == 1;
                int endpoint = U(16), length = U(24), packets = U(32) is > 0 and <= 1024 and var n ? n : 0;
                if (length is < 0 or > 1 << 20) return;
                if (!toPc && length > 0) stream.ReadExactly(new byte[length]);
                var iso = new byte[packets * 16];
                stream.ReadExactly(iso);

                if (endpoint == 0)
                {
                    var data = Answer(h.AsSpan(40, 8), ref _alternate);
                    if (data is null) { Reply(3, id, Stall, 0, 0, 0, [], []); continue; }
                    if (data.Length > length) data = data[..length];
                    Reply(3, id, 0, toPc ? data.Length : length, 0, 0, toPc ? data : [], []);
                }
                else if (endpoint == 1 && toPc && packets > 0)
                {
                    var r = new Request { Id = id, Length = length, Packets = packets, Iso = iso };
                    lock (_waiting) _waiting.Add(r);
                    _sound.Add(r);
                }
                else Reply(3, id, Stall, 0, 0, 0, [], []);
            }
        }

        // A real microphone delivers one packet per millisecond, so each request is answered when its time has passed.
        void Play()
        {
            timeBeginPeriod(1);
            try
            {
                var clock = Stopwatch.StartNew();
                double next = 0;
                var mix = new float[PerMs];
                foreach (var r in _sound.GetConsumingEnumerable())
                {
                    var now = clock.Elapsed.TotalMilliseconds;
                    if (now > next + 100) next = now;
                    var start = (int)next;
                    next += r.Packets;
                    while (next - clock.Elapsed.TotalMilliseconds is > 0 and var left) Thread.Sleep(Math.Max(1, (int)left));
                    if (r.Cancelled) continue;

                    var data = new byte[r.Packets * PerMs * 2];
                    var used = 0;
                    for (var i = 0; i < r.Packets; i++)
                    {
                        var iso = r.Iso.AsSpan(i * 16);
                        var size = Math.Min(PerMs * 2, BinaryPrimitives.ReadInt32BigEndian(iso[4..]));
                        Array.Clear(mix);
                        foreach (var p in phones) p.MixInto(mix);
                        var to = MemoryMarshal.Cast<byte, short>(data.AsSpan(used, size));
                        for (var k = 0; k < to.Length; k++) to[k] = (short)(Math.Clamp(mix[k], -1f, 1f) * 32767);
                        used += size;
                        BinaryPrimitives.WriteInt32BigEndian(iso[8..], size);
                        BinaryPrimitives.WriteInt32BigEndian(iso[12..], 0);
                    }
                    lock (_waiting) if (!_waiting.Remove(r)) continue;
                    Reply(3, r.Id, 0, used, start, r.Packets, data.AsSpan(0, used), r.Iso);
                }
            }
            catch (Exception e) when (e is IOException or ObjectDisposedException) { }
            finally { timeEndPeriod(1); }
        }

        void Reply(int command, uint id, int status, int length, int frame, int packets, ReadOnlySpan<byte> data, ReadOnlySpan<byte> iso)
        {
            var m = new byte[48 + data.Length + iso.Length];
            void Put(int at, int v) => BinaryPrimitives.WriteInt32BigEndian(m.AsSpan(at), v);
            Put(0, command); Put(4, (int)id); Put(20, status); Put(24, length); Put(28, frame); Put(32, packets);
            data.CopyTo(m.AsSpan(48));
            iso.CopyTo(m.AsSpan(48 + data.Length));
            lock (_sound) stream.Write(m);
        }

        public void Dispose() => _sound.CompleteAdding();

        [DllImport("winmm")] static extern uint timeBeginPeriod(uint ms);
        [DllImport("winmm")] static extern uint timeEndPeriod(uint ms);
    }

    /// <summary>
    /// Holds a phone's sound until Windows asks for it. The phone and the PC count 48000 samples per second slightly
    /// differently, so playback runs up to 0.3 % faster or slower to keep the queue at its target instead of skipping.
    /// </summary>
    sealed class SoundQueue
    {
        const int Target = Rate * 40 / 1000, Limit = Rate * 200 / 1000;
        readonly float[] _ring = new float[Rate];
        long _in;
        double _out, _level = Target;
        bool _playing;

        public void Write(ReadOnlySpan<float> sound)
        {
            lock (_ring)
            {
                foreach (var v in sound) _ring[_in++ % _ring.Length] = v;
                if (_in - _out > Limit) _out = _in - Target;
            }
        }

        public void MixInto(float[] to)
        {
            lock (_ring)
            {
                var ready = _in - _out;
                if (!_playing)
                {
                    if (ready < Target) return;
                    _playing = true;
                    _level = ready;
                }
                _level += (ready - _level) * .002;
                var step = 1 + Math.Clamp((_level - Target) / Target * .01, -.003, .003);
                for (var i = 0; i < to.Length; i++)
                {
                    var at = (long)_out;
                    if (at + 1 >= _in) { _playing = false; _out = _in; return; }
                    var part = (float)(_out - at);
                    to[i] += _ring[at % _ring.Length] * (1 - part) + _ring[(at + 1) % _ring.Length] * part;
                    _out += step;
                }
            }
        }
    }
}
