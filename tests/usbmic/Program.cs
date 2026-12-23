// Plugs the virtual microphone in, sends it a tone the way a phone does and records it like Meet would.
// Needs the usbip-win2 driver; .github/workflows/microphone.yml runs it on a clean Windows machine.
using System.Diagnostics;
using NAudio.CoreAudioApi;
using Telekadraj;

// --app: only record; Telekadraj.exe is running with a phone that sends the tone.
var app = args.Contains("--app");
using var mic = new UsbMic();
var plugged = Stopwatch.StartNew();
if (!app) mic.Start();

MMDevice? device = null;
while (device is null && plugged.Elapsed.TotalSeconds < 40)
{
    Thread.Sleep(250);
    device = new MMDeviceEnumerator().EnumerateAudioEndPoints(DataFlow.Capture, DeviceState.Active).FirstOrDefault(d => d.FriendlyName.Contains(UsbMic.Name));
}
if (device is null) { Console.WriteLine($"FAIL no microphone in Windows (connected: {mic.Connected})"); return 1; }
Console.WriteLine($"ok   Windows shows \"{device.FriendlyName}\" after {plugged.Elapsed.TotalSeconds:0.0} s, {device.AudioClient.MixFormat}");

// The phone's clock runs 0.05 % fast and its 10 ms blocks arrive up to 25 ms late.
var stop = false;
var phone = new Thread(() =>
{
    var clock = Stopwatch.StartNew();
    var random = new Random(1);
    var block = new float[480];
    for (long n = 0; !stop;)
    {
        var due = (n + 480) / 48.024;
        var late = random.NextDouble() < .1 ? random.Next(25) : 0;
        while (!stop && clock.Elapsed.TotalMilliseconds < due + late) Thread.Sleep(1);
        for (var i = 0; i < 480; i++, n++) block[i] = .5f * MathF.Sin((float)(2 * Math.PI * (n % 48) / 48));
        mic.Write(1, block);
    }
}) { Priority = ThreadPriority.Highest };
if (!app) phone.Start();

var sound = new List<float>();
using (var capture = new WasapiCapture(device))
{
    var f = capture.WaveFormat;
    Console.WriteLine("     recording as " + f);
    capture.DataAvailable += (_, e) =>
    {
        for (var i = 0; i + f.BlockAlign <= e.BytesRecorded; i += f.BlockAlign)
            sound.Add(f.BitsPerSample == 32 ? BitConverter.ToSingle(e.Buffer, i) : BitConverter.ToInt16(e.Buffer, i) / 32768f);
    };
    capture.StartRecording();
    Thread.Sleep(app ? 20000 : 30000);
    capture.StopRecording();
    Thread.Sleep(500);
    stop = true;
    if (!app) phone.Join();

    // Phase and strength of the tone in every 10 ms; a cut or a skip shows up as a jump.
    int n = f.SampleRate / 100, cuts = 0, last = -99;
    double before = double.NaN, level = app ? sound.Skip(sound.Count / 2).Max() : .5;
    var first = sound.FindIndex(v => Math.Abs(v) > .2f) / n + 20;
    for (var b = first; b < sound.Count / n; b++)
    {
        double x = 0, y = 0;
        for (var i = 0; i < n; i++) { var p = 2 * Math.PI * i * 1000 / f.SampleRate; x += sound[b * n + i] * Math.Cos(p); y += sound[b * n + i] * Math.Sin(p); }
        double strength = Math.Sqrt(x * x + y * y) / n * 2, phase = Math.Atan2(y, x), jump = double.IsNaN(before) ? 0 : Math.Abs(Math.IEEERemainder(phase - before, 2 * Math.PI));
        if ((strength < level * .8 || strength > level * 1.2 || jump > .4) && b - last > 5) { cuts++; last = b; Console.WriteLine($"     cut at {b / 100.0:0.00} s, strength {strength:0.00}, jump {jump:0.00}"); }
        before = phase;
    }
    var seconds = sound.Count / (double)f.SampleRate;
    var ok = cuts == 0 && seconds > (app ? 18 : 28) && first >= 20;
    Console.WriteLine($"{(ok ? "ok  " : "FAIL")} {seconds:0.0} s recorded, {cuts} cuts");
    if (!ok) return 1;
}
if (app) return 0;
mic.Dispose();
Thread.Sleep(5000);
var gone = !new MMDeviceEnumerator().EnumerateAudioEndPoints(DataFlow.Capture, DeviceState.Active).Any(d => d.FriendlyName.Contains(UsbMic.Name));
Console.WriteLine($"{(gone ? "ok  " : "FAIL")} microphone disappears with the app");
return gone ? 0 : 1;
