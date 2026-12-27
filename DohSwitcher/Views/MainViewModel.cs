using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using DohSwitcher.Core;

namespace DohSwitcher.Views;

public enum MessageKind { Info, Success, Error }

public sealed record ServerView(string Address, Protection Protection, string Label, string Detail);

public sealed record FamilyView(string Title, string Source, string? Notice, IReadOnlyList<ServerView> Servers);

public sealed record ProfileView(DnsProfile Profile, bool IsActive)
{
    public string Addresses => string.Join("  /  ", Profile.IPv4.Concat(Profile.IPv6));
    public string Method => Profile.UsesDoh ? Profile.DohTemplate : "暗号化なし (通常のDNS)";
}

public sealed class MainViewModel(AdapterReader reader, ProfileStore store) : INotifyPropertyChanged
{
    private List<DnsProfile> _profiles = [];
    private bool _refreshing;

    public event PropertyChangedEventHandler? PropertyChanged;

    public ObservableCollection<AdapterInfo> Adapters { get; } = [];
    public ObservableCollection<ProfileView> Profiles { get; } = [];
    public IReadOnlyList<DnsProfile> AllProfiles => _profiles;

    public AdapterInfo? SelectedAdapter
    {
        get;
        set
        {
            // 一覧の入れ替え中にComboBoxから入る null は無視する
            if (_refreshing || !Set(ref field, value)) return;
            UpdateStatus();
        }
    }

    public ProfileView? SelectedProfile { get; set { if (Set(ref field, value)) Notify(nameof(CanEditProfile)); } }
    public bool CanEditProfile => IsIdle && SelectedProfile is not null;

    public Protection Protection { get; private set => Set(ref field, value); }
    public string Headline { get; private set => Set(ref field, value); } = "";
    public string Summary { get; private set => Set(ref field, value); } = "";
    public FamilyView? IPv4 { get; private set => Set(ref field, value); }
    public FamilyView? IPv6 { get; private set => Set(ref field, value); }

    public string Message { get; private set => Set(ref field, value); } = "";
    public MessageKind MessageKind { get; private set => Set(ref field, value); }

    public bool IsIdle { get; private set { if (Set(ref field, value)) Notify(nameof(CanEditProfile)); } } = true;

    public void Load()
    {
        _profiles = store.Load(out var warning);
        if (warning is not null) ShowMessage(warning, MessageKind.Error);
        UpdateStatus();
    }

    public void ShowMessage(string message, MessageKind kind) => (Message, MessageKind) = (message, kind);

    public async Task RefreshAsync()
    {
        var adapters = await Task.Run(reader.ReadAll);
        var selectedId = SelectedAdapter?.Id;
        _refreshing = true;
        Adapters.Clear();
        foreach (var adapter in adapters) Adapters.Add(adapter);
        _refreshing = false;
        SelectedAdapter = adapters.FirstOrDefault(a => a.Id == selectedId) ?? adapters.FirstOrDefault();
        // 内容が同じでもComboBoxの選択表示を戻す必要がある
        Notify(nameof(SelectedAdapter));
        UpdateStatus();
    }

    /// <summary>時間のかかる処理を、操作を止めた状態で実行する。</summary>
    public async Task RunAsync(string progress, Func<Task> action)
    {
        IsIdle = false;
        ShowMessage(progress, MessageKind.Info);
        try { await action(); }
        catch (Exception e) { ShowMessage(e.Message, MessageKind.Error); }
        finally { IsIdle = true; }
    }

    public async Task ChangeAsync(ChangeKind kind, DnsProfile? profile = null)
    {
        var adapter = SelectedAdapter;
        var request = new ChangeRequest(kind, adapter?.Id ?? default,
            adapter?.Status.IPv4.IsEnabled ?? true, adapter?.Status.IPv6.IsEnabled ?? true, profile);
        var result = await ElevatedRunner.RunAsync(request);
        await RefreshAsync();
        ShowMessage(result.Message, result.Success ? MessageKind.Success : MessageKind.Error);
    }

    public void SaveProfiles(IEnumerable<DnsProfile> profiles, Guid? selectId = null)
    {
        var updated = profiles.ToList();
        store.Save(updated);
        _profiles = updated;
        UpdateStatus(selectId);
    }

    private void UpdateStatus(Guid? selectId = null)
    {
        var adapter = SelectedAdapter;
        var status = adapter?.Status;
        var active = status is null ? null : _profiles.FirstOrDefault(status.Matches);

        selectId ??= SelectedProfile?.Profile.Id ?? active?.Id;
        Profiles.Clear();
        foreach (var profile in _profiles) Profiles.Add(new ProfileView(profile, profile == active));
        SelectedProfile = Profiles.FirstOrDefault(p => p.Profile.Id == selectId) ?? Profiles.FirstOrDefault();

        Protection = status?.Protection ?? Protection.None;
        Headline = Protection switch
        {
            Protection.Encrypted => "DNSは暗号化されています",
            Protection.Partial => "DNSの一部が暗号化されていません",
            Protection.Plain => "DNSは暗号化されていません",
            _ => adapter is null ? "ネットワークアダプターが見つかりません" : "DNSサーバーがありません",
        };
        Summary = adapter switch
        {
            null => "",
            { IsUp: false } => "このアダプターは接続されていません",
            _ when active is not null => $"使用中: {active.Name}",
            _ when status!.IPv4.IsAutomatic && status.IPv6.IsAutomatic => "DNSサーバーを自動取得しています",
            _ => "登録されていない設定です",
        };
        IPv4 = status is null ? null : Describe("IPv4", status.IPv4);
        IPv6 = status is null ? null : Describe("IPv6", status.IPv6);
    }

    private static FamilyView Describe(string title, FamilyStatus family)
    {
        if (!family.IsEnabled) return new FamilyView(title, "無効", $"このアダプターでは{title}が無効です。", []);
        var notice = family switch
        {
            { IsNetworkSpecific: true } => "接続中のWi-Fi専用のDNS設定が優先されています。変更するには、Windowsの設定でそのWi-Fiの「DNSサーバーの割り当て」を自動に戻してください。",
            { Servers.Count: 0 } => "DNSサーバーは割り当てられていません。",
            _ => null,
        };
        return new FamilyView(title, family.IsAutomatic ? "自動取得" : "手動設定", notice, [.. family.Servers.Select(s => new ServerView(
            s.Address, s.Protection,
            s.Protection switch { Protection.Encrypted => "暗号化", Protection.Partial => "一部暗号化", _ => "平文" },
            s.Protection switch
            {
                Protection.Encrypted => s.Template ?? "",
                Protection.Partial => $"{s.Template}\n接続できないときは平文に切り替わります",
                _ => "問い合わせの内容が暗号化されません",
            }))]);
    }

    private bool Set<T>(ref T field, T value, [CallerMemberName] string? name = null)
    {
        if (EqualityComparer<T>.Default.Equals(field, value)) return false;
        field = value;
        Notify(name);
        return true;
    }

    private void Notify([CallerMemberName] string? name = null) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}
