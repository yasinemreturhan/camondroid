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
        var directory = dataDirectory ?? Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "PhoneCam Pro");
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

public sealed class InMemoryPairedDeviceStore : IPairedDeviceStore
{
    private readonly Dictionary<string, PairedDevice> _devices = new(StringComparer.Ordinal);
    public PairedDevice? Find(string phoneId) => _devices.GetValueOrDefault(phoneId);
    public void Save(PairedDevice device) => _devices[device.PhoneId] = device;
    public void Remove(string phoneId) => _devices.Remove(phoneId);
    public IReadOnlyList<PairedDevice> List() => _devices.Values.ToArray();
}
