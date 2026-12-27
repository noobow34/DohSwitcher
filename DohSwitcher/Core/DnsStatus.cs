namespace DohSwitcher.Core;

public enum Protection { None, Plain, Partial, Encrypted }

/// <param name="Protection">Encrypted: 必ず暗号化 / Partial: 平文に切り替わることがある / Plain: 暗号化なし</param>
public sealed record ServerStatus(string Address, Protection Protection, string? Template);

public sealed record FamilyStatus(bool IsEnabled, bool IsAutomatic, bool IsNetworkSpecific, IReadOnlyList<ServerStatus> Servers)
{
    /// <summary>このIPバージョン全体の状態。使われていない場合は None。</summary>
    public Protection Protection => IsEnabled ? DnsStatus.Combine(Servers.Select(s => s.Protection)) : Protection.None;
}

public sealed record DnsStatus(FamilyStatus IPv4, FamilyStatus IPv6)
{
    public Protection Protection => Combine([IPv4.Protection, IPv6.Protection]);

    public static Protection Combine(IEnumerable<Protection> items)
    {
        var used = items.Where(p => p != Protection.None).Distinct().ToArray();
        return used.Length switch { 0 => Protection.None, 1 => used[0], _ => Protection.Partial };
    }

    /// <param name="automatic">自動取得で割り当てられたサーバー</param>
    /// <param name="registered">PC全体のDoH登録 (アドレスごと)</param>
    public static FamilyStatus Evaluate(bool enabled, InterfaceDns dns, IEnumerable<string> automatic,
        IReadOnlyDictionary<string, ServerSetting> registered)
    {
        var networkSpecific = dns.Network.Count > 0;
        var configured = networkSpecific ? dns.Network : dns.Adapter;
        var isAutomatic = configured.Count == 0;
        var servers = isAutomatic ? automatic.Select(a => new ServerSetting(a)) : configured;
        return new FamilyStatus(enabled, isAutomatic, networkSpecific, [.. servers.Select(s => Evaluate(s, registered))]);
    }

    private static ServerStatus Evaluate(ServerSetting server, IReadOnlyDictionary<string, ServerSetting> registered)
    {
        registered.TryGetValue(server.Address, out var global);
        ulong flags;
        string? template;
        if ((server.DohFlags & ServerSetting.Enable) != 0)
        {
            (flags, template) = (server.DohFlags, server.Template);
        }
        else if ((server.DohFlags & ServerSetting.EnableAuto) != 0)
        {
            (flags, template) = (server.DohFlags, global?.Template);
        }
        else if (global is not null && (global.DohFlags & ServerSetting.AutoUpgrade) != 0)
        {
            (flags, template) = (global.DohFlags, global.Template);
        }
        else
        {
            return new ServerStatus(server.Address, Protection.Plain, null);
        }
        var fallback = (flags & ServerSetting.FallbackToUdp) != 0;
        return new ServerStatus(server.Address, fallback ? Protection.Partial : Protection.Encrypted, template);
    }

    /// <summary>現在の状態がプロファイルの内容と一致しているか。</summary>
    public bool Matches(DnsProfile profile)
    {
        var used = false;
        foreach (var ipv6 in (bool[])[false, true])
        {
            var family = ipv6 ? IPv6 : IPv4;
            var expected = profile.ServersFor(ipv6);
            if (!family.IsEnabled) continue;
            if (expected.Length == 0)
            {
                if (!family.IsAutomatic) return false;
                continue;
            }
            if (family.IsAutomatic || !family.Servers.Select(s => s.Address).SequenceEqual(expected)) return false;
            var protection = !profile.UsesDoh ? Protection.Plain : profile.AllowFallback ? Protection.Partial : Protection.Encrypted;
            if (family.Servers.Any(s => s.Protection != protection || (profile.UsesDoh && s.Template != profile.DohTemplate))) return false;
            used = true;
        }
        return used;
    }
}
