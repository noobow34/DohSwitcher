namespace DohSwitcher.Test;

[TestClass]
public class DnsStatusTest
{
    private const string Template = "https://dns.example.com/dns-query";
    private static readonly Dictionary<string, ServerSetting> NoRegistration = [];
    private static readonly DnsProfile Profile = new() { Name = "n", IPv4 = ["192.0.2.1"], IPv6 = ["2001:db8::1"], DohTemplate = Template };

    private static FamilyStatus Manual(string address, ulong flags = 0, string? template = null, Dictionary<string, ServerSetting>? registered = null) =>
        DnsStatus.Evaluate(true, new([new(address, flags, template)], []), ["198.51.100.1"], registered ?? NoRegistration);

    private static FamilyStatus Automatic(params string[] addresses) => DnsStatus.Evaluate(true, new([], []), addresses, NoRegistration);

    [TestMethod]
    public void 手動テンプレートは暗号化() => Assert.AreEqual(Protection.Encrypted, Manual("192.0.2.1", ServerSetting.Enable, Template).Protection);

    [TestMethod]
    public void フォールバックを許可すると一部暗号化() =>
        Assert.AreEqual(Protection.Partial, Manual("192.0.2.1", ServerSetting.Enable | ServerSetting.FallbackToUdp, Template).Protection);

    [TestMethod]
    public void DoHの設定がなければ平文() => Assert.AreEqual(Protection.Plain, Manual("192.0.2.1").Protection);

    [TestMethod]
    public void PC全体の登録は自動切り替えが有効なときだけ暗号化()
    {
        Dictionary<string, ServerSetting> Registered(ulong flags) => new() { ["192.0.2.1"] = new("192.0.2.1", flags, Template) };
        Assert.AreEqual(Protection.Plain, Manual("192.0.2.1", registered: Registered(0)).Protection);
        Assert.AreEqual(Protection.Encrypted, Manual("192.0.2.1", registered: Registered(ServerSetting.AutoUpgrade)).Protection);
    }

    [TestMethod]
    public void 自動取得のサーバーは平文()
    {
        var family = Automatic("198.51.100.1");
        Assert.IsTrue(family.IsAutomatic);
        Assert.AreEqual(Protection.Plain, family.Protection);
    }

    [TestMethod]
    public void ネットワーク専用の設定が優先される()
    {
        var family = DnsStatus.Evaluate(true, new([new("192.0.2.1", ServerSetting.Enable, Template)], [new("203.0.113.1")]), [], NoRegistration);
        Assert.IsTrue(family.IsNetworkSpecific);
        Assert.AreEqual("203.0.113.1", family.Servers.Single().Address);
        Assert.AreEqual(Protection.Plain, family.Protection);
    }

    [TestMethod]
    public void 片方だけ平文なら全体は一部暗号化()
    {
        // IPv6だけルーターのDNSを使っていて、平文で漏れている状態
        var status = new DnsStatus(Manual("192.0.2.1", ServerSetting.Enable, Template), Automatic("fe80::1"));
        Assert.AreEqual(Protection.Partial, status.Protection);
        Assert.IsFalse(status.Matches(Profile));
    }

    [TestMethod]
    public void 無効なIPv6は全体の状態に影響しない()
    {
        var disabled = DnsStatus.Evaluate(false, new([new("2001:db8::9")], []), [], NoRegistration);
        var status = new DnsStatus(Manual("192.0.2.1", ServerSetting.Enable, Template), disabled);
        Assert.AreEqual(Protection.Encrypted, status.Protection);
        Assert.IsTrue(status.Matches(Profile));
    }

    [TestMethod]
    public void 使用中のプロファイルを判定する()
    {
        var status = new DnsStatus(Manual("192.0.2.1", ServerSetting.Enable, Template), Manual("2001:db8::1", ServerSetting.Enable, Template));
        Assert.IsTrue(status.Matches(Profile));
        Assert.IsFalse(status.Matches(Profile with { DohTemplate = "https://other.example.com/" }));
        Assert.IsFalse(status.Matches(Profile with { AllowFallback = true }));
        Assert.IsFalse(status.Matches(Profile with { IPv6 = [] }));
        Assert.IsFalse(new DnsStatus(Automatic(), Automatic()).Matches(Profile));
    }
}
