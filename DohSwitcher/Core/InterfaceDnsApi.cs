using System.ComponentModel;
using System.Runtime.InteropServices;

namespace DohSwitcher.Core;

/// <summary>アダプターに設定されたDNSサーバー1台分。DohFlags は Windows の DNS_DOH_SERVER_SETTINGS の値。</summary>
public sealed record ServerSetting(string Address, ulong DohFlags = 0, string? Template = null)
{
    public const ulong EnableAuto = 0x1;      // Windowsの一覧にあるテンプレートを使う
    public const ulong Enable = 0x2;          // Template を使う
    public const ulong FallbackToUdp = 0x4;   // 暗号化なしへの切り替えを許可
    public const ulong AutoUpgrade = 0x8;     // PC全体の登録で使われる、自動的にDoHへ切り替える設定
}

/// <param name="Adapter">アダプターに手動設定されたサーバー。空なら自動取得。</param>
/// <param name="Network">接続中のネットワーク (SSID) 専用のサーバー。空でなければ Adapter より優先される。</param>
public sealed record InterfaceDns(IReadOnlyList<ServerSetting> Adapter, IReadOnlyList<ServerSetting> Network);

public interface IInterfaceDnsApi
{
    InterfaceDns Get(Guid adapterId, bool ipv6);

    /// <summary>サーバーを設定する。空のリストを渡すと自動取得に戻る。管理者権限が必要。</summary>
    void Set(Guid adapterId, bool ipv6, IReadOnlyList<ServerSetting> servers);

    void FlushCache();
}

/// <summary>
/// アダプターごとのDNS / DoH設定を読み書きするWindows API (netioapi.h)。
/// Windowsの設定画面の「HTTPS 経由の DNS」と同じ場所を扱う。
/// </summary>
public sealed class InterfaceDnsApi : IInterfaceDnsApi
{
    [StructLayout(LayoutKind.Sequential)]
    private struct Settings   // DNS_INTERFACE_SETTINGS3
    {
        public uint Version;
        public ulong Flags;
        public nint Domain, NameServer, SearchList;
        public uint RegistrationEnabled, RegisterAdapterName, EnableLLMNR, QueryAdapterName;
        public nint ProfileNameServer;
        public uint DisableUnconstrainedQueries;
        public nint SupplementalSearchList;
        public uint PropertyCount;
        public nint Properties;
        public uint ProfilePropertyCount;
        public nint ProfileProperties;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Property   // DNS_SERVER_PROPERTY
    {
        public uint Version, ServerIndex;
        public int Type;
        public nint Doh;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Doh        // DNS_DOH_SERVER_SETTINGS
    {
        public nint Template;
        public ulong Flags;
    }

    private const uint SettingsVersion3 = 3, PropertyVersion1 = 1;
    private const int DohProperty = 1;
    private const ulong FlagIPv6 = 0x1, FlagNameServer = 0x2, FlagProfileNameServer = 0x200, FlagDoh = 0x1000, FlagDohProfile = 0x2000;

    [DllImport("iphlpapi.dll")]
    private static extern uint SetInterfaceDnsSettings(Guid id, ref Settings settings);
    [DllImport("iphlpapi.dll")]
    private static extern uint GetInterfaceDnsSettings(Guid id, ref Settings settings);
    [DllImport("iphlpapi.dll")]
    private static extern void FreeInterfaceDnsSettings(ref Settings settings);
    [DllImport("dnsapi.dll")]
    private static extern bool DnsFlushResolverCache();

    public void FlushCache() => DnsFlushResolverCache();

    public InterfaceDns Get(Guid adapterId, bool ipv6)
    {
        var settings = new Settings
        {
            Version = SettingsVersion3,
            Flags = FlagNameServer | FlagDoh | FlagProfileNameServer | FlagDohProfile | (ipv6 ? FlagIPv6 : 0),
        };
        ThrowIfFailed(GetInterfaceDnsSettings(adapterId, ref settings));
        try
        {
            return new InterfaceDns(
                ReadServers(settings.NameServer, settings.Properties, settings.PropertyCount),
                ReadServers(settings.ProfileNameServer, settings.ProfileProperties, settings.ProfilePropertyCount));
        }
        finally
        {
            FreeInterfaceDnsSettings(ref settings);
        }
    }

    private static ServerSetting[] ReadServers(nint names, nint properties, uint count)
    {
        var servers = (Marshal.PtrToStringUni(names) ?? "")
            .Split([',', ' '], StringSplitOptions.RemoveEmptyEntries)
            .Select(a => new ServerSetting(DnsAddress.Normalize(a)))
            .ToArray();
        for (var i = 0; i < count && properties != 0; i++)
        {
            var property = Marshal.PtrToStructure<Property>(properties + i * Marshal.SizeOf<Property>());
            if (property.Type != DohProperty || property.Doh == 0 || property.ServerIndex >= servers.Length) continue;
            var doh = Marshal.PtrToStructure<Doh>(property.Doh);
            servers[property.ServerIndex] = servers[property.ServerIndex] with
            {
                DohFlags = doh.Flags,
                Template = Marshal.PtrToStringUni(doh.Template),
            };
        }
        return servers;
    }

    public void Set(Guid adapterId, bool ipv6, IReadOnlyList<ServerSetting> servers)
    {
        var allocated = new List<nint>();
        nint Track(nint pointer) { allocated.Add(pointer); return pointer; }
        try
        {
            var settings = new Settings
            {
                Version = SettingsVersion3,
                Flags = FlagNameServer | (ipv6 ? FlagIPv6 : 0),
                NameServer = Track(Marshal.StringToHGlobalUni(string.Join(",", servers.Select(s => s.Address)))),
            };

            if (servers.Count > 0)
            {
                // DoHなしの場合もフラグを立てて0件を渡し、以前のDoH設定が残らないようにする
                settings.Flags |= FlagDoh;
                var encrypted = servers.Select((server, index) => (server, index)).Where(x => x.server.DohFlags != 0).ToArray();
                if (encrypted.Length > 0)
                {
                    settings.PropertyCount = (uint)encrypted.Length;
                    settings.Properties = Track(Marshal.AllocHGlobal(Marshal.SizeOf<Property>() * encrypted.Length));
                    for (var i = 0; i < encrypted.Length; i++)
                    {
                        var (server, index) = encrypted[i];
                        var useTemplate = (server.DohFlags & ServerSetting.Enable) != 0;
                        var doh = Track(Marshal.AllocHGlobal(Marshal.SizeOf<Doh>()));
                        Marshal.StructureToPtr(new Doh
                        {
                            Template = useTemplate ? Track(Marshal.StringToHGlobalUni(server.Template)) : 0,
                            Flags = server.DohFlags,
                        }, doh, false);
                        Marshal.StructureToPtr(new Property
                        {
                            Version = PropertyVersion1, ServerIndex = (uint)index, Type = DohProperty, Doh = doh,
                        }, settings.Properties + i * Marshal.SizeOf<Property>(), false);
                    }
                }
            }
            ThrowIfFailed(SetInterfaceDnsSettings(adapterId, ref settings));
        }
        finally
        {
            allocated.ForEach(Marshal.FreeHGlobal);
        }
    }

    private static void ThrowIfFailed(uint code)
    {
        if (code != 0) throw new Win32Exception((int)code);
    }
}
