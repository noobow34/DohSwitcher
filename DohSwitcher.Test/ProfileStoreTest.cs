using System.IO;

namespace DohSwitcher.Test;

[TestClass]
public class ProfileStoreTest
{
    private readonly string _directory = Directory.CreateTempSubdirectory("DohSwitcherTest").FullName;
    private ProfileStore Store => new(Path.Combine(_directory, "sub", "profiles.json"));

    [TestCleanup]
    public void Cleanup() => Directory.Delete(_directory, true);

    [TestMethod]
    public void 初回は初期プロファイルを返す()
    {
        Assert.HasCount(DnsProfile.CreatePresets().Count, Store.Load(out var warning));
        Assert.IsNull(warning);
    }

    [TestMethod]
    public void 保存した内容を読み込める()
    {
        var profile = new DnsProfile { Name = "自宅", IPv4 = ["192.0.2.1"], DohTemplate = "https://dns.example.com/q", AllowFallback = true };
        Store.Save([profile]);
        var loaded = Store.Load(out _).Single();
        Assert.AreEqual((profile.Id, "自宅", "192.0.2.1", profile.DohTemplate, true),
            (loaded.Id, loaded.Name, loaded.IPv4.Single(), loaded.DohTemplate, loaded.AllowFallback));
    }

    [TestMethod]
    public void すべて削除した状態も保存される()
    {
        Store.Save([]);
        Assert.IsEmpty(Store.Load(out _));
    }

    [TestMethod]
    [DataRow("{ broken")]
    [DataRow("[null]")]
    [DataRow("""[{ "Name": "x", "IPv4": null }]""")]
    public void 壊れたファイルは残したまま初期設定に戻す(string content)
    {
        Store.Save([]);
        File.WriteAllText(Store.FilePath, content);
        Assert.IsNotEmpty(Store.Load(out var warning));
        Assert.IsNotNull(warning);
        Assert.AreEqual(content, File.ReadAllText(Store.FilePath + ".broken"));
    }
}
