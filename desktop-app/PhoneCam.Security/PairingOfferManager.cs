using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using PhoneCam.Core;

namespace PhoneCam.Security;

/// <summary>Issues short-lived, single-use pairing credentials embedded in the desktop QR code.</summary>
public sealed class PairingOfferManager
{
    private readonly object _gate = new();
    private PairingOffer? _active;

    public PairingOffer Create(string host, int port, string certificateSha256, TimeSpan? lifetime = null)
    {
        var offer = new PairingOffer(
            host,
            port,
            certificateSha256,
            RandomToken(18),
            RandomToken(32),
            DateTimeOffset.UtcNow.Add(lifetime ?? TimeSpan.FromMinutes(3)));
        lock (_gate) _active = offer;
        return offer;
    }

    public bool TryConsume(string nonce, string secret)
    {
        lock (_gate)
        {
            var offer = _active;
            if (offer is null || offer.ExpiresAt <= DateTimeOffset.UtcNow) return false;
            var nonceMatches = FixedEquals(offer.Nonce, nonce);
            var secretMatches = FixedEquals(offer.OneTimeSecret, secret);
            if (!nonceMatches || !secretMatches) return false;
            _active = null;
            return true;
        }
    }

    public static string FindLocalIpv4()
    {
        var addresses = NetworkInterface.GetAllNetworkInterfaces()
            .Where(network => network.OperationalStatus == OperationalStatus.Up &&
                              network.NetworkInterfaceType is not NetworkInterfaceType.Loopback)
            .SelectMany(network => network.GetIPProperties().UnicastAddresses)
            .Select(address => address.Address)
            .Where(address => address.AddressFamily == AddressFamily.InterNetwork && !IPAddress.IsLoopback(address))
            .ToArray();
        return addresses.FirstOrDefault(IsPrivate)?.ToString()
            ?? addresses.FirstOrDefault()?.ToString()
            ?? "127.0.0.1";
    }

    public static string RandomToken(int bytes) => Base64Url(RandomNumberGenerator.GetBytes(bytes));
    public static string Sha256(string value) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(value))).ToLowerInvariant();

    private static bool FixedEquals(string expected, string actual) => CryptographicOperations.FixedTimeEquals(
        Encoding.UTF8.GetBytes(expected), Encoding.UTF8.GetBytes(actual));

    private static string Base64Url(byte[] bytes) => Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    private static bool IsPrivate(IPAddress address)
    {
        var bytes = address.GetAddressBytes();
        return bytes[0] == 10 || bytes[0] == 192 && bytes[1] == 168 || bytes[0] == 172 && bytes[1] is >= 16 and <= 31;
    }
}
