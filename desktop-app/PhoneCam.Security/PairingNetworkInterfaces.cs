using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;

namespace PhoneCam.Security;

public enum PairingLinkKind
{
    Usb,
    Wifi,
    Ethernet,
    Virtual,
    Other,
}

public sealed record PairingNetworkCandidate(
    string InterfaceId,
    string InterfaceName,
    string Address,
    PairingLinkKind LinkKind,
    bool HasGateway)
{
    public string DisplayName => $"{LinkKindLabel(LinkKind)} · {InterfaceName} · {Address}";

    private static string LinkKindLabel(PairingLinkKind kind) => kind switch
    {
        PairingLinkKind.Usb => "USB (tahmini)",
        PairingLinkKind.Wifi => "Wi-Fi",
        PairingLinkKind.Ethernet => "Ethernet",
        PairingLinkKind.Virtual => "Sanal/VPN",
        _ => "Diğer",
    };
}

/// <summary>Lists user-selectable IPv4 endpoints, including likely USB-tethering adapters.</summary>
public static class PairingNetworkInterfaces
{
    private static readonly string[] UsbMarkers =
    [
        "rndis", "remote ndis", "usb", "ncm", "android", "iphone", "apple mobile", "enx",
    ];

    private static readonly string[] VirtualMarkers =
    [
        "virtual", "vethernet", "hyper-v", "wsl", "docker", "tailscale", "wireguard", "vpn",
        "tap", "tun", "loopback", "virtualbox", "vmware",
    ];

    public static IReadOnlyList<PairingNetworkCandidate> EnumerateIpv4()
    {
        var candidates = new List<(PairingNetworkCandidate Candidate, int Score)>();
        foreach (var network in NetworkInterface.GetAllNetworkInterfaces())
        {
            if (network.OperationalStatus != OperationalStatus.Up ||
                network.NetworkInterfaceType == NetworkInterfaceType.Loopback)
            {
                continue;
            }

            try
            {
                var properties = network.GetIPProperties();
                var hasGateway = properties.GatewayAddresses.Any(gateway =>
                    gateway.Address.AddressFamily == AddressFamily.InterNetwork &&
                    !gateway.Address.Equals(IPAddress.Any));
                var kind = Classify(network.NetworkInterfaceType, network.Name, network.Description);
                foreach (var unicast in properties.UnicastAddresses)
                {
                    var address = unicast.Address;
                    if (address.AddressFamily != AddressFamily.InterNetwork || IPAddress.IsLoopback(address))
                        continue;
                    var candidate = new PairingNetworkCandidate(
                        network.Id,
                        string.IsNullOrWhiteSpace(network.Name) ? network.Description : network.Name,
                        address.ToString(),
                        kind,
                        hasGateway);
                    candidates.Add((candidate, Score(candidate, address)));
                }
            }
            catch (NetworkInformationException)
            {
                // The interface disappeared while the operating system snapshot was being read.
            }
        }

        return candidates
            .OrderByDescending(item => item.Score)
            .ThenBy(item => item.Candidate.InterfaceName, StringComparer.OrdinalIgnoreCase)
            .Select(item => item.Candidate)
            .DistinctBy(candidate => candidate.Address)
            .ToArray();
    }

    public static PairingLinkKind Classify(NetworkInterfaceType type, string name, string description)
    {
        var identity = $"{name} {description}".ToLowerInvariant();
        if (VirtualMarkers.Any(identity.Contains)) return PairingLinkKind.Virtual;
        if (UsbMarkers.Any(identity.Contains)) return PairingLinkKind.Usb;
        if (type == NetworkInterfaceType.Wireless80211) return PairingLinkKind.Wifi;
        if (type is NetworkInterfaceType.Ethernet or NetworkInterfaceType.GigabitEthernet or
            NetworkInterfaceType.FastEthernetFx or NetworkInterfaceType.FastEthernetT)
        {
            return PairingLinkKind.Ethernet;
        }
        if (type is NetworkInterfaceType.Ppp or NetworkInterfaceType.Tunnel)
            return PairingLinkKind.Virtual;
        return PairingLinkKind.Other;
    }

    public static bool IsPrivate(IPAddress address)
    {
        var bytes = address.GetAddressBytes();
        return bytes.Length == 4 &&
               (bytes[0] == 10 || bytes[0] == 192 && bytes[1] == 168 ||
                bytes[0] == 172 && bytes[1] is >= 16 and <= 31);
    }

    private static int Score(PairingNetworkCandidate candidate, IPAddress address)
    {
        var score = candidate.LinkKind switch
        {
            PairingLinkKind.Usb => 500,
            PairingLinkKind.Wifi => 400,
            PairingLinkKind.Ethernet => 300,
            PairingLinkKind.Other => 200,
            _ => 0,
        };
        if (IsPrivate(address)) score += 50;
        if (candidate.HasGateway) score += 20;
        return score;
    }
}
