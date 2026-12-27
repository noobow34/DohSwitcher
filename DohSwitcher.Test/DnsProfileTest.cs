namespace DohSwitcher.Test;

[TestClass]
public class DnsProfileTest
{
    private static DnsProfile Valid => new() { Name = "n", IPv4 = ["192.0.2.1"], IPv6 = ["2001:db8::1"], DohTemplate = "https://dns.example.com/dns-query" };

    [TestMethod]
    public void 正しい設定はエラーにならない() => Assert.IsEmpty(Valid.Validate());

    [TestMethod]
    public void 初期プロファイルはすべて正しい()
    {
        foreach (var profile in DnsProfile.CreatePresets())
        {
            Assert.IsEmpty(profile.Validate(), profile.Name);
            CollectionAssert.AreEqual(profile.IPv6, profile.Normalize().IPv6);
        }
    }

    [TestMethod]
    [DataRow("1")]
    [DataRow("192.0.2")]
    [DataRow("192.0.2.256")]
    [DataRow("0.0.0.0")]
    [DataRow("2001:db8::1")]
    [DataRow("dns.example.com")]
    public void 正しくないIPv4はエラー(string address) => Assert.HasCount(1, (Valid with { IPv4 = [address] }).Normalize().Validate());

    [TestMethod]
    [DataRow("192.0.2.1")]
    [DataRow("fe80::1%5")]
    [DataRow("::")]
    [DataRow("2001:db8::zz")]
    public void 正しくないIPv6はエラー(string address) => Assert.HasCount(1, (Valid with { IPv6 = [address] }).Normalize().Validate());

    [TestMethod]
    [DataRow("http://dns.example.com/dns-query")]
    [DataRow("dns.example.com")]
    [DataRow("https://")]
    [DataRow("https://dns.example.com/{name}")]
    [DataRow("https://user@dns.example.com/")]
    public void 正しくないURLはエラー(string template) => Assert.HasCount(1, (Valid with { DohTemplate = template }).Validate());

    [TestMethod]
    public void RFC8484形式のテンプレートを使える()
    {
        Assert.IsTrue(DnsProfile.TryGetDohUri("https://dns.example.com/dns-query{?dns}", out var uri));
        Assert.AreEqual("https://dns.example.com/dns-query", uri.AbsoluteUri);
    }

    [TestMethod]
    public void URLのIPアドレスがサーバーと違う場合はエラー()
    {
        Assert.IsEmpty((Valid with { IPv6 = [], DohTemplate = "https://192.0.2.1/dns-query" }).Validate());
        Assert.HasCount(1, (Valid with { IPv6 = [], DohTemplate = "https://192.0.2.9/dns-query" }).Validate());
    }

    [TestMethod]
    public void 名前とサーバーは必須()
    {
        Assert.HasCount(1, (Valid with { Name = "  " }).Normalize().Validate());
        Assert.HasCount(1, (Valid with { IPv4 = [], IPv6 = [] }).Validate());
    }

    [TestMethod]
    public void 表記の違う同じIPv6は重複とみなす() =>
        Assert.HasCount(1, (Valid with { IPv6 = ["2001:db8::1", "2001:0DB8:0::1"] }).Normalize().Validate());
}
