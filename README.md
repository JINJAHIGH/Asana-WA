# Asana-WA 0.1.0（ローカル初版候補）

Asana Web版を独自タブUIで使う非公式Windowsクライアントです。Asana公式製品ではなく、承認・提携を意味しません。現在はローカル検証用です。GitへのPush・公開は保留しています。

## 動作環境・起動

Windows 10/11 x64、.NET Framework 4.8、インストール済みのMicrosoft WebView2 Evergreen Runtimeを使用します。Runtimeの追加インストール・同梱は行いません。通常のEdgeがあるだけでは十分とは限りません。利用PCへのPython・Node.js導入、管理者権限、設定ファイル編集は不要です。

`dist/Asana-WebApp_START.cmd` をダブルクリックします。同じフォルダの `Asana-WebApp.exe` を起動し、専用ウィンドウ表示で起動演出を閉じます。EXE単体でも起動できます。複数回起動した場合は既存画面を再表示します。

WebView2は通常Edgeとは別のアプリ用プロファイルです。初回はAsanaへのログインが必要です。以降のセッションはWebView2が `%LOCALAPPDATA%/Asana-WA/WebView2` に管理します。アプリは認証情報・Cookieを独自に取り出したりコピーしたりしません。

## 操作

| 操作 | 動作 |
|---|---|
| ＋、Ctrl+T、Ctrl+N | Asanaホームを新規タブで開く |
| リンクの中クリック、Ctrl+左クリック | 背面の新規タブへ。通常のリンクに対する操作 |
| Ctrl+Shift+左クリック | 前面の新規タブへ（修飾キーを受け取れた場合） |
| タブのクリック、Ctrl+Tab / Ctrl+Shift+Tab | タブ切替。WebViewを作り直さず状態を保持 |
| Ctrl+1～8 / Ctrl+9 | 指定位置 / 最後のタブ |
| タブの×・中クリック、Ctrl+W | 対象タブを閉じる。最後の1タブは保持したまま常駐 |
| ウィンドウの×、Alt+F4 | 画面を隠して通知領域に常駐。読み込み済みタブを保持 |
| 通知領域アイコンのクリック、ランチャーの再実行 | 画面を再表示 |
| 通知領域または右上「⋯」の「終了」 | 全タブを閉じ、本体・補助処理を終了 |
| Ctrl+R、F5 | 現在のタブを再読み込み |
| Alt+← / Alt+→ | 現在のタブの履歴を移動 |

右クリックメニュー、Asanaの画面・CSSは変更しません。リンクではないJavaScriptボタンをリンクに変換しません。Home上のタスク名ボタンは中クリックで開かないことを確認しています。通常リンクとJavaScript操作要素の結果は別に記録しています。

## バックグラウンド通知

画面を隠してもAsanaのWebViewを破棄・サスペンドせず、接続を維持します。Asana側のデスクトップ通知設定を有効にし、アプリ内の通知許可を利用者が選択してください。許可はWebView2のプロファイルに保存します。Windowsの通知設定・応答不可モード・社内ポリシーは変更しません。

WebView2で受信した非永続Web通知を、Windowsの通知領域からデスクトップへ表示します。通知のクリックで元のタブを表示します。通知内容はログや履歴に保存しません。Asanaのすべての通知経路（Service Worker/Pushを含む）や、スリープ・ネットワーク切断中の配信は保証しません。「終了」後は受信しません。実際のAsana通知の到着・Windows上の表示は、試験通知とは別に確認が必要です。

## ビルド

開発PCにPython 3.12 x64とWindows PowerShell 5.1が必要です。ルートの `ビルド実行.bat` を実行します。隔離 `.venv-build` に固定依存を入れ、テスト、SDK検証、C#ホスト生成、PyInstaller onefile/windowed、ランチャー生成を実施します。SDKのDLLは最終EXEの内部に含まれます。ビルド失敗時には停止し、古いdistを今回の成功物とは扱いません。

```
python scripts/build.py
python -m unittest discover -s tests -v
powershell -NoProfile -File scripts/test-renderer.ps1
powershell -NoProfile -File scripts/test-launcher.ps1
```

`scripts/preview-animation.bat` は本体のビルドやAsanaへのアクセスなしで本番と同じ描画を確認できます。`Asana-WebApp.exe --test-mode` は業務データなしの同梱試験ページを別プロファイルで開きます。

## 素材・制限

公式ロゴの再配布許諾が未確認のため、配布候補のEXEとCMDには同梱していません。ローカルの演出プレビューのみ公式素材を使用できます。Windowsの標準アイコンを使用しており、類似ロゴは生成しません。これは初版公開前の残件です。

実機試験と未検証事項は [docs/verification.md](docs/verification.md)、構成・依存関係は [docs/architecture.md](docs/architecture.md) を参照してください。別PC、実DPI変更、VDI、UNC、コメント内リンク、IME、ダウンロード等は検証範囲を確認してから利用してください。
