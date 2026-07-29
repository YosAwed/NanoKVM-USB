# NanoKVM-USB Native for Windows

NanoKVM-USBをChromium、Electron、WebViewなしで操作するためのWinUI 3クライアントです。
Web/Electron版の主要機能を移植済みで、実機での最終検証を残すのみの状態です。

## 実装済み

- WinUI 3によるネイティブUI
- UVC映像デバイスの列挙と`MediaCapture`による低遅延プレビュー
- デバイスが公開する解像度、フレームレート、サブタイプの列挙と切り替え
- COMポート（既定57,600bps）によるNanoKVM独自パケット送信
- `GET_INFO`による任意の接続確認（応答がなくても手動接続は維持）
- Win32 Raw Inputによる物理キーボードと相対マウス取得
- USB HID boot keyboard report、相対／絶対mouse reportの生成
- 4ms単位のマウス移動集約と単一COM書き込みキュー
- フォーカス操作中の誤入力を避ける、明示的な「入力転送」トグル
- UAC音声のローカル再生（`AudioGraph`低遅延ループバック、ミュート切替付き）
- MP4録画（`MediaCapture`の録画API。Web版のWebMと異なり正式なMP4）
- クリップボード文字列送信（US配列前提のASCII→HID変換、押下50ms間隔）
- 登録ショートカット送信（Ctrl+Alt+Del、Win+Tab、Alt+Tab、Win+D、Win+L）
- マウスジグラー（15秒無操作で相対+10/+10→-10/-10、3秒間隔で判定）
- UVC/UAC/COMのContainer IDによる自動ペアリング（Web版のgroupIdより確実）
- 相対マウスのカーソルクリップ・非表示・解放ホットキー（映像クリックで取得、Ctrl+Alt+F12で解放）
- 映像回転（0/90/180/270°、絶対マウス座標も回転に追従）と表示倍率（50〜200%）
- 設定保存（`%LOCALAPPDATA%\NanoKvmUsb\settings.json`。デバイス、映像形式、マウスモード、回転、倍率、ジグラー、ミュート、言語、スクロール設定、ボーレート、カスタムショートカット）
- 仮想キーボードUI（75% US配列＋PrtSc/ナビゲーション/矢印＋音量キー。修飾キーはラッチ式）
- メディアキー（音量ミュート・上げ・下げ。Web版と同じくキーボード用HID usage 0x7F/0x80/0x81を通常キーレポートで送信）
- カスタムショートカット登録（ダイアログで実際にキーを押して記録、最大6キー、設定に永続化、メニューから削除可能）
- スクロール方向（標準／反転）とスクロール間隔（0〜300ms）の設定
- ボーレート設定（9,600〜115,200bps、次回接続時に適用）
- 多言語対応（自動／日本語／English。実行中に切替可能）
- 更新確認（GitHub Releasesの最新タグと比較し、ダウンロードページを開く）
- デバイス抜線検知（`DeviceWatcher`で一覧を自動更新し、接続中デバイスの取り外し時は安全に切断）
- 送信キューの上限（256件、あふれた場合は古いパケットを破棄）と切断時の待機Task完了保証
- `GET_INFO`の分割応答対応（パケット完成までの読み取りループ）
- x86、x64、ARM64を対象にしたMSIXプロジェクト＋非パッケージ自己完結publish

## 未実装

- 正式な署名／MSIX配布パイプライン（CIは未署名の自己完結publishをアーティファクトとして出力）
- アプリ内自動更新（現状は更新確認とブラウザ誘導まで）

## 開発環境

- Windows 10 1809以降またはWindows 11
- .NET 10 SDK
- Visual Studio 2026の「WinUI application development」ワークロード、または公式WinUI CLI環境
- 開発者モード

公式の一括セットアップを使う場合は、管理者PowerShellで以下を実行します。

```powershell
winget configure -f https://aka.ms/winui-config
```

## ビルドとテスト

リポジトリのルートから実行します。

```powershell
dotnet restore windows-native/NanoKvmUsb.Native.slnx
dotnet test windows-native/tests/NanoKvmUsb.Core.Tests/NanoKvmUsb.Core.Tests.csproj -c Release
dotnet build windows-native/tools/NanoKvmUsb.App.CompileCheck/NanoKvmUsb.App.CompileCheck.csproj -c Release
dotnet build windows-native/src/NanoKvmUsb.App/NanoKvmUsb.App.csproj -c Debug -p:Platform=x64
dotnet run --project windows-native/src/NanoKvmUsb.App/NanoKvmUsb.App.csproj -p:Platform=x64
```

配布用の自己完結ビルド（Windows App SDKランタイム同梱、インストール不要）は次で作成できます。

```powershell
dotnet publish windows-native/src/NanoKvmUsb.App/NanoKvmUsb.App.csproj `
  -c Release -r win-x64 -p:Platform=x64 `
  -p:WindowsPackageType=None -p:WindowsAppSDKSelfContained=true `
  -p:PublishReadyToRun=false -p:DebugType=None -p:DebugSymbols=false `
  --self-contained true -o artifacts/publish-win-x64
```

CI artifact pruning keeps the required Windows App SDK/.NET DLLs, then removes PDB files and WinUI language resource directories other than ja-JP/en-us after publish. Use `-p:PublishReadyToRun=true` when startup speed is more important than artifact size.

クラッシュ時は`%LOCALAPPDATA%\NanoKvmUsb\crash.log`に例外が記録されます。

## 実機検証

1. NanoKVM-USBをUSB 3.xポートへ接続する。
2. HDMI入力を接続する。
3. アプリを起動し、UVC映像デバイスとCOMポートが自動選択されることを確認する（同一USBコンテナのペアリング）。
4. 「接続」を押し、映像が表示され、HDMI音声がPC側で再生されることを確認する。
5. 対応形式から1080p60を選び、実際の表示と安定性を確認する。
6. 「入力転送」を有効化し、絶対マウスとキーボードを確認する。
7. 相対マウスモードで映像をクリックしてカーソルが固定・非表示になり、Ctrl+Alt+F12で解放されることを確認する。
8. 「クリップボード送信」「ショートカット」「仮想キーボード」「録画」「マウスジグラー」を順に確認する。
9. ショートカットメニューの「ショートカットを登録...」で任意のキー組み合わせを記録し、送信できることを確認する。
10. 設定メニューでスクロール方向・間隔、言語切替（日本語⇔English）が反映されることを確認する。
11. USB抜線後にエラーが表示され、アプリが終了しないこと、一覧が自動更新されることを確認する。

計測時はElectron版と同じPC、同じUSBポート、同じ解像度で、次を比較してください。

- HDMI入力から画面表示までの遅延
- キー押下／マウス移動からターゲット反映までの遅延
- CPU、GPU、メモリ使用量
- 30分以上の1080p60連続表示
- 4K対応モデルでは4K30／4K60の列挙と連続表示

## 構成

- `src/NanoKvmUsb.Core`: OS非依存のパケット、HIDレポート、スキャンコード変換
- `src/NanoKvmUsb.App`: WinUI、MediaCapture、COM、Raw Input
- `tests/NanoKvmUsb.Core.Tests`: プロトコルと入力レポートの単体テスト

このプロジェクトは元リポジトリと同じGPL-3.0の下で扱います。
