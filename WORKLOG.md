# 作業履歴

この文書は、NanoKVM-USBをElectron/WebアプリではなくWindowsネイティブアプリとして再実装する検討と、技術プレビュー実装の履歴です。

## 2026-07-29 (3): 残機能の実装完了・初回起動クラッシュ修正・配布ビルド整備

「Web/Electron版を置き換える純Windowsアプリ」を目標に、残っていた機能と堅牢性の課題をすべて実装した。

### 実装した機能

- **仮想キーボードUI** (`Controls/VirtualKeyboardView.cs`): 75% US配列＋PrtSc/ScrLk/Pause、Ins/Del/Home/End/PgUp/PgDn、矢印キー、音量キー。XAMLペアを持たない純コードのUserControlとして実装し、CompileCheckでも同一ソースを検証できるようにした。修飾キーはWeb版同様のラッチ式（次の通常キーと同時送信、再タップで修飾キー単体送信）。
- **メディアキー**: Web版のKeycodeMapと同じく、音量ミュート/上げ/下げをキーボードusage 0x7F/0x80/0x81として通常キーレポートで送信（`SEND_KB_MEDIA_DATA 0x03`のペイロード仕様が不明なため、Web版と同じ経路を採用）。
- **カスタムショートカット登録**: `ContentDialog`の`PreviewKeyDown`からスキャンコードを`WindowsScanCodeMap`で変換して最大6キーを記録。記録中はRaw Input転送を一時停止。`settings.json`に永続化し、メニューから削除も可能。
- **スクロール設定**: 方向（標準/反転）と間隔（0〜300ms）を設定フライアウトに追加し、`InputForwarder.ScrollDirection`/`WheelIntervalMs`で相対・絶対両モードに適用。この際、絶対マウスのホイール符号が相対マウスおよびWeb版と逆だった問題を修正（上スクロール=+1に統一）。
- **ボーレート設定**: 9,600〜115,200bpsを選択可能（次回接続時に適用）。
- **多言語対応** (`Services/Loc.cs`): resw/PRIに依存しない`Loc.T(ja, en)`方式で全UI文字列を日英対応。自動（OS言語）／日本語／Englishを実行中に切替可能。
- **更新確認** (`Services/UpdateChecker.cs`): GitHub Releasesの最新タグを取得して現行バージョンと比較し、新版があればダウンロードページを開く。
- **デバイス抜線検知** (`Services/DeviceHotplugWatcher.cs`): UVC/シリアルの`DeviceWatcher`で追加・削除を監視。未接続時は一覧を自動更新（500msデバウンス）、接続中デバイスの取り外し時は安全に切断してエラー表示。
- **シリアル送信の堅牢化**: 送信キューを上限256の`BoundedChannel`（DropOldest＋破棄時のTaskキャンセル）に変更し、writer終了時に残存キューを全てキャンセルして待機Taskの取り残しを解消。
- **GET_INFOの分割応答対応**: パケットが完成するまで読み取りをループし、ヘッダ前のゴミバイトやチェックサム不一致フレームをスキップ。

### 初回起動クラッシュの修正（重要）

自己完結publishした実行ファイルが起動直後に0xc000027b（`Microsoft.UI.Xaml.dll`内のstowed exception、E_UNEXPECTED）で必ずクラッシュした。今回が初の実行検証だったため既存問題として顕在化。調査の結果、`dotnet publish`（非パッケージ）出力に`Assets`フォルダがコピーされず、`MainWindow.xaml`の`ImageIconSource`（`ms-appx:///Assets/AppIcon.ico`）のネイティブ画像読み込みが失敗することが原因だった。

- csprojの`Content`項目へ`CopyToOutputDirectory="PreserveNewest"`を追加
- `AppWindow.SetIcon`を`AppContext.BaseDirectory`基準の絶対パス＋存在チェックに変更
- `App.xaml.cs`にXAML/AppDomain/TaskSchedulerの例外を`%LOCALAPPDATA%\NanoKvmUsb\crash.log`へ記録するグローバルハンドラを追加（今後の実機デバッグ用）

修正後、publish版が起動して安定稼働することを確認した。

### 配布・CI

- CIワークフローにCompileCheckステップと、自己完結（Windows App SDK同梱）のwin-x64 publish＋アーティファクトアップロードを追加。
- ルート`.gitignore`に`artifacts/`を追加。
- 正式署名付きMSIX配布は未着手（署名証明書が必要なため）。アプリ内自動更新の代わりに更新確認＋ブラウザ誘導を実装。

### 検証結果

- Core単体テスト: 30件すべて成功
- CompileCheck（Controlsを含む全アプリC#）: 警告0、エラー0
- WinUI 3 x64 Debugビルド: 警告0、エラー0
- 自己完結publish（win-x64）: 成功、起動スモークテスト（15秒）通過

