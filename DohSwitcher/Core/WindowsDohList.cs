using System.Diagnostics;
using System.IO;
using System.Text;

namespace DohSwitcher.Core;

/// <summary>Windowsに最初から登録されているDoHサーバーの一覧のうち、消えているものを復元する。</summary>
public static class WindowsDohList
{
    // 入力を含まない固定のスクリプト。標準と同じく、自動でDoHに切り替える設定 (AutoUpgrade) は無効で登録する
    private const string Script = """
        $ErrorActionPreference = 'Stop'
        $ProgressPreference = 'SilentlyContinue'
        try {
            $list = @{
                'https://cloudflare-dns.com/dns-query' = '1.1.1.1', '1.0.0.1', '2606:4700:4700::1111', '2606:4700:4700::1001'
                'https://dns.google/dns-query'         = '8.8.8.8', '8.8.4.4', '2001:4860:4860::8888', '2001:4860:4860::8844'
                'https://dns.quad9.net/dns-query'      = '9.9.9.9', '149.112.112.112', '2620:fe::fe', '2620:fe::9'
            }
            $existing = @(Get-DnsClientDohServerAddress -ErrorAction Stop | ForEach-Object { $_.ServerAddress })
            $added = 0
            foreach ($template in $list.Keys) {
                foreach ($server in $list[$template]) {
                    if ($existing -contains $server) { continue }
                    $null = Add-DnsClientDohServerAddress -ServerAddress $server -DohTemplate $template -AllowFallbackToUdp $false -AutoUpgrade $false -Confirm:$false -ErrorAction Stop
                    $added++
                }
            }
            [Console]::Out.Write($added)
            exit 0
        } catch {
            [Console]::OutputEncoding = [Text.Encoding]::UTF8
            [Console]::Out.Write($_.Exception.Message)
            exit 1
        }
        """;

    public static ChangeResult Restore()
    {
        var startInfo = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, @"WindowsPowerShell\v1.0\powershell.exe"))
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            StandardOutputEncoding = Encoding.UTF8,
        };
        foreach (var argument in (string[])["-NoProfile", "-NonInteractive", "-EncodedCommand", Convert.ToBase64String(Encoding.Unicode.GetBytes(Script))])
        {
            startInfo.ArgumentList.Add(argument);
        }
        using var process = Process.Start(startInfo)!;
        var output = process.StandardOutput.ReadToEnd().Trim('\uFEFF', ' ', '\r', '\n');
        process.WaitForExit();
        if (process.ExitCode != 0) return new ChangeResult(false, output);
        return new ChangeResult(true, output == "0"
            ? "Windows標準のDoH登録はすべて揃っています。変更はありません。"
            : $"Windows標準のDoH登録を{output}件復元しました。");
    }
}
