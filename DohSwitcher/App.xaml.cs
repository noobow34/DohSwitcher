using System.Windows;
using DohSwitcher.Core;
using DohSwitcher.Views;

namespace DohSwitcher;

public partial class App : Application
{
    private const int Windows11Build = 22000;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        // 管理者権限での変更だけを行うプロセスとして起動された場合。画面は出さずに終了する
        if (e.Args is [ElevatedRunner.Argument, ..])
        {
            ShutdownMode = ShutdownMode.OnExplicitShutdown;
            Shutdown(ElevatedRunner.RunElevated(e.Args));
            return;
        }

        if (Environment.OSVersion.Version.Build < Windows11Build)
        {
            MessageBox.Show("このアプリは Windows 11 以降で動作します。", "DohSwitcher", MessageBoxButton.OK, MessageBoxImage.Warning);
            Shutdown(1);
            return;
        }

        new MainWindow(new MainViewModel(new AdapterReader(new InterfaceDnsApi()), ProfileStore.CreateDefault())).Show();
    }
}
