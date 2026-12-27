using System.ComponentModel;
using System.Diagnostics;
using System.IO.Pipes;
using System.Text;
using System.Text.Json;

namespace DohSwitcher.Core;

/// <summary>
/// 管理者権限が必要な変更だけを、昇格した自分自身のプロセスで実行する。
/// 内容は引数で渡し、結果は名前付きパイプで受け取る。
/// </summary>
public static class ElevatedRunner
{
    public const string Argument = "--elevated-change";

    public static async Task<ChangeResult> RunAsync(ChangeRequest request)
    {
        if (Environment.IsPrivilegedProcess)
        {
            return await Task.Run(() => new DnsConfigurator(new InterfaceDnsApi()).Execute(request));
        }

        var pipeName = $"DohSwitcher-{Guid.NewGuid():N}";
        await using var pipe = new NamedPipeServerStream(pipeName, PipeDirection.In, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous);
        Process process;
        try
        {
            process = Process.Start(new ProcessStartInfo(Environment.ProcessPath!)
            {
                UseShellExecute = true,
                Verb = "runas",
                Arguments = $"{Argument} {pipeName} {Encode(request)}",
            })!;
        }
        catch (Win32Exception e) when (e.NativeErrorCode == 1223)
        {
            return new ChangeResult(false, "キャンセルしました。設定は変更していません。");
        }

        using (process)
        {
            var exited = process.WaitForExitAsync();
            var received = ReceiveAsync(pipe);
            // 結果を送れずに終了した場合も、待ち続けないようにする
            if (await Task.WhenAny(received, exited) == exited) await Task.WhenAny(received, Task.Delay(1000));
            return received.IsCompletedSuccessfully && received.Result is { } result
                ? result
                : new ChangeResult(false, "変更の結果を確認できませんでした。現在の状態を確認してください。");
        }
    }

    private static async Task<ChangeResult?> ReceiveAsync(NamedPipeServerStream pipe)
    {
        await pipe.WaitForConnectionAsync();
        return await JsonSerializer.DeserializeAsync<ChangeResult>(pipe);
    }

    /// <summary>昇格したプロセス側の処理。</summary>
    public static int RunElevated(string[] args)
    {
        if (args.Length != 3) return 2;
        ChangeResult result;
        try { result = new DnsConfigurator(new InterfaceDnsApi()).Execute(Decode(args[2])); }
        catch (Exception e) { result = new ChangeResult(false, e.Message); }

        try
        {
            using var pipe = new NamedPipeClientStream(".", args[1], PipeDirection.Out);
            pipe.Connect(5000);
            JsonSerializer.Serialize(pipe, result);
        }
        catch (Exception e) when (e is TimeoutException or System.IO.IOException or UnauthorizedAccessException)
        {
            return 3;
        }
        return result.Success ? 0 : 1;
    }

    public static string Encode(ChangeRequest request) => Convert.ToBase64String(JsonSerializer.SerializeToUtf8Bytes(request));

    public static ChangeRequest Decode(string text) =>
        JsonSerializer.Deserialize<ChangeRequest>(Encoding.UTF8.GetString(Convert.FromBase64String(text)))
        ?? throw new FormatException("変更内容を読み取れませんでした。");
}