実機（NanoKVM-USB本体）を使った映像・入力・音声の検証は引き続き未実施で、READMEの実機検証手順に従った確認が次の作業。

## 2026-07-29 (2): Web/Electron版の未移植機能をネイティブ版へ移植

### 実装した機能

Web版(`browser`)とElectron版(`desktop`)の該当実装を解析し、以下をC#/WinUI 3へ移植した。

| 機能 | 実装 | 備考 |
|---|---|---|
| UAC音声再生 | `Services/AudioPlaybackService.cs` | `AudioGraph`低遅延ループバック（UACキャプチャ→既定出力）。ミュートは入力ノードのゲイン0で実現 |
| UVC/UAC/COM自動ペアリング | `Services/DeviceEnumerationService.cs` | `System.Devices.ContainerId`で同一USB筐体を判定。Web版のgroupId（映像↔音声のみ）より確実で、COMポートも自動選択できる |
| クリップボード文字列送信 | `Core/Input/AsciiKeyMap.cs` + `Services/KeyboardMacroSender.cs` | US配列前提のASCII→HID変換。押下→50ms→解放（Web版と同じ間隔）。CRLFはEnter1回に正規化 |
| 登録ショートカット | `Services/KeyboardMacroSender.cs` | Ctrl+Alt+Del、Win+Tab、Alt+Tab、Win+D、Win+L。Web版と同様に順次押下→一括解放 |
| マウスジグラー | `Services/MouseJiggler.cs` | 15秒無操作で相対+10/+10→-10/-10、3秒間隔判定（Web版と同値）。Web版に存在した「キーボードコマンドで送ってしまうバグ」は踏襲せず修正 |
| MP4録画 | `CaptureService.StartRecordingAsync` | `PrepareLowLagRecordToStorageFileAsync`による正式なMP4。Web版は実際にはWebM録画だった。UACが見つかれば音声込み |
| 映像回転・表示倍率 | `CaptureService.SetRotation` + `ScaleTransform` | 回転は`MediaPlaybackSession.PlaybackRotation`。絶対マウスの座標変換も回転に追従（90/270°時はレターボックス比も入替） |
| 相対マウスのカーソル固定・非表示・解放 | `MainPage` + `NativeMethods`（`ClipCursor`/`ShowCursor`） | 映像クリックで取得、Ctrl+Alt+F12で解放（`InputForwarder`がホットキーを検出しターゲットへは転送しない）。Web版のpointer lock+Escに相当 |
| 設定保存 | `Services/SettingsService.cs` | `%LOCALAPPDATA%\NanoKvmUsb\settings.json`。デバイスID、COMポート、映像形式、マウスモード、回転、倍率、ジグラー、ミュートを保存し起動時に復元 |

補助的な変更:

- `HidKeyboardReport.Modifiers`を公開（解放ホットキー判定用）
- `InputForwarder`に`Activity`（ジグラーのアイドル判定リセット）と`CaptureReleaseRequested`イベントを追加
- `CaptureService`のキャプチャ失敗を`Faulted`イベントとしてUIに通知（従来はデバッグ出力のみ）
- 相対マウスは「ホバーで転送」から「クリックで取得」に変更（Web版のpointer lockと同じ操作感）
- `SerialPortBox`はポート名のみの文字列からデバイス名付きの`SerialPortDescriptor`に変更

### 見送った機能と理由

- 仮想キーボードUI: 画面キーボードのXAML実装が大きく、物理キーボード転送で代替可能なため後続作業とする
- メディアキー: `SEND_KB_MEDIA_DATA (0x03)`のペイロード仕様がWeb/Electron版のコードにも存在せず（enumのみ）、実機仕様が不明なため保留
- 多言語対応: UIは日本語のみ。`resw`ベースの多言語化は配布段階で対応
- 自動更新・正式署名: MSIX配布基盤が必要なため対象外

### 検証結果（Windows 11 x64、.NET SDK 10.0.301）

- Core単体テスト: 30件すべて成功（`AsciiKeyMap`の23件を追加）
- アプリ側C# compile check: warning 0件、error 0件
- WinUI 3 x64 Debugビルド: warning 0件、error 0件
- NanoKVM-USB実機での動作確認は未実施（音声、録画、ペアリング、相対マウス取得は実機確認が必要）

## 2026-07-29: リポジトリ解析とWindowsネイティブ版の初期実装

### 開始時点

- 対象: `YosAwed/NanoKVM-USB`
- ローカル配置先: `/Users/awed/Documents/NanoKVM-USB`
- 解析開始時のコミット: `1d1dd5e`
- 既存クライアントはElectron/Reactベースで、映像はUVC、音声はUAC、入力制御はCOMポートを使用している。

### 解析結果と方針

Windowsネイティブアプリへの置き換えは可能と判断した。NanoKVM-USB側が標準のUSB Video Class/Audio Classデバイスとシリアルポートを公開しているため、ブラウザやElectronに依存せずWindows APIから直接利用できる。

