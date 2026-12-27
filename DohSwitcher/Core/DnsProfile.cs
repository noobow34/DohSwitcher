using System.Net;
using System.Net.Sockets;

namespace DohSwitcher.Core;

/// <summary>切り替え対象となるDNS設定1件分。</summary>
public sealed record DnsProfile
{
    public Guid Id { get; init; } = Guid.NewGuid();
    public string Name { get; init; } = "";
    public string[] IPv4 { get; init; } = [];
    public string[] IPv6 { get; init; } = [];

    /// <summary>DoHのURIテンプレート。空の場合は通常の (暗号化なしの) DNSとして扱う。</summary>
    public string DohTemplate { get; init; } = "";

    /// <summary>DoHで接続できないとき、暗号化なしのDNSを使うことを許可するか。</summary>
    public bool AllowFallback { get; init; }

    public bool UsesDoh => DohTemplate.Length > 0;

    public string[] ServersFor(bool ipv6) => ipv6 ? IPv6 : IPv4;

    /// <summary>前後の空白除去やアドレス表記の統一を行う。</summary>
    public DnsProfile Normalize() => this with
    {
        Name = (Name ?? "").Trim(),
        IPv4 = NormalizeAddresses(IPv4),
        IPv6 = NormalizeAddresses(IPv6),
        DohTemplate = (DohTemplate ?? "").Trim(),
    };

    private static string[] NormalizeAddresses(string[]? addresses) =>
        [.. (addresses ?? []).Where(a => !string.IsNullOrWhiteSpace(a)).Select(DnsAddress.Normalize)];

    /// <summary>問題点の一覧を返す。空なら正しい設定。Normalize 済みであることが前提。</summary>
    public IReadOnlyList<string> Validate()
    {
        var errors = new List<string>();
        if (Name.Length == 0) errors.Add("名前を入力してください。");
        if (IPv4.Length + IPv6.Length == 0) errors.Add("DNSサーバーのIPアドレスを1つ以上入力してください。");

        CheckAddresses(IPv4, AddressFamily.InterNetwork, "IPv4", errors);
        CheckAddresses(IPv6, AddressFamily.InterNetworkV6, "IPv6", errors);

        if (UsesDoh)
        {
            if (!TryGetDohUri(DohTemplate, out var uri))
            {
                errors.Add("DoHのURLは https:// で始まる正しいURLを入力してください。");
            }
            else if (IPAddress.TryParse(uri.DnsSafeHost, out var host) &&
                     IPv4.Concat(IPv6).Any(a => IPAddress.TryParse(a, out var ip) && !ip.Equals(host)))
            {
                // Windowsの制約: ホスト名がIPアドレスのURLは、同じIPのサーバーにしか使えない
                errors.Add("DoHのURLにIPアドレスを使う場合は、DNSサーバーも同じIPアドレスだけにしてください。");
            }
        }
        return errors;
    }

    private static void CheckAddresses(string[] addresses, AddressFamily family, string label, List<string> errors)
    {
        foreach (var address in addresses)
        {
            if (!DnsAddress.IsValid(address, family)) errors.Add($"{label}アドレスが正しくありません: {address}");
        }
        if (addresses.Distinct().Count() != addresses.Length) errors.Add($"{label}アドレスが重複しています。");
    }

    /// <summary>テンプレートから、実際に問い合わせるURLを得る。末尾の {?dns} は取り除く。</summary>
    public static bool TryGetDohUri(string template, out Uri uri)
    {
        var text = template.EndsWith("{?dns}", StringComparison.Ordinal) ? template[..^6] : template;
        if (!text.Contains('{') && !text.Any(char.IsWhiteSpace) &&
            Uri.TryCreate(text, UriKind.Absolute, out var parsed) &&
            parsed.Scheme == Uri.UriSchemeHttps && parsed.Host.Length > 0 && parsed.UserInfo.Length == 0)
        {
            uri = parsed;
            return true;
        }
        uri = null!;
        return false;
    }

    /// <summary>初回起動時に登録する、公開DNSサービスの設定。</summary>
    public static IReadOnlyList<DnsProfile> CreatePresets() =>
    [
        new() { Name = "Cloudflare", IPv4 = ["1.1.1.1", "1.0.0.1"], IPv6 = ["2606:4700:4700::1111", "2606:4700:4700::1001"], DohTemplate = "https://cloudflare-dns.com/dns-query" },
        new() { Name = "Google Public DNS", IPv4 = ["8.8.8.8", "8.8.4.4"], IPv6 = ["2001:4860:4860::8888", "2001:4860:4860::8844"], DohTemplate = "https://dns.google/dns-query" },
        new() { Name = "Quad9 (危険サイトをブロック)", IPv4 = ["9.9.9.9", "149.112.112.112"], IPv6 = ["2620:fe::fe", "2620:fe::9"], DohTemplate = "https://dns.quad9.net/dns-query" },
        new() { Name = "AdGuard DNS (広告をブロック)", IPv4 = ["94.140.14.14", "94.140.15.15"], IPv6 = ["2a10:50c0::ad1:ff", "2a10:50c0::ad2:ff"], DohTemplate = "https://dns.adguard-dns.com/dns-query" },
    ];
}

public static class DnsAddress
{
    public static string Normalize(string address)
    {
        address = address.Trim();
        // "1" のような省略表記を 0.0.0.1 と解釈させないため、IPv4は変換しない
        return address.Contains(':') && IPAddress.TryParse(address, out var ip) ? ip.ToString() : address;
    }

    public static bool IsValid(string address, AddressFamily family) =>
        !address.Contains('%') &&
        IPAddress.TryParse(address, out var ip) &&
        ip.AddressFamily == family &&
        ip.ToString() == address &&
        !ip.Equals(IPAddress.Any) && !ip.Equals(IPAddress.IPv6Any);
}
