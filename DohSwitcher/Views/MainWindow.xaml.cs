using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Net.NetworkInformation;
using System.Text.Json;
using System.Windows;
using System.Windows.Input;
using System.Windows.Threading;
using DohSwitcher.Core;
using Microsoft.Win32;

namespace DohSwitcher.Views;

public partial class MainWindow : Window
{
    private const string FileFilter = "プロファイル (*.json)|*.json";

    private readonly MainViewModel _viewModel;
    private readonly DispatcherTimer _refreshTimer = new() { Interval = TimeSpan.FromMilliseconds(800) };

    public MainWindow(MainViewModel viewModel)
    {
        InitializeComponent();
        DataContext = _viewModel = viewModel;

        // ネットワークの変化は短時間に何度も通知されるため、落ち着いてから読み直す
        _refreshTimer.Tick += async (_, _) =>
        {
            _refreshTimer.Stop();
            if (_viewModel.IsIdle) await RefreshAsync();
        };
        Loaded += async (_, _) =>
        {
            Guard(_viewModel.Load);
            await RefreshAsync();
            NetworkChange.NetworkAddressChanged += OnNetworkChanged;
        };
        // Windowsの設定画面で変更して戻ってきた場合にも、最新の状態を表示する
        Activated += (_, _) => ScheduleRefresh();
        KeyDown += (_, e) => { if (e.Key == Key.F5) ScheduleRefresh(); };
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        // 変更の途中で閉じると結果を確認できないため、完了を待ってもらう
        if (!_viewModel.IsIdle) e.Cancel = true;
        base.OnClosing(e);
    }

    protected override void OnClosed(EventArgs e)
    {
        NetworkChange.NetworkAddressChanged -= OnNetworkChanged;
        base.OnClosed(e);
    }

    private void OnNetworkChanged(object? sender, EventArgs e) => Dispatcher.BeginInvoke(ScheduleRefresh);

    private void ScheduleRefresh()
    {
        _refreshTimer.Stop();
        _refreshTimer.Start();
    }

    private async Task RefreshAsync()
    {
        try { await _viewModel.RefreshAsync(); }
        catch (Exception e) { _viewModel.ShowMessage($"状態を読み取れませんでした: {e.Message}", MessageKind.Error); }
    }

    private async void Refresh_Click(object sender, RoutedEventArgs e) =>
        await _viewModel.RunAsync("状態を読み直しています...", async () =>
        {
            await _viewModel.RefreshAsync();
            _viewModel.ShowMessage("最新の状態を表示しています。", MessageKind.Info);
        });

    private void More_Click(object sender, RoutedEventArgs e)
    {
        MoreButton.ContextMenu!.PlacementTarget = MoreButton;
        MoreButton.ContextMenu.Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom;
        MoreButton.ContextMenu.IsOpen = true;
    }

    // --- DNS設定の変更 ---

    private async void Apply_Click(object sender, RoutedEventArgs e)
    {
        if (_viewModel.SelectedProfile?.Profile is not { } profile || _viewModel.SelectedAdapter is not { } adapter) return;
        await _viewModel.RunAsync("DNSサーバーに接続できるか確認しています...", async () =>
        {
            var failed = (await DnsTester.TestAsync(profile)).Where(r => !r.Success)
                // IPv6でインターネットに接続していない環境では、IPv6の失敗は当然なので警告しない
                .Where(r => r.Address.Contains(':') ? adapter.Status.IPv6.IsEnabled && adapter.HasInternetIPv6 : adapter.Status.IPv4.IsEnabled)
                .ToArray();
            if (failed.Length > 0 && !Confirm(
                    $"次のDNSサーバーに接続できませんでした。\n\n{string.Join("\n", failed.Select(Describe))}\n\n" +
                    "このまま適用すると、インターネットに接続できなくなる可能性があります。適用しますか？"))
            {
                _viewModel.ShowMessage("適用を中止しました。設定は変更していません。", MessageKind.Info);
                return;
            }
            _viewModel.ShowMessage("管理者権限の確認画面で「はい」を選んでください...", MessageKind.Info);
            await _viewModel.ChangeAsync(ChangeKind.ApplyProfile, profile);
        });
    }

    private async void UseAutomatic_Click(object sender, RoutedEventArgs e)
    {
        if (_viewModel.SelectedAdapter is not { } adapter) return;
        if (!Confirm($"「{adapter.Name}」のDNSを自動取得に戻しますか？\n手動で設定したDNSサーバーは解除されます。")) return;
        await _viewModel.RunAsync("自動取得に戻しています...", () => _viewModel.ChangeAsync(ChangeKind.UseAutomatic));
    }

