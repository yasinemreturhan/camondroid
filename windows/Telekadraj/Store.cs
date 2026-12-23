using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Text.Json;

namespace Telekadraj;

public sealed class Phone
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public string TokenHash { get; set; } = "";
    public int Camera { get; set; }
    public int Rotation { get; set; }
    public bool Mirror { get; set; }
    /// <summary>Fixed angle while automatic rotation is off.</summary>
    public int? Locked { get; set; }
}

/// <summary>Paired phones and the TLS identity, kept per Windows user.</summary>
public sealed class Store
{
    readonly string _dir, _phones, _identity;
    readonly object _lock = new();
    readonly List<Phone> _list = [];

    public X509Certificate2 Certificate { get; }
    public string Fingerprint { get; }
    public string PairingKey { get; } = NewSecret();

    public Store(string dir)
    {
        _dir = dir;
        _phones = Path.Combine(dir, "phones.json");
        _identity = Path.Combine(dir, "identity.bin");
        Directory.CreateDirectory(dir);
        try { _list = JsonSerializer.Deserialize<List<Phone>>(File.ReadAllText(_phones)) ?? []; } catch { }
        using var key = LoadKey();
        // Phones pin the key, not the certificate, so the certificate can be renewed on every start.
        Fingerprint = Url64(SHA256.HashData(key.ExportSubjectPublicKeyInfo()));
        Certificate = Issue(key);
    }

    ECDsa LoadKey()
    {
        var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        try
        {
            key.ImportPkcs8PrivateKey(ProtectedData.Unprotect(File.ReadAllBytes(_identity), null, DataProtectionScope.CurrentUser), out _);
        }
        catch (Exception e) when (e is IOException or CryptographicException)
        {
            File.WriteAllBytes(_identity, ProtectedData.Protect(key.ExportPkcs8PrivateKey(), null, DataProtectionScope.CurrentUser));
        }
        return key;
    }

    static X509Certificate2 Issue(ECDsa key)
    {
        var req = new CertificateRequest("CN=Telekadraj", key, HashAlgorithmName.SHA256);
        var san = new SubjectAlternativeNameBuilder();
        san.AddDnsName("telekadraj.local");
        foreach (var a in Net.Addresses()) san.AddIpAddress(a.Ip);
        req.CertificateExtensions.Add(san.Build());
        req.CertificateExtensions.Add(new X509EnhancedKeyUsageExtension([new Oid("1.3.6.1.5.5.7.3.1")], false));
        using var cert = req.CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-2), DateTimeOffset.UtcNow.AddDays(390));
        return X509CertificateLoader.LoadPkcs12(cert.Export(X509ContentType.Pfx), null, X509KeyStorageFlags.UserKeySet);
    }

    public (Phone phone, string token)? Pair(string key, string id, string name)
    {
        if (!Same(key, PairingKey)) return null;
        var token = NewSecret();
        lock (_lock)
        {
            var phone = _list.Find(p => p.Id == id);
            if (phone is null) _list.Add(phone = new Phone { Id = id });
            phone.Name = name;
            phone.TokenHash = Hash(token);
            Save();
            return (phone, token);
        }
    }

    public Phone? Authenticate(string id, string token)
    {
        lock (_lock) return _list.Find(p => p.Id == id && Same(p.TokenHash, Hash(token)));
    }

    public void Update(Action change) { lock (_lock) { change(); Save(); } }
    public Phone? Find(string id) { lock (_lock) return _list.Find(p => p.Id == id); }
    public void Forget(string id) => Update(() => _list.RemoveAll(p => p.Id == id));

    void Save()
    {
        var tmp = _phones + ".tmp";
        File.WriteAllText(tmp, JsonSerializer.Serialize(_list));
        File.Move(tmp, _phones, true);
    }

    static string NewSecret() => Url64(RandomNumberGenerator.GetBytes(24));
    static string Hash(string s) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(s)));
    static bool Same(string a, string b) => CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(a), Encoding.UTF8.GetBytes(b));
    static string Url64(byte[] b) => Convert.ToBase64String(b).TrimEnd('=').Replace('+', '-').Replace('/', '_');
}
