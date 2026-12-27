using System.Diagnostics;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Net.Sockets;

namespace DohSwitcher.Core;

public sealed record TestResult(string Address, bool Success, long Milliseconds, string? Error);

/// <summary>DNSサーバーに直接問い合わせて、応答するか確認する。Windowsの設定は変更しない。</summary>
public static class DnsTester
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(5);

    // example.com の A レコードの問い合わせ
    private static readonly byte[] Query =
    [
        0, 0, 1, 0, 0, 1, 0, 0, 0, 0, 0, 0,
        7, .. "example"u8, 3, .. "com"u8, 0, 0, 1, 0, 1,
    ];

    public static Task<TestResult[]> TestAsync(DnsProfile profile) =>
        Task.WhenAll(profile.IPv4.Concat(profile.IPv6).Select(a => TestAsync(a, profile.DohTemplate)));

    private static async Task<TestResult> TestAsync(string address, string template)
    {
        var watch = Stopwatch.StartNew();
        using var cancel = new CancellationTokenSource(Timeout);
        try
        {
            var ip = IPAddress.Parse(address);
            var response = template.Length > 0
                ? await QueryDohAsync(ip, template, cancel.Token)
                : await QueryPlainAsync(ip, cancel.Token);
            var error = CheckResponse(response);
            return new TestResult(address, error is null, watch.ElapsedMilliseconds, error);
        }
        catch (OperationCanceledException)
        {
            return new TestResult(address, false, watch.ElapsedMilliseconds, "時間内に応答がありません");
        }
        catch (Exception e) when (e is HttpRequestException or SocketException or System.IO.IOException or FormatException)
        {
            return new TestResult(address, false, watch.ElapsedMilliseconds, (e.InnerException ?? e).Message);
        }
    }

    private static async Task<byte[]> QueryDohAsync(IPAddress ip, string template, CancellationToken cancel)
    {
        if (!DnsProfile.TryGetDohUri(template, out var uri)) throw new FormatException("DoHのURLが正しくありません");
        using var handler = new SocketsHttpHandler
        {
            UseProxy = false,
            AllowAutoRedirect = false,
            // URLのホスト名は名前解決せず、テスト対象のIPアドレスに接続する (証明書はホスト名で検証される)
            ConnectCallback = async (_, token) =>
            {
                var socket = new Socket(ip.AddressFamily, SocketType.Stream, ProtocolType.Tcp) { NoDelay = true };
                try
                {
                    await socket.ConnectAsync(new IPEndPoint(ip, uri.Port), token);
                    return new NetworkStream(socket, ownsSocket: true);
                }
                catch { socket.Dispose(); throw; }
            },
        };
        using var client = new HttpClient(handler);
        using var request = new HttpRequestMessage(HttpMethod.Post, uri)
        {
            Version = HttpVersion.Version20,
            VersionPolicy = HttpVersionPolicy.RequestVersionOrLower,
            Content = new ByteArrayContent(Query) { Headers = { ContentType = new MediaTypeHeaderValue("application/dns-message") } },
        };
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/dns-message"));
        using var response = await client.SendAsync(request, cancel);
        if (!response.IsSuccessStatusCode) throw new HttpRequestException($"サーバーがHTTP {(int)response.StatusCode} を返しました");
        return await response.Content.ReadAsByteArrayAsync(cancel);
    }

    private static async Task<byte[]> QueryPlainAsync(IPAddress ip, CancellationToken cancel)
    {
        using var client = new UdpClient(ip.AddressFamily);
        client.Connect(ip, 53);
        await client.SendAsync(Query, cancel);
        return (await client.ReceiveAsync(cancel)).Buffer;
    }

    /// <summary>DNSの応答として正しければ null、問題があれば内容を返す。</summary>
    public static string? CheckResponse(byte[] response)
    {
        if (response.Length < 12 || (response[2] & 0x80) == 0) return "DNSの応答ではありません";
        var code = response[3] & 0x0F;
        return code == 0 ? null : $"DNSサーバーがエラーを返しました (コード {code})";
    }
}
