# 構成と判断

## 採用方式

利用者の追加許可に基づき、WinForms＋Microsoft WebView2を採用した。通常Edgeウィンドウは製品画面として使用しない。タブごとにWebView2を保持し、同じEnvironment/Profileを使用する。NewWindowRequestedをGetDeferralで待機し、未ナビゲートの新規WebViewをNewWindowへ渡す。URLを取り出して別途Navigateする二重起動は行わない。ページのDOM/CSSは変更しない。

旧検討のEdgeアプリモードは同一ウィンドウ内の中クリックタブを満たさず、Win32 SetParent試作は入力・フォーカス・描画の問題があり不採用。以前の試作スクリプトは履歴資料であり、配布版では使わない。

## プロセス・終了・常駐

PyInstaller onefile/windowedのPython起動部が、同梱のC# WinFormsホストを起動して待機する。ホストにはWebView2のCore/WinForms/Loader DLLがリソースとして含まれる。管理DLLはメモリから解決し、ネイティブLoaderはPythonが管理する一時フォルダへ展開する。ホスト終了後に起動部が片付けて終了する。

最新仕様では×・Alt+F4・最終タブ終了はHideとし、最後のタブを通知元として保持する。NotifyIconの表示・再表示・終了メニューはPotionと同じWinForms技術を利用した新規実装。明示的な「終了」だけが各WebViewをDisposeし、トレイ・タイマー・本体を終了させる。WebView2のブラウザ終了はUIホストの終了と混同せず、試験では別途PIDを確認する。msedge.exeやmsedgewebview2.exeの一括終了はしない。

閉じる際にはabout:blankへの通常ナビゲーションでbeforeunloadを通し、キャンセル時はページを保持する。応答しない場合は強制破棄せず終了を中止する。ウィンドウを隠す操作ではナビゲーションしない。ブラウザプロセス故障時はページ復旧を案内する。

名前付きMutex/Eventで同じアプリの二重常駐を防ぎ、再実行は既存画面を表示する。通知用のWebViewをサスペンドせず保持する。NotificationReceivedをHandledにし、NotifyIcon.ShowBalloonTipでWindowsへ通知を渡す。標準UIとの二重表示を避ける。BalloonTipShown/Clicked/ClosedをReportShown/Clicked/Closedに対応させ、ログは試験モードの状態イベントのみ（本文・タイトルなし）。未表示キューは最大32件で、抑制された通知を表示成功とは扱わない。Windows側のスケジューリングに従い、通知アクション・画像・永続Push等の完全互換は提供しない。通知許可はapp.asana.comに限り利用者に確認する。試験モードのみ架空のローカルHTTPSホストで合成通知を許可する。実Asanaの通知設定・Windows設定は書き換えない。

## 依存関係・帰属

| 技術 | 使用箇所・参照 |
|---|---|
| Python標準ライブラリ | 起動待機、固定SDKの取得・検証、ビルド。Potion/pdftosvgの構成を参考に新規実装 |
| PyInstaller 6.22.3 | Potionのビルド構成を参考にonefile/windowed配布。ビルド依存はrequirements-build.txtで固定 |
| C# Add-Type / WinForms / System.Drawing / Win32 | タブUI・通知領域・描画・DPI。PotionのMITライセンスを保持 |
| WebView2 SDK 1.0.4402.50 | 利用者が追加を明示許可。Microsoft公式NuGetから取得しSHA-256を固定。Runtimeは既存Evergreenのみ |
| PowerShell 5.1 / CMD | 起動演出・ビルド。実行ポリシーは変更しない |
| Potion/VBA2SRC共通描画 | 既存Launcher.csとanimation-NOTICE.txt。VBA2SRCは演出だけ参照 |

SDK出典: https://www.nuget.org/packages/Microsoft.Web.WebView2/1.0.4402.50

公式SDKの再配布条件はlicenses/WebView2-LICENSE.txt。EXEへのDLL同梱とともに配布する。Python・PyInstallerのライセンスもdist/licensesへ配置する。現行アイコンは利用者の添付画像を加工したもの（assets/README.md）。旧Asana公式素材は配布物・プレビューとも参照しない。

## セキュリティ・データ境界

通常Edgeの既定プロファイルは共有しない。新方式はWebView2がアプリ専用の保存先を管理する。認証情報の独自収集・コピー・ログ記録を行わない。外部ページの操作をローカルページから行う設計ではない。リモートデバッグ、通信傍受、CORS/CSP無効化、拡張機能、グローバル入力フック、管理ポリシー変更は使わない。実行時のSDK取得はない。

## タブデザイン・複数ウィンドウ

`TabHeader.cs` がWinForms Buttonを描画し、グレー帯、白い角丸の選択タブ、非選択タブの区切り、タブ内の×を構成する。faviconは取得・表示しない。＋はFlowLayoutPanel内で最後のタブに続ける。幅を縮めても収まらないときだけ横スクロール用の高さを確保する。

ドラッグはタブコントロール内のマウスイベントとCaptureだけを使い、イベント時点の座標からドロップ位置を求める。システム全体の入力フックは使わない。小さな移動はクリックとして扱い、Esc/キャプチャ喪失で解除する。左右移動と切り離しはタブの右クリックメニューからも可能。Webコンテンツ内のメニューには手を加えない。

`AppSession`（ApplicationContext）が全BrowserForm・共有Environment・単一のNotifyIcon・通知ブリッジ・二重起動イベントを管理する。切り離し時は同じWebView2コントロールとその子HWNDを別Formのcontentへ移す。Controllerやページは作り直さず、Navigateもしない。SDKのWinFormsコントロール自身の親管理を使用し、外部EdgeのHWNDをSetParentする旧試作とは異なる。非同期イベントはBrowserTab.Ownerを参照するため、移動後のリンク・通知・終了操作は新しいウィンドウに届く。

最後のタブを移動して空になった元ウィンドウは破棄する。ウィンドウが残る限りApplicationContextは継続する。各ウィンドウの×・最後のタブを閉じる操作は従来どおりその画面を隠して保持。「終了」は全ウィンドウのbeforeunloadを順に処理し、キャンセルがあればそこで停止する（すでに閉じたタブは復元しない）。切り離しと既存ウィンドウへの移動は共通のMoveTabToを使用する。

現在の資料: [WebView2 parent window](https://learn.microsoft.com/en-us/microsoft-edge/webview2/reference/win32/icorewebview2controller)、[WinFormsカスタム描画](https://learn.microsoft.com/en-us/dotnet/desktop/winforms/controls/custom-painting-drawing)。Context7で資料を確認し、WinFormsコントロール移動については入力保持と追加ナビゲーションなしを実機でも確認する。

## ウィンドウ間のタブ移動

ドラッグ中・ドロップ時にWindowFromPointとGetAncestor(GA_ROOT)で手前のウィンドウを調べ、AppSessionが保持するFormのHWNDと一致する場合だけ受け入れる。タイトル・プロセス名で識別しない。タブバー外・非表示・最小化・終了処理中は対象外。移動先に挿入位置を表示し、キャンセル時は全ウィンドウの表示を消す。

既存WebView2・見出し・ツールチップの所属とOwnerを変更する。移動先で選択し、元の選択タブを移した場合は隣を選択する。空になった元Formだけ閉じる。ページの再作成・再読込・Cookieコピーは行わない。追加依存はない。

参照: [WindowFromPoint](https://learn.microsoft.com/en-us/windows/win32/api/winuser/nf-winuser-windowfrompoint)、[GetAncestor](https://learn.microsoft.com/en-us/windows/win32/api/winuser/nf-winuser-getancestor)。
