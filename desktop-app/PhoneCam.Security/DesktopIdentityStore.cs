using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;

namespace PhoneCam.Security;

public sealed record DesktopIdentity(string ComputerId, string ComputerName, X509Certificate2 Certificate)
{
    public string CertificateSha256 => Convert.ToHexString(SHA256.HashData(Certificate.RawData)).ToLowerInvariant();
}

/// <summary>Creates the desktop TLS identity and persists its private key in a platform-appropriate user store.</summary>
public sealed class DesktopIdentityStore
{
    private const string Subject = "CN=PhoneCam Pro Local Receiver";
    private readonly string _dataDirectory;

    public DesktopIdentityStore(string? dataDirectory = null)
    {
        _dataDirectory = dataDirectory ?? PhoneCamDataPaths.DefaultDirectory();
    }

    public DesktopIdentity LoadOrCreate()
    {
        Directory.CreateDirectory(_dataDirectory);
        SecureUnixPath(_dataDirectory, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        var idPath = Path.Combine(_dataDirectory, "computer-id");
        var computerId = File.Exists(idPath) ? File.ReadAllText(idPath).Trim() : Guid.NewGuid().ToString("N");
        if (!File.Exists(idPath))
        {
            File.WriteAllText(idPath, computerId);
        }
        SecureUnixPath(idPath, UnixFileMode.UserRead | UnixFileMode.UserWrite);

        var certificate = OperatingSystem.IsWindows()
            ? LoadOrCreateWindowsCertificate()
            : LoadOrCreateFileCertificate();
        return new DesktopIdentity(computerId, Environment.MachineName, certificate);
    }

    private X509Certificate2 LoadOrCreateWindowsCertificate()
    {
        using var store = new X509Store(StoreName.My, StoreLocation.CurrentUser);
        store.Open(OpenFlags.ReadWrite);
        var existing = store.Certificates
            .Find(X509FindType.FindBySubjectDistinguishedName, Subject, validOnly: false)
            .OfType<X509Certificate2>()
            .Where(certificate => certificate.HasPrivateKey && certificate.NotAfter > DateTimeOffset.UtcNow.AddDays(30))
            .OrderByDescending(certificate => certificate.NotAfter)
            .FirstOrDefault();
        if (existing is not null)
            return existing;

        using var generated = GenerateCertificate();
        var persisted = new X509Certificate2(
            generated.Export(X509ContentType.Pfx),
            (string?)null,
            X509KeyStorageFlags.PersistKeySet | X509KeyStorageFlags.UserKeySet);
        store.Add(persisted);
        return persisted;
    }

    private X509Certificate2 LoadOrCreateFileCertificate()
    {
        var certificatePath = Path.Combine(_dataDirectory, "receiver-identity.pfx");
        if (File.Exists(certificatePath))
        {
            SecureUnixPath(certificatePath, UnixFileMode.UserRead | UnixFileMode.UserWrite);
            var existing = new X509Certificate2(
                File.ReadAllBytes(certificatePath),
                (string?)null,
                X509KeyStorageFlags.EphemeralKeySet);
            if (existing.HasPrivateKey && existing.NotAfter > DateTimeOffset.UtcNow.AddDays(30)) return existing;
            existing.Dispose();
        }

        using var generated = GenerateCertificate();
        var temporary = certificatePath + ".tmp";
        File.WriteAllBytes(temporary, generated.Export(X509ContentType.Pfx));
        SecureUnixPath(temporary, UnixFileMode.UserRead | UnixFileMode.UserWrite);
        File.Move(temporary, certificatePath, overwrite: true);
        return new X509Certificate2(
            File.ReadAllBytes(certificatePath),
            (string?)null,
            X509KeyStorageFlags.EphemeralKeySet);
    }

    private static X509Certificate2 GenerateCertificate()
    {
        using var rsa = RSA.Create(3072);
        var request = new CertificateRequest(Subject, rsa, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        request.CertificateExtensions.Add(new X509BasicConstraintsExtension(false, false, 0, true));
        request.CertificateExtensions.Add(new X509KeyUsageExtension(X509KeyUsageFlags.DigitalSignature, true));
        request.CertificateExtensions.Add(new X509SubjectKeyIdentifierExtension(request.PublicKey, false));
        return request.CreateSelfSigned(DateTimeOffset.UtcNow.AddMinutes(-5), DateTimeOffset.UtcNow.AddYears(3));
    }

    private static void SecureUnixPath(string path, UnixFileMode mode)
    {
        if (!OperatingSystem.IsWindows()) File.SetUnixFileMode(path, mode);
    }
}
