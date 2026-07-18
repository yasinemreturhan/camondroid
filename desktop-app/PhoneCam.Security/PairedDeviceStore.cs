using System.Security.Cryptography;
using System.Runtime.Versioning;
using System.Text;
using System.Text.Json;

namespace PhoneCam.Security;

public sealed record PairedDevice(string PhoneId, string PhoneName, string TokenSha256, DateTimeOffset PairedAt);

public interface IPairedDeviceStore
{
    PairedDevice? Find(string phoneId);
    void Save(PairedDevice device);
    void Remove(string phoneId);
    IReadOnlyList<PairedDevice> List();
}

/// <summary>Stores only token hashes; the file is additionally protected with Windows DPAPI.</summary>
[SupportedOSPlatform("windows")]
public sealed class DpapiPairedDeviceStore : IPairedDeviceStore
{
    private static readonly byte[] Entropy = Encoding.UTF8.GetBytes("PhoneCam.Pro/paired-devices/v1");
    private readonly string _path;
    private readonly object _gate = new();

    public DpapiPairedDeviceStore(string? dataDirectory = null)
    {
        var directory = dataDirectory ?? PhoneCamDataPaths.DefaultDirectory();
        Directory.CreateDirectory(directory);
        _path = Path.Combine(directory, "paired-devices.bin");
    }

    public PairedDevice? Find(string phoneId)
    {
        lock (_gate) return Read().GetValueOrDefault(phoneId);
    }

    public void Save(PairedDevice device)
    {
        lock (_gate)
        {
            var devices = Read();
            devices[device.PhoneId] = device;
            Write(devices);
        }
    }

    public void Remove(string phoneId)
    {
        lock (_gate)
        {
            var devices = Read();
            if (devices.Remove(phoneId)) Write(devices);
        }
    }

    public IReadOnlyList<PairedDevice> List()
    {
        lock (_gate) return Read().Values.OrderBy(device => device.PhoneName).ToArray();
    }

    private Dictionary<string, PairedDevice> Read()
    {
        if (!File.Exists(_path)) return new(StringComparer.Ordinal);
        var protectedBytes = File.ReadAllBytes(_path);
        var json = ProtectedData.Unprotect(protectedBytes, Entropy, DataProtectionScope.CurrentUser);
        return JsonSerializer.Deserialize<Dictionary<string, PairedDevice>>(json)
            ?? new Dictionary<string, PairedDevice>(StringComparer.Ordinal);
    }

    private void Write(Dictionary<string, PairedDevice> devices)
    {
        var json = JsonSerializer.SerializeToUtf8Bytes(devices);
        var protectedBytes = ProtectedData.Protect(json, Entropy, DataProtectionScope.CurrentUser);
        var temporary = _path + ".tmp";
        File.WriteAllBytes(temporary, protectedBytes);
        File.Move(temporary, _path, overwrite: true);
    }
}

/// <summary>Stores token hashes in a current-user-only file on Unix-like desktop systems.</summary>
public sealed class UnixFilePairedDeviceStore : IPairedDeviceStore
{
    private readonly string _path;
    private readonly object _gate = new();

    public UnixFilePairedDeviceStore(string? dataDirectory = null)
    {
        var directory = dataDirectory ?? PhoneCamDataPaths.DefaultDirectory();
        Directory.CreateDirectory(directory);
        if (!OperatingSystem.IsWindows())
            File.SetUnixFileMode(directory, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        _path = Path.Combine(directory, "paired-devices.json");
        if (File.Exists(_path) && !OperatingSystem.IsWindows())
            File.SetUnixFileMode(_path, UnixFileMode.UserRead | UnixFileMode.UserWrite);
    }

    public PairedDevice? Find(string phoneId)
    {
        lock (_gate) return Read().GetValueOrDefault(phoneId);
    }

    public void Save(PairedDevice device)
    {
        lock (_gate)
        {
            var devices = Read();
            devices[device.PhoneId] = device;
            Write(devices);
        }
    }

    public void Remove(string phoneId)
    {
        lock (_gate)
        {
            var devices = Read();
            if (devices.Remove(phoneId)) Write(devices);
        }
    }

    public IReadOnlyList<PairedDevice> List()
    {
        lock (_gate) return Read().Values.OrderBy(device => device.PhoneName).ToArray();
    }

    private Dictionary<string, PairedDevice> Read()
    {
        if (!File.Exists(_path)) return new(StringComparer.Ordinal);
        return JsonSerializer.Deserialize<Dictionary<string, PairedDevice>>(File.ReadAllBytes(_path))
            ?? new Dictionary<string, PairedDevice>(StringComparer.Ordinal);
    }

    private void Write(Dictionary<string, PairedDevice> devices)
    {
        var temporary = _path + ".tmp";
        File.WriteAllBytes(temporary, JsonSerializer.SerializeToUtf8Bytes(devices));
        if (!OperatingSystem.IsWindows())
            File.SetUnixFileMode(temporary, UnixFileMode.UserRead | UnixFileMode.UserWrite);
        File.Move(temporary, _path, overwrite: true);
    }
}

public static class PairedDeviceStoreFactory
{
    public static IPairedDeviceStore Create(string? dataDirectory = null) => OperatingSystem.IsWindows()
        ? new DpapiPairedDeviceStore(dataDirectory)
        : new UnixFilePairedDeviceStore(dataDirectory);
}

public sealed class InMemoryPairedDeviceStore : IPairedDeviceStore
{
    private readonly Dictionary<string, PairedDevice> _devices = new(StringComparer.Ordinal);
    public PairedDevice? Find(string phoneId) => _devices.GetValueOrDefault(phoneId);
    public void Save(PairedDevice device) => _devices[device.PhoneId] = device;
    public void Remove(string phoneId) => _devices.Remove(phoneId);
    public IReadOnlyList<PairedDevice> List() => _devices.Values.ToArray();
}
