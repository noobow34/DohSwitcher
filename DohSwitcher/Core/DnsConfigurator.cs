namespace DohSwitcher.Core;

public enum ChangeKind { ApplyProfile, UseAutomatic, RestoreWindowsDoh }

public sealed record ChangeRequest(ChangeKind Kind, Guid AdapterId = default, bool IPv4Enabled = true, bool IPv6Enabled = true, DnsProfile? Profile = null);

public sealed record ChangeResult(bool Success, string Message);

/// <summary>DNS設定を変更し、読み直して確認する。失敗した場合は元の設定に戻す。</summary>
public sealed class DnsConfigurator(IInterfaceDnsApi api)
{
    public ChangeResult Execute(ChangeRequest request)
    {
        try
        {
            return request.Kind switch
            {
                ChangeKind.ApplyProfile => Apply(request),
                ChangeKind.UseAutomatic => UseAutomatic(request),
                ChangeKind.RestoreWindowsDoh => WindowsDohList.Restore(),
                _ => new ChangeResult(false, "不明な操作です。"),
            };
        }
        catch (Exception e)
        {
            return new ChangeResult(false, e.Message);
        }
    }

    private ChangeResult Apply(ChangeRequest request)
    {
        var profile = (request.Profile ?? throw new ArgumentException("プロファイルが指定されていません。")).Normalize();
        // 昇格したプロセスは受け取った内容をそのまま信用せず、もう一度確認する
        var errors = profile.Validate();
        if (errors.Count > 0) return new ChangeResult(false, string.Join("\n", errors));

        var families = new[] { (IPv6: false, Enabled: request.IPv4Enabled), (IPv6: true, Enabled: request.IPv6Enabled) }
            .Where(f => f.Enabled).Select(f => f.IPv6).ToArray();
        if (!families.Any(ipv6 => profile.ServersFor(ipv6).Length > 0))
        {
            return new ChangeResult(false, "このアダプターで有効なIPバージョンのDNSサーバーが、プロファイルにありません。");
        }

        var flags = !profile.UsesDoh ? 0 : ServerSetting.Enable | (profile.AllowFallback ? ServerSetting.FallbackToUdp : 0);
        Change(request.AdapterId, families, ipv6 =>
            [.. profile.ServersFor(ipv6).Select(a => new ServerSetting(a, flags, profile.UsesDoh ? profile.DohTemplate : null))]);

        var message = $"「{profile.Name}」を適用しました。";
        if (families.Contains(true) && profile.IPv6.Length == 0) message += "\nIPv6のDNSは自動取得のままです (プロファイルにIPv6アドレスがありません)。";
        if (families.Contains(false) && profile.IPv4.Length == 0) message += "\nIPv4のDNSは自動取得のままです (プロファイルにIPv4アドレスがありません)。";
        return new ChangeResult(true, message);
    }

    private ChangeResult UseAutomatic(ChangeRequest request)
    {
        // 無効なIPバージョンも戻しておき、後で有効にしたときに古い設定が復活しないようにする
        Change(request.AdapterId, [false, true], _ => []);
        return new ChangeResult(true, "DNSを自動取得に戻しました。");
    }

    private void Change(Guid adapterId, bool[] families, Func<bool, IReadOnlyList<ServerSetting>> desired)
    {
        var before = families.Select(ipv6 => (ipv6, api.Get(adapterId, ipv6).Adapter)).ToArray();
        try
        {
            foreach (var ipv6 in families)
            {
                var servers = desired(ipv6);
                api.Set(adapterId, ipv6, servers);
                if (!api.Get(adapterId, ipv6).Adapter.SequenceEqual(servers))
                {
                    throw new InvalidOperationException($"{(ipv6 ? "IPv6" : "IPv4")} の設定が反映されませんでした。");
                }
            }
        }
        catch (Exception e)
        {
            var restored = true;
            foreach (var (ipv6, servers) in before)
            {
                try { api.Set(adapterId, ipv6, servers); }
                catch { restored = false; }
            }
            throw new InvalidOperationException(e.Message + (restored
                ? "\n元の設定に戻しました。"
                : "\n元の設定に戻せませんでした。Windowsの設定画面でDNSを確認してください。"), e);
        }
        finally
        {
            api.FlushCache();
        }
    }
}
