using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;

namespace Telekadraj;

public sealed record NetAddress(IPAddress Ip, string Label);

public static class Net
{
    static readonly string[] Virtual = ["virtual", "vethernet", "hyper-v", "vmware", "virtualbox", "wsl", "tailscale", "wireguard", "vpn", "tap-", "loopback", "docker"];

    /// <summary>Addresses a phone could reach, most likely first.</summary>
    public static List<NetAddress> Addresses() =>
        NetworkInterface.GetAllNetworkInterfaces()
            .Where(n => n.OperationalStatus == OperationalStatus.Up && n.NetworkInterfaceType is not (NetworkInterfaceType.Loopback or NetworkInterfaceType.Tunnel))
            .SelectMany(n =>
            {
                var p = n.GetIPProperties();
                var text = $"{n.Name} {n.Description}".ToLowerInvariant();
                var score = (Virtual.Any(text.Contains) ? 10 : 0)
                    + (p.GatewayAddresses.Any(g => g.Address.AddressFamily == AddressFamily.InterNetwork) ? 0 : 2);
                return p.UnicastAddresses
                    .Where(a => a.Address.AddressFamily == AddressFamily.InterNetwork && !a.Address.ToString().StartsWith("169.254."))
                    .Select(a => (score, address: new NetAddress(a.Address, n.Name)));
            })
            .OrderBy(x => x.score).Select(x => x.address).ToList();

    /// <summary>Lets a paired phone find this PC again after its IP address changed.</summary>
    public static async Task AnswerDiscovery(int port, string fingerprint, CancellationToken stop)
    {
        try
        {
            using var udp = new UdpClient(new IPEndPoint(IPAddress.Any, port));
            var reply = System.Text.Encoding.ASCII.GetBytes("TELEKADRAJ! " + fingerprint);
            while (!stop.IsCancellationRequested)
            {
                try
                {
                    var m = await udp.ReceiveAsync(stop);
                    if (m.Buffer.AsSpan().SequenceEqual("TELEKADRAJ?"u8)) await udp.SendAsync(reply, m.RemoteEndPoint, stop);
                }
                catch (SocketException) { }
            }
        }
        catch (Exception e) when (e is SocketException or OperationCanceledException) { }
    }
}