初期実装にはC#、.NET 10、WinUI 3を採用した。主な対応関係は次のとおり。

| 機能 | 既存実装 | ネイティブ版 |
|---|---|---|
| UI | React/Electron | WinUI 3 |
| HDMI映像 | Web系映像API | `MediaCapture` / `MediaPlayer` |
| キーボード・マウス取得 | Electron/ブラウザイベント | Win32 Raw Input |
| デバイス制御 | Node.js serialport | `System.IO.Ports` |
| 配布 | Electronパッケージ | MSIX |

### 追加した構成

ネイティブ版は [`windows-native`](windows-native/README.md) に追加した。

- `src/NanoKvmUsb.Core`
  - NanoKVMコマンドパケットのエンコード／デコード
  - USB HID boot keyboard reportの生成
  - 絶対／相対mouse reportの生成
  - Windows scan codeからUSB HID usageへの変換
- `src/NanoKvmUsb.App`
  - WinUI 3 UI
  - UVCデバイスと映像形式の列挙、プレビュー
  - COMポート接続と直列化した送信キュー
  - Raw Inputによるキーボード／マウス取得
  - 明示的に有効化する入力転送
- `tests/NanoKvmUsb.Core.Tests`
  - パケットとHID reportの単体テスト
- `tools/NanoKvmUsb.App.CompileCheck`
  - macOS上でもアプリ側C#コードを検査するためのコンパイル用プロジェクト
- `.github/workflows/native-windows.yml`
  - Windows上でrestore、test、x64 buildを行うCI定義

### プロトコル上の対応

- COMポート既定値: 57,600bps、8N1、flow controlなし
- 使用コマンド:
  - `GET_INFO` (`0x01`)
  - `SEND_KB_GENERAL_DATA` (`0x02`)
  - `SEND_MS_ABS_DATA` (`0x04`)
  - `SEND_MS_REL_DATA` (`0x05`)
- 既存TypeScript実装で確認したチェックサム範囲のずれを、ネイティブ版ではパケット先頭からpayload末尾までの8-bit加算として修正した。
- 57,600bpsの帯域を超えないよう、マウス移動を4ms単位で集約する。

詳細は [`windows-native/docs/PROTOCOL.md`](windows-native/docs/PROTOCOL.md) を参照。

### 検証結果

macOS上で.NET 10 SDKを一時配置し、次を確認した。

- Core単体テスト: 7件すべて成功、失敗0件
- アプリ側C# compile check: warning 0件、error 0件
- XAMLとMSIX manifest: XML構文チェック成功
- `git diff --check`: whitespace errorなし

WinUI本体の最終ビルドはWindows専用の`XamlCompiler.exe`を必要とするため、macOSでは完了できない。これはソースエラーではなく実行環境の制約であり、Windows CIと実機での確認を残している。

### 現在の制約

- Windows上でのWinUI/MSIX最終ビルドは未実施
- NanoKVM-USB実機を使った映像、COM通信、入力転送の動作確認は未実施
- UAC音声、録画、クリップボード送信、仮想キーボード、ショートカット、マウスジグラーは未実装
- UVC/UAC/COMのContainer IDによる自動ペアリングは未実装
- 相対マウス用のカーソル固定、非表示、解放ホットキーは未実装
- 設定保存、自動更新、正式署名、配布パイプラインは未実装

### 次に行う作業

1. Windows 11 x64環境でsolutionのrestore、test、buildを実行する。
2. NanoKVM-USB実機を接続し、1080p60の映像表示とCOM接続を確認する。
3. キーボード、絶対マウス、相対マウスの順に入力転送を検証する。
4. USB抜線／再接続、30分以上の連続表示、CPU/GPU/メモリ使用量を確認する。
5. Electron版と映像遅延・入力遅延・リソース使用量を同条件で比較する。
6. 実機結果を反映して音声、録画、設定保存などの機能を段階的に追加する。

### Windowsでの再開コマンド

リポジトリのルートから実行する。

```powershell
dotnet restore windows-native/NanoKvmUsb.Native.slnx
dotnet test windows-native/tests/NanoKvmUsb.Core.Tests/NanoKvmUsb.Core.Tests.csproj -c Release
dotnet build windows-native/tools/NanoKvmUsb.App.CompileCheck/NanoKvmUsb.App.CompileCheck.csproj -c Release
dotnet build windows-native/src/NanoKvmUsb.App/NanoKvmUsb.App.csproj -c Debug -p:Platform=x64
dotnet run --project windows-native/src/NanoKvmUsb.App/NanoKvmUsb.App.csproj -p:Platform=x64
```

### Git状態

この記録作成時点では、ルートREADMEの更新、Windows CI、`windows-native`一式、およびこの作業履歴は未コミットである。既存ファイルの変更を保持したまま、コミット／pushは明示的な依頼を受けてから行う。
