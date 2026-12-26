# 構成と判断

## 採用方式

利用者の追加許可に基づき、WinForms＋Microsoft WebView2を採用した。通常Edgeウィンドウは製品画面として使用しない。タブごとにWebView2を保持し、同じEnvironment/Profileを使用する。NewWindowRequestedをGetDeferralで待機し、未ナビゲートの新規WebViewをNewWindowへ渡す。URLを取り出して別途Navigateする二重起動は行わない。ページのDOM/CSSは変更しない。

旧検討のEdgeアプリモードは同一ウィンドウ内の中クリックタブを満たさず、Win32 SetParent試作は入力・フォーカス・描画の問題があり不採用。以前の試作スクリプトは履歴資料であり、配布版では使わない。

## プロセス・終了・常駐

PyInstaller onefile/windowedのPython起動部が、同梱のC# WinFormsホストを起動して待機する。ホストにはWebView2のCore/WinForms/Loader DLLがリソースとして含まれる。管理DLLはメモリから解決し、ネイティブLoaderはPythonが管理する一時フォルダへ展開する。ホスト終了後に起動部が片付けて終了する。

最新仕様では×・Alt+F4・最終タブ終了はHideとし、最後のタブを通知元として保持する。NotifyIconの表示・再表示・終了メニューはPotionと同じWinForms技術を利用した新規実装。明示的な「終了」だけが各WebViewをDisposeし、トレイ・タイマー・本体を終了させる。WebView2のブラウザ終了はUIホストの終了と混同せず、試験では別途PIDを確認する。msedge.exeやmsedgewebview2.exeの一括終了はしない。

閉じる際にはabout:blankへの通常ナビゲーションでbeforeunloadを通し、キャンセル時はページを保持する。応答しない場合は強制破棄せず終了を中止する。ウィンドウを隠す操作ではナビゲーションしない。ブラウザプロセス故障時はページ復旧を案内する。

名前付きMutex/Eventで同じアプリの二重常駐を防ぎ、再実行は既存画面を表示する。非表示のタブもWebViewをサスペンドせず保持する。

## 通知の受信と表示

