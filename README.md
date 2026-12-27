# DohSwitcher

Windows 11 の DNS と DNS over HTTPS (DoH) を、画面で確認しながら切り替えるツールです。

**[ダウンロード (DohSwitcher.exe)](https://github.com/noobow34/DohSwitcher/releases/latest/download/DohSwitcher.exe)** ・ [更新履歴](https://github.com/noobow34/DohSwitcher/releases)

インストールは不要です。ダウンロードしてそのまま起動できます。

<picture>
  <source media="(prefers-color-scheme: dark)" srcset="docs/screenshot-dark.png">
  <img src="docs/screenshot-light.png" alt="DohSwitcherの画面。DNSが暗号化されていることと、IPv4 / IPv6のDNSサーバー、プロファイルの一覧を表示している" width="700">
</picture>

## できること

- **状態の確認** … 選んだアダプターのDNSが暗号化されているかを、IPv4 / IPv6 ごとに表示
- **DNSの切り替え** … 登録したプロファイルを選んで適用。IPv4 と IPv6 の DoH をまとめて設定
- **自動取得に戻す** … DNSサーバーを自動取得 (DHCP など) に戻す
- **プロファイルの管理** … DNSサーバーのアドレスと DoH の URL を自由に追加・編集。JSONでの読み込み / 書き出しに対応
- **接続テスト** … 設定を変えずに、DNSサーバーが応答するかを確認
- **Windows標準のDoH登録を復元** … Cloudflare / Google / Quad9 のうち、消えている登録を追加 (「その他」メニュー)

最初から Cloudflare、Google Public DNS、Quad9、AdGuard DNS のプロファイルが入っています。

## 動作環境

- Windows 11 (64ビット)

配布用の exe は .NET のインストール不要で動きます。
状態を見るだけなら管理者権限は不要で、DNSを変更するときだけ確認画面 (UAC) が出ます。

## 使い方

1. `DohSwitcher.exe` を起動し、アダプターを確認する (通常は自動で選ばれます)
2. プロファイルを選んで「選んだDNSを適用」を押す
3. 上部の表示が「DNSは暗号化されています」になれば完了

適用前に接続テストを行い、つながらない場合は続けるか確認します。設定が反映されなかった場合は元に戻します。

### 知っておいてほしいこと

- 表示しているのは Windows の設定内容です。VPN やブラウザー独自の「セキュアDNS」が有効な場合、そちらのDNSが使われることがあります。
- Wi-Fi ごとに専用のDNSが設定されていると、そちらが優先されます。その場合は画面に表示します。
- 署名していないため、初回起動時に SmartScreen の警告が出ることがあります。「詳細情報」→「実行」で起動できます。

## プロファイルの保存場所

`%APPDATA%\DohSwitcher\profiles.json` に保存します。
exe と同じフォルダーに `profiles.json` を置くと、そちらを使います (USBメモリなどでの持ち運びや、設定済みでの配布用)。

```json
[
  {
    "Name": "自宅DNS",
    "IPv4": [ "192.0.2.1" ],
    "IPv6": [ "2001:db8::1" ],
    "DohTemplate": "https://dns.example.com/dns-query",
    "AllowFallback": false
  }
]
```

`DohTemplate` を空にすると、暗号化なしの通常のDNSになります。

## 開発

.NET 10 以降の SDK が必要です。

```powershell
dotnet test
```

配布用の exe は `publish\DohSwitcher.exe` に作成されます。

```powershell
.\publish.ps1
```

DNSの読み書きには Windows の API (`GetInterfaceDnsSettings` / `SetInterfaceDnsSettings`) を使っています。

## ライセンス

[MIT License](LICENSE)
