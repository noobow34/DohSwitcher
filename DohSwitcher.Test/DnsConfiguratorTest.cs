namespace DohSwitcher.Test;

[TestClass]
public class DnsConfiguratorTest
{
    private const string Template = "https://dns.example.com/dns-query";
    private static readonly Guid Adapter = Guid.NewGuid();
    private static readonly DnsProfile Profile = new() { Name = "n", IPv4 = ["192.0.2.1", "192.0.2.2"], IPv6 = ["2001:db8::1"], DohTemplate = Template };

    private sealed class FakeApi : IInterfaceDnsApi
    {
        public Dictionary<bool, IReadOnlyList<ServerSetting>> Current { get; } = new() { [false] = [new("198.51.100.1")], [true] = [] };
        public List<bool> Changed { get; } = [];
        public Func<bool, IReadOnlyList<ServerSetting>, bool>? Ignore { get; init; }
        public bool Flushed { get; private set; }

        public InterfaceDns Get(Guid adapterId, bool ipv6) => new(Current[ipv6], []);
        public void Set(Guid adapterId, bool ipv6, IReadOnlyList<ServerSetting> servers)
        {
            Assert.AreEqual(Adapter, adapterId);
            Changed.Add(ipv6);
            if (Ignore?.Invoke(ipv6, servers) != true) Current[ipv6] = servers;
        }
        public void FlushCache() => Flushed = true;
    }

    private static ChangeRequest Apply(DnsProfile profile) => new(ChangeKind.ApplyProfile, Adapter, Profile: profile);

    [TestMethod]
    public void IPv4とIPv6の両方にDoHを設定する()
    {
        var api = new FakeApi();
        var result = new DnsConfigurator(api).Execute(Apply(Profile));
        Assert.IsTrue(result.Success, result.Message);
        CollectionAssert.AreEqual(new ServerSetting[] { new("192.0.2.1", 2, Template), new("192.0.2.2", 2, Template) }, api.Current[false].ToArray());
        CollectionAssert.AreEqual(new ServerSetting[] { new("2001:db8::1", 2, Template) }, api.Current[true].ToArray());
        Assert.IsTrue(api.Flushed);
    }

    [TestMethod]
    public void フォールバックと平文DNSの指定が反映される()
    {
        var api = new FakeApi();
        new DnsConfigurator(api).Execute(Apply(Profile with { AllowFallback = true }));
        Assert.AreEqual(6ul, api.Current[true].Single().DohFlags);
        new DnsConfigurator(api).Execute(Apply(Profile with { DohTemplate = "" }));
        Assert.AreEqual(new ServerSetting("2001:db8::1"), api.Current[true].Single());
    }

    [TestMethod]
    public void 無効なIPv6には触れない()
    {
        var api = new FakeApi();
        Assert.IsTrue(new DnsConfigurator(api).Execute(Apply(Profile) with { IPv6Enabled = false }).Success);
        CollectionAssert.AreEqual(new[] { false }, api.Changed);
    }

    [TestMethod]
    public void プロファイルに無いIPバージョンは自動取得に戻して知らせる()
    {
        var api = new FakeApi { Current = { [true] = [new("2001:db8::9", 2, Template)] } };
        var result = new DnsConfigurator(api).Execute(Apply(Profile with { IPv6 = [] }));
        Assert.IsTrue(result.Success);
        Assert.IsEmpty(api.Current[true]);
        Assert.Contains("IPv6", result.Message);
    }

    [TestMethod]
    public void 反映されなければ失敗として元に戻す()
    {
        var api = new FakeApi { Ignore = (ipv6, servers) => ipv6 && servers.Count > 0 };
        var result = new DnsConfigurator(api).Execute(Apply(Profile));
        Assert.IsFalse(result.Success);
        Assert.Contains("元の設定に戻しました", result.Message);
        Assert.AreEqual(new ServerSetting("198.51.100.1"), api.Current[false].Single());
        Assert.IsEmpty(api.Current[true]);
    }

    [TestMethod]
    public void 正しくない内容では何も変更しない()
    {
        var api = new FakeApi();
        Assert.IsFalse(new DnsConfigurator(api).Execute(Apply(Profile with { IPv4 = ["bad"] })).Success);
        Assert.IsFalse(new DnsConfigurator(api).Execute(Apply(Profile with { IPv4 = [] }) with { IPv6Enabled = false }).Success);
        Assert.IsEmpty(api.Changed);
    }

    [TestMethod]
    public void 自動取得に戻す()
    {
        var api = new FakeApi { Current = { [true] = [new("2001:db8::9", 2, Template)] } };
        Assert.IsTrue(new DnsConfigurator(api).Execute(new(ChangeKind.UseAutomatic, Adapter)).Success);
        Assert.IsEmpty(api.Current[false]);
        Assert.IsEmpty(api.Current[true]);
    }

    [TestMethod]
    public void 昇格プロセスへの受け渡しで内容が変わらない()
    {
        var decoded = ElevatedRunner.Decode(ElevatedRunner.Encode(Apply(Profile with { Name = "日本語 \"名前\"" })));
        Assert.AreEqual("日本語 \"名前\"", decoded.Profile!.Name);
        Assert.AreEqual(Adapter, decoded.AdapterId);
        CollectionAssert.AreEqual(Profile.IPv4, decoded.Profile.IPv4);
        Assert.AreEqual(Template, decoded.Profile.DohTemplate);
    }
}