`AppSession` は全ウィンドウで1つの `NotificationBridge` を共有する。右上「⋯」と通知領域の両方に同じ通知メニューを設ける。`NotifyIcon` は常駐とメニューを担当し、Windowsへの表示要求は `WindowsToasts.cs` からWinRTの [ToastNotification](https://learn.microsoft.com/ja-jp/uwp/api/windows.ui.notifications.toastnotification) を使って送る。

### Web通知

[WebView2の通知API](https://learn.microsoft.com/en-us/microsoft-edge/webview2/concepts/overview-features-apis#web-notification-handling) の対象は非永続通知で、[Web Pushは未実装](https://learn.microsoft.com/ja-jp/microsoft-edge/webview2/concepts/browser-features#web-platform-features)。変更前の実機試験では、メンション2件がAsanaの受信トレイと公式版のWindows通知に届いた。Asana-WAのタブ名には新着マークが付き、`NotificationReceived` は0件だった。Windowsの表示処理だけでは個別通知を再現できない。

1. 通知権限の要求元と最上位ページの両方を確認する。通常版は `https://app.asana.com`、試験版はローカルに割り当てた `https://tests.asana-wa.invalid` に限定する。既定以外のポートとユーザー情報付きURLは拒否する。通常版は利用者が許可したときにアプリ専用プロファイルへ許可を保存する。
2. `NotificationReceived` で `Handled` を設定し、送信元と現在のページが許可対象の場合だけ処理する。通知オブジェクトとタブを保持し、表示完了を待つための保留は行わない。同じ空でない `Tag` の通知は置き換える。`ShouldRenotify` が偽の置き換えでは音とバナーを抑える。`IsSilent` で消音し、`RequiresInteraction` では閉じるボタン付きのリマインダーを指定する。
3. Windowsへの送信成功時に `ReportShown` を呼ぶ。これはバナーを目視できたことを保証しない。クリック時は `BrowserTab.Owner` から移動後のウィンドウとタブを表示し、`ReportClicked` を呼んでページの処理に渡す。表示報告済みの通知を閉じたときは `ReportClosed` を呼ぶ。ページ側の `CloseRequested` には終了を重ねて報告しない。

### 本文付き個別通知

「受信トレイの新着を本文付きで個別通知」は初期状態で無効。有効にすると `%LOCALAPPDATA%\Asana-WA\notify-stories.enabled` に `1` を保存し、無効にすると削除する。アカウント設定の変更や個別のAPIキー取得は行わない。

1. 開いているワークスペースごとに1つの `InboxReader` を共有する。ナビゲーションにある同一オリジンの受信トレイへのリンクを読み取り、ワークスペースが一致した場合に限り同じWebView2環境で非表示の受信トレイを開く。各ワークスペースの最後のタブを破棄するか、機能をオフにするか、アプリを終了すると対応するWebViewも破棄する。
2. ホストで約1.8秒ごとに [ExecuteScriptAsync](https://learn.microsoft.com/ja-jp/microsoft-edge/webview2/how-to/javascript) を実行し、`inbox.js` で表示済みの受信トレイの先頭最大30行から投稿リンク、件名、説明、本文、時刻表示を読む。ページの書き換え・自動クリック・スクロール・定期再読み込みはしない。別ページへの移動、新規ウィンドウ、ダウンロードを許可しない。再接続時には初期表示から再開する。
3. `InboxDelta` はタスクIDやタイトルの一致と無関係に、投稿ごとのパスを識別子とする。初回は記録だけ行う。前に見た行よりも前に追加された新しい投稿を古い順に送り、表示の並び替えや重複を除外する。既知の行がない場合は、直近の投稿と時刻表示で確認できた場合だけ通知する。識別子の履歴は各受信トレイ直近4,096件までをメモリに保持する。
4. 新着マークが付いたままでも新しい投稿ごとに通知する。受信トレイと表示タブの両方でマークが確認できない場合は、各投稿を最大6秒待ってから取り下げる。サイレント時の抑制はAsanaのタイトル表示に依存する。通知前とクリック時に対象の受信トレイを再確認し、同一のワークスペースと受信トレイに属する数字だけのタスクID・投稿IDのパスに限定する。クリック時は既存の該当タブを優先し、見つからなければ新しいタブを開く。

Asanaの画面構成やURL形式の変更、受信トレイの並び順、グループ化、非表示ページの更新遅延に依存する。公式のイベント配信と同じ網羅性は保証しない。タスク名や本文はWindowsへ渡される。アプリ自身は内容をログやファイルに保存しない。WebView2の通常のキャッシュとWindows通知履歴はそれぞれの管理下にある。

### 新着マークによる補助通知

「受信トレイの新着マークを通知」は初期状態で無効。利用者が有効にすると `%LOCALAPPDATA%\Asana-WA\notify-unread.enabled` に `1` を保存し、無効にすると削除する。試験版はこの設定を読み書きしない。Asanaのブラウザー通知の種類別設定とは独立しており、本文や対象タスクのURLは取得しない。

`DocumentTitleChanged` でタイトル先頭の「● 」を調べる。文書やワークスペースが切り替わった後、最初の有効なタイトルから5秒間は初期状態を記録する。同じワークスペースのタブのうち最初のマークが付いたとき、2.5秒後にもマークがあれば定型通知を送る。タブを閉じても同じワークスペースの別タブにマークがあればそちらに引き継ぐ。Web通知を受けたら同じワークスペースで待機中または表示中の補助通知を取り消し、6秒間は新たな補助通知を抑える。そのワークスペースの全タブからマークが消えるまで次の新着は検出しない。ワークスペースを特定できないパスはまとめて扱う。Asana側がタイトルの表現を変えた場合は検出できない。

本文付き通知も有効なときは、定型通知の待ち時間を9.5秒に延ばし、同じワークスペースの個別通知が届けば定型通知を取り消す。新着マーク通知をクリックすると、同じページで表示されている受信トレイのリンク先を読み取る。送信元と同じワークスペース、HTTPS、既定ポート、数字のIDだけを持つ受信トレイURLを検証し、既存の該当タブを表示するか新規タブで開く。読み取り時にページが変わった場合やリンク形式が合わない場合は元のタブを表示する。

### Windowsへの登録と保持期間

通知機能の初回使用時に `HKCU\Software\Classes\AppUserModelId\AsanaWA.Desktop` に表示名、アイコンのパス、クリック処理用のCOMクラスIDを登録する。`Icon.ToBitmap()` での再変換を避け、埋め込んだ通知用PNGをそのまま `%LOCALAPPDATA%\Asana-WA\Notifications\app.notification-color.png` に保存する。以前の画像のキャッシュを避けるため、アプリIDを維持して参照先を変更した。

通知センターで単色の赤いマークが青緑に反転する現象への対策として、通知用PNGの外周8pxの完全に透明な箇所に、ごく薄い白と黒を配置する。配布EXEの128pxアイコンにあるマークの色・形・透過度を保ち、縮小後にも明暗の両方が残るようにする。[同様の現象の報告](https://github.com/CommunityToolkit/WindowsCommunityToolkit/discussions/4723)と[低い不透明度の縁を使う回避例](https://stackoverflow.com/questions/74197971/windows-toast-notification-application-icon-colors-inverted)を参考にした。Windowsやテーマによって実際の描画は変わり得る。

通常版では終了後もこの登録とアイコンを残す。試験版は別のIDと保存先を使い、終了時に削除する。COMの受付は起動中に限り、一時展開した実行ファイルを自動起動用に登録しない。Asanaの通知設定やWindowsの通知許可・応答不可モードは変更しない。

通知の起動引数はランダムな16桁の識別子だけとし、処理済みのクリックや未知の識別子は無視する。アプリが同時に管理する通知は最大64件、有効期限は72時間。バナーの時間切れ後も通知センターからクリックできるように保持する。タブの終了、別文書への遷移、ページの異常終了時にはそのタブの通知を削除し、アプリ終了時には残りの通知を削除する。通知本文はWindowsに渡すため通知センターに残ることがある。アプリ独自の通知履歴や本文ログは作成しない。

## 依存関係・帰属

| 技術 | 使用箇所・参照 |
|---|---|
| Python標準ライブラリ | 起動待機、固定SDKの取得・検証、ビルド。Potion/pdftosvgの構成を参考に新規実装 |
| PyInstaller 6.22.3 | Potionのビルド構成を参考にonefile/windowed配布。ビルド依存はrequirements-build.txtで固定 |
| C# Add-Type / WinForms / System.Drawing / Win32 | タブUI・通知領域・描画・DPI。PotionのMITライセンスを保持 |
| Windows Runtime（WinRT） / COM | Windows標準の通知とクリック処理。ビルド時にWindows付属のWinMetadataを参照 |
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
