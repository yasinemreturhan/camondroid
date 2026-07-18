using System.Net.NetworkInformation;
using PhoneCam.Security;

namespace PhoneCam.Tests;

public sealed class SecurityTests
{
    [Theory]
    [InlineData(NetworkInterfaceType.Ethernet, "USB Ethernet", "Remote NDIS Adapter", PairingLinkKind.Usb)]
    [InlineData(NetworkInterfaceType.Wireless80211, "Wi-Fi", "Intel Wireless", PairingLinkKind.Wifi)]
    [InlineData(NetworkInterfaceType.Ethernet, "vEthernet (WSL)", "Hyper-V Adapter", PairingLinkKind.Virtual)]
    [InlineData(NetworkInterfaceType.Ethernet, "Ethernet", "Intel I225", PairingLinkKind.Ethernet)]
    public void PairingInterfaceClassificationIsExplicit(
        NetworkInterfaceType type,
        string name,
        string description,
        PairingLinkKind expected)
    {
        Assert.Equal(expected, PairingNetworkInterfaces.Classify(type, name, description));
    }

    [Fact]
    public void DefaultDesktopDataDirectoryIsRooted()
    {
        Assert.True(Path.IsPathRooted(PhoneCamDataPaths.DefaultDirectory()));
    }

    [Fact]
    public void PairingOfferCanOnlyBeConsumedOnce()
    {
        var manager = new PairingOfferManager();
        var offer = manager.Create("192.168.1.10", 45820, new string('a', 64));

        Assert.True(manager.TryConsume(offer.Nonce, offer.OneTimeSecret));
        Assert.False(manager.TryConsume(offer.Nonce, offer.OneTimeSecret));
    }

    [Fact]
    public void InvalidSecretDoesNotConsumeOffer()
    {
        var manager = new PairingOfferManager();
        var offer = manager.Create("192.168.1.10", 45820, new string('a', 64));

        Assert.False(manager.TryConsume(offer.Nonce, offer.OneTimeSecret + "x"));
        Assert.True(manager.TryConsume(offer.Nonce, offer.OneTimeSecret));
    }

    [Theory]
    [InlineData(-1, 1)]
    [InlineData(0, 1)]
    [InlineData(1, 2)]
    [InlineData(2, 5)]
    [InlineData(3, 10)]
    [InlineData(4, 30)]
    [InlineData(99, 30)]
    public void BackoffIsBounded(int attempt, int expectedSeconds) =>
        Assert.Equal(TimeSpan.FromSeconds(expectedSeconds), PhoneCam.Core.ReconnectBackoff.ForAttempt(attempt));

    [Fact]
    public void UnixPairedDeviceStoreRoundTripsOnlyTokenHash()
    {
        if (OperatingSystem.IsWindows()) return;
        var directory = Path.Combine(Path.GetTempPath(), $"phonecam-store-{Guid.NewGuid():N}");
        try
        {
            var store = new UnixFilePairedDeviceStore(directory);
            var device = new PairedDevice("phone-1", "Test Phone", new string('a', 64), DateTimeOffset.UtcNow);

            store.Save(device);

            File.SetUnixFileMode(
                Path.Combine(directory, "paired-devices.json"),
                UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.GroupRead | UnixFileMode.OtherRead);
            store = new UnixFilePairedDeviceStore(directory);

            Assert.Equal(device, store.Find("phone-1"));
            var mode = File.GetUnixFileMode(Path.Combine(directory, "paired-devices.json"));
            Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite, mode);
        }
        finally
        {
            if (Directory.Exists(directory)) Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public void UnixDesktopIdentityPersistsCertificateFingerprint()
    {
        if (OperatingSystem.IsWindows()) return;
        var directory = Path.Combine(Path.GetTempPath(), $"phonecam-identity-{Guid.NewGuid():N}");
        try
        {
            using var firstCertificate = new DesktopIdentityStore(directory).LoadOrCreate().Certificate;
            var firstFingerprint = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(firstCertificate.RawData));
            using var secondCertificate = new DesktopIdentityStore(directory).LoadOrCreate().Certificate;

            Assert.True(firstCertificate.HasPrivateKey);
            Assert.True(secondCertificate.HasPrivateKey);
            Assert.Equal(firstFingerprint, Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(secondCertificate.RawData)));
        }
        finally
        {
            if (Directory.Exists(directory)) Directory.Delete(directory, recursive: true);
        }
    }
}
