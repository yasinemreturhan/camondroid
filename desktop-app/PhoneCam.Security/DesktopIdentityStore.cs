using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;

namespace PhoneCam.Security;

public sealed record DesktopIdentity(string ComputerId, string ComputerName, X509Certificate2 Certificate)
{
    public string CertificateSha256 => Convert.ToHexString(SHA256.HashData(Certificate.RawData)).ToLowerInvariant();
}

/// <summary>Creates the desktop TLS identity and keeps its private key in the current-user certificate store.</summary>
public sealed class DesktopIdentityStore
{
    private const string Subject = "CN=PhoneCam Pro Local Receiver";
    private readonly string _dataDirectory;

    public DesktopIdentityStore(string? dataDirectory = null)
    {
        _dataDirectory = dataDirectory ?? Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "PhoneCam Pro");
    }

    public DesktopIdentity LoadOrCreate()
    {
        Directory.CreateDirectory(_dataDirectory);
        var idPath = Path.Combine(_dataDirectory, "computer-id");
        var computerId = File.Exists(idPath) ? File.ReadAllText(idPath).Trim() : Guid.NewGuid().ToString("N");
        if (!File.Exists(idPath)) File.WriteAllText(idPath, computerId);

        using var store = new X509Store(StoreName.My, StoreLocation.CurrentUser);
        store.Open(OpenFlags.ReadWrite);
        var existing = store.Certificates
            .Find(X509FindType.FindBySubjectDistinguishedName, Subject, validOnly: false)
            .OfType<X509Certificate2>()
            .Where(certificate => certificate.HasPrivateKey && certificate.NotAfter > DateTimeOffset.UtcNow.AddDays(30))
            .OrderByDescending(certificate => certificate.NotAfter)
            .FirstOrDefault();
        if (existing is not null)
            return new DesktopIdentity(computerId, Environment.MachineName, existing);

        using var rsa = RSA.Create(3072);
        var request = new CertificateRequest(Subject, rsa, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        request.CertificateExtensions.Add(new X509BasicConstraintsExtension(false, false, 0, true));
        request.CertificateExtensions.Add(new X509KeyUsageExtension(X509KeyUsageFlags.DigitalSignature, true));
        request.CertificateExtensions.Add(new X509SubjectKeyIdentifierExtension(request.PublicKey, false));
        using var generated = request.CreateSelfSigned(DateTimeOffset.UtcNow.AddMinutes(-5), DateTimeOffset.UtcNow.AddYears(3));
        var persisted = new X509Certificate2(
            generated.Export(X509ContentType.Pfx),
            (string?)null,
            X509KeyStorageFlags.PersistKeySet | X509KeyStorageFlags.UserKeySet);
        store.Add(persisted);
        return new DesktopIdentity(computerId, Environment.MachineName, persisted);
    }
}