    private async void RestoreWindowsDoh_Click(object sender, RoutedEventArgs e)
    {
        if (!Confirm("Windowsに最初から登録されているDoHサーバー (Cloudflare / Google / Quad9) のうち、消えているものを復元しますか？")) return;
        await _viewModel.RunAsync("復元しています...", () => _viewModel.ChangeAsync(ChangeKind.RestoreWindowsDoh));
    }

    private async void Test_Click(object sender, RoutedEventArgs e)
    {
        if (_viewModel.SelectedProfile?.Profile is not { } profile) return;
        await _viewModel.RunAsync("接続をテストしています...", async () =>
        {
            var results = await DnsTester.TestAsync(profile);
            _viewModel.ShowMessage($"「{profile.Name}」の接続テスト\n{string.Join("\n", results.Select(Describe))}",
                results.All(r => r.Success) ? MessageKind.Success : MessageKind.Error);
        });
    }

    private static string Describe(TestResult result) =>
        result.Success ? $"○ {result.Address}  {result.Milliseconds} ms" : $"× {result.Address}  {result.Error}";

    // --- プロファイルの管理 ---

    private void Add_Click(object sender, RoutedEventArgs e) => EditProfile(new DnsProfile(), isNew: true);

    private void Edit_Click(object sender, RoutedEventArgs e)
    {
        if (_viewModel.SelectedProfile?.Profile is { } profile) EditProfile(profile, isNew: false);
    }

    private void EditProfile(DnsProfile profile, bool isNew)
    {
        var dialog = new ProfileDialog(profile, isNew) { Owner = this };
        if (dialog.ShowDialog() != true) return;
        var edited = dialog.Result;
        Guard(() =>
        {
            _viewModel.SaveProfiles(isNew
                ? _viewModel.AllProfiles.Append(edited)
                : _viewModel.AllProfiles.Select(p => p.Id == edited.Id ? edited : p), edited.Id);
            _viewModel.ShowMessage($"「{edited.Name}」を保存しました。DNSに反映するには「選んだDNSを適用」を押してください。", MessageKind.Info);
        });
    }

    private void Delete_Click(object sender, RoutedEventArgs e)
    {
        if (_viewModel.SelectedProfile?.Profile is not { } profile) return;
        if (!Confirm($"プロファイル「{profile.Name}」を削除しますか？\n現在のDNS設定は変わりません。")) return;
        Guard(() => _viewModel.SaveProfiles(_viewModel.AllProfiles.Where(p => p.Id != profile.Id)));
    }

    private void AddPresets_Click(object sender, RoutedEventArgs e) => AddProfiles(DnsProfile.CreatePresets());

    private void Import_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog { Filter = FileFilter };
        if (dialog.ShowDialog(this) == true) Guard(() => AddProfiles(ProfileStore.Import(dialog.FileName)));
    }

    private void Export_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new SaveFileDialog { Filter = FileFilter, FileName = "DohSwitcher-profiles.json" };
        if (dialog.ShowDialog(this) != true) return;
        Guard(() =>
        {
            ProfileStore.Export(dialog.FileName, _viewModel.AllProfiles);
            _viewModel.ShowMessage($"書き出しました: {dialog.FileName}", MessageKind.Success);
        });
    }

    /// <summary>同じ名前のプロファイルは上書きせず、無いものだけを追加する。</summary>
    private void AddProfiles(IReadOnlyList<DnsProfile> profiles) => Guard(() =>
    {
        var names = _viewModel.AllProfiles.Select(p => p.Name).ToHashSet();
        var added = profiles.Where(p => names.Add(p.Name)).Select(p => p with { Id = Guid.NewGuid() }).ToArray();
        if (added.Length > 0) _viewModel.SaveProfiles(_viewModel.AllProfiles.Concat(added), added[0].Id);
        var skipped = profiles.Count - added.Length;
        _viewModel.ShowMessage($"{added.Length}件追加しました。" + (skipped > 0 ? $" 同じ名前がある{skipped}件は追加していません。" : ""), MessageKind.Info);
    });

    private void OpenSettings_Click(object sender, RoutedEventArgs e) =>
        Guard(() => Process.Start(new ProcessStartInfo("ms-settings:network") { UseShellExecute = true })?.Dispose());

    // --- 共通 ---

    private bool Confirm(string text) =>
        MessageBox.Show(this, text, Title, MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) == MessageBoxResult.Yes;

    private void Guard(Action action)
    {
        try { action(); }
        catch (JsonException) { _viewModel.ShowMessage("プロファイルのファイルとして読み込めませんでした。", MessageKind.Error); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException or Win32Exception)
        {
            _viewModel.ShowMessage(e.Message, MessageKind.Error);
        }
    }
}
