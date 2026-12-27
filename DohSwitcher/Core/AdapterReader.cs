using System.Net.NetworkInformation;
using System.Net.Sockets;
using Microsoft.Win32;

namespace DohSwitcher.Core;

public sealed record AdapterInfo(Guid Id, string Name, string Description, bool IsUp, bool HasGateway, bool HasInternetIPv6, DnsStatus Status);

/// <summary>ネットワークアダプターと、そのDNS設定を読み取る。管理者権限は不要。</summary>
public sealed class AdapterReader(IInterfaceDnsApi api)
{
    private const string RegisteredDohKey = @"SYSTEM\CurrentControlSet\Services\Dnscache\Parameters\DohWellKnownServers";

    public IReadOnlyList<AdapterInfo> ReadAll()
    {
        var registered = ReadRegisteredDoh();
        return [.. NetworkInterface.GetAllNetworkInterfaces()
            .Where(IsUserFacing)
            .Select(n => TryRead(n, registered))
            .OfType<AdapterInfo>()
            .OrderByDescending(a => a.IsUp && a.HasGateway)
            .ThenByDescending(a => a.IsUp)
            .ThenBy(a => a.Name, StringComparer.CurrentCulture)];
    }

    // Wi-Fi Direct など、Windowsが内部で使うアダプターは表示しない
    private static bool IsUserFacing(NetworkInterface n) =>
        n.NetworkInterfaceType is not (NetworkInterfaceType.Loopback or NetworkInterfaceType.Tunnel) &&
        !n.Description.Contains("Wi-Fi Direct Virtual Adapter", StringComparison.OrdinalIgnoreCase) &&
        !n.Description.Contains("Kernel Debug Network Adapter", StringComparison.OrdinalIgnoreCase);

    private AdapterInfo? TryRead(NetworkInterface n, IReadOnlyDictionary<string, ServerSetting> registered)
    {
        try
        {
            var id = Guid.Parse(n.Id);
            var ip = n.GetIPProperties();
            return new AdapterInfo(id, n.Name, n.Description,
                n.OperationalStatus == OperationalStatus.Up,
                ip.GatewayAddresses.Any(g => !g.Address.Equals(System.Net.IPAddress.Any)),
                ip.UnicastAddresses.Any(a => a.Address.AddressFamily == AddressFamily.InterNetworkV6 &&
                    !a.Address.IsIPv6LinkLocal && !a.Address.IsIPv6UniqueLocal && !a.Address.IsIPv6SiteLocal),
                new DnsStatus(ReadFamily(false), ReadFamily(true)));

            FamilyStatus ReadFamily(bool ipv6)
            {
                var family = ipv6 ? AddressFamily.InterNetworkV6 : AddressFamily.InterNetwork;
                var automatic = ip.DnsAddresses
                    // fec0:0:0:ffff::1 などは、DNSが無いときにWindowsが返す仮の値
                    .Where(a => a.AddressFamily == family && !a.IsIPv6SiteLocal)
                    .Select(a => a.ToString().Split('%')[0]).Distinct();
                return DnsStatus.Evaluate(
                    n.Supports(ipv6 ? NetworkInterfaceComponent.IPv6 : NetworkInterfaceComponent.IPv4),
                    api.Get(id, ipv6), automatic, registered);
            }
        }
        catch (Exception e) when (e is NetworkInformationException or System.ComponentModel.Win32Exception or FormatException)
        {
            return null;   // 読み取り中に取り外されたアダプターなど
        }
    }

    private static Dictionary<string, ServerSetting> ReadRegisteredDoh()
    {
        var result = new Dictionary<string, ServerSetting>();
        using var root = Registry.LocalMachine.OpenSubKey(RegisteredDohKey);
        foreach (var name in root?.GetSubKeyNames() ?? [])
        {
            using var key = root!.OpenSubKey(name);
            // 削除された登録は、値の無いキーだけが残る
            if (key?.GetValue("Template") is not string { Length: > 0 } template) continue;
            var flags = key.GetValue("Flags") is long value ? (ulong)value : 0;
            var address = DnsAddress.Normalize(name);
            result[address] = new ServerSetting(address, flags, template);
        }
        return result;
    }
}
