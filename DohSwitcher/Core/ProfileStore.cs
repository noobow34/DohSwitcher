using System.IO;
using System.Text.Encodings.Web;
using System.Text.Json;

namespace DohSwitcher.Core;

/// <summary>プロファイルをJSONファイルに保存する。</summary>
public sealed class ProfileStore(string path)
{
    private const string FileName = "profiles.json";

    private static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true,
        IgnoreReadOnlyProperties = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    public string FilePath { get; } = path;

    /// <summary>exeと同じ場所に profiles.json があればそれを使い (ポータブル)、無ければ AppData に保存する。</summary>
    public static ProfileStore CreateDefault()
    {
        var portable = Path.Combine(AppContext.BaseDirectory, FileName);
        return new ProfileStore(File.Exists(portable)
            ? portable
            : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "DohSwitcher", FileName));
    }

    /// <param name="warning">ファイルが壊れていて初期設定に戻した場合の説明</param>
    public List<DnsProfile> Load(out string? warning)
    {
        warning = null;
        if (!File.Exists(FilePath)) return [.. DnsProfile.CreatePresets()];
        try
        {
            return Import(FilePath);
        }
        catch (Exception e) when (e is JsonException or InvalidDataException)
        {
            var backup = FilePath + ".broken";
            File.Copy(FilePath, backup, overwrite: true);
            warning = $"保存されたプロファイルを読み込めなかったため、初期設定に戻しました。元のファイル: {backup}";
            return [.. DnsProfile.CreatePresets()];
        }
    }

    public void Save(IEnumerable<DnsProfile> profiles)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
        // 書き込み中に終了しても元のファイルが壊れないよう、別名で書いてから置き換える
        var temporary = FilePath + ".tmp";
        Export(temporary, profiles);
        File.Move(temporary, FilePath, overwrite: true);
    }

    public static void Export(string path, IEnumerable<DnsProfile> profiles) =>
        File.WriteAllText(path, JsonSerializer.Serialize(profiles, Options));

    public static List<DnsProfile> Import(string path)
    {
        var profiles = JsonSerializer.Deserialize<List<DnsProfile?>>(File.ReadAllText(path), Options)
            ?? throw new InvalidDataException("プロファイルがありません。");
        var result = new List<DnsProfile>();
        foreach (var item in profiles)
        {
            var profile = (item ?? throw new InvalidDataException("空のプロファイルが含まれています。")).Normalize();
            var errors = profile.Validate();
            if (errors.Count > 0) throw new InvalidDataException($"「{profile.Name}」: {string.Join(" ", errors)}");
            result.Add(profile);
        }
        return result;
    }
}
