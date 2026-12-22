# v0.1.0 方式検討

通常のEdgeウィンドウをそのまま使う案は、利用者の追加指示により採用しません。

## 検証した方式

- Edgeアプリモード: `--app=https://app.asana.com --no-first-run --no-default-browser-check` で専用の見た目にはなるが、Ctrl+Tで同じウィンドウにタブは作られない。
- 開発用 `tests/tabs.html` の通常リンクをアプリモードで中クリックすると、別の通常Edgeウィンドウに追加された。同一ウィンドウのタブ対応にはならない。
- `scripts/prototype-tabs.ps1`: WinFormsとSetParentによる試作。試験ウィンドウのハンドル、実行ファイルの絶対パス、試験専用タイトル、DPIの一致を確認する。既定プロファイルのEdgeを共有するため、DPIの異なるウィンドウの埋め込みは中止する。初回試作では表示が安定せず、製品への採用は未決定。
- 通常Edge標準タブ: 利用者が不採用としたため配布方式にしない。

新しい依存の採用は利用者に確認し、不許可となった。WebView2を追加しない。同一ウィンドウ内のタブは必須とし、既存技術の試作・調査段階を維持する。

## Potionのタブをそのまま転用できない理由

Potionは自作ページ・エディタを保持して切り替える構造であり、画面内のリンク処理も自分のコードで扱える。Asanaは別オリジンの外部サイトであり、ローカルHTMLのタブUIからそのDOM・リンクイベントを自由に読み書きできない。単にiframeを置くだけで要件を満たすとは仮定しない。
Asanaに対する匿名HTTP調査はHTTPErrorとなり、この調査ではframe-ancestors等の実際のレスポンスヘッダーを確定できなかった。「Asanaがiframeを拒否した実機試験に成功した」とは記載しない。

WindowsのSetParentは表示の親子関係を変更するAPIであり、ブラウザのリンク先を受け取るAPIではない。アプリモードを独自のTabControlへ埋め込んでも、中クリックの送り先問題は残る。通常Edgeのウィンドウごと埋め込む試作はネイティブタブを保持できるが、ツールバーの除去・フォーカス・DPI・終了を別途解決する必要がある。

最終試作はSetWindowPosの非同期フラグでレイアウトを更新し、ホストのAlt+F4時に試験Edgeをデスクトップへ戻す。これは製品の「最後のタブで終了」の実装ではない。配布版へ採用しない。

Microsoftはプロセスをまたぐ親子ウィンドウが入力キューを結合し、相互に認識していないウィンドウでの制御が難しくなると説明している。https://devblogs.microsoft.com/oldnewthing/20130412-00/?p=4683/

PWAのタイトルバー拡張はWebアプリ自身のmanifestと画面実装に依存する。Asanaのmanifestを本ツールで変更したり、応答を書き換えたりする案は採用しない。
https://learn.microsoft.com/en-us/microsoft-edge/progressive-web-apps-chromium/how-to/window-controls-overlay

旧IE系WebBrowserコントロールは採用しない。Asanaの公式対応ブラウザにInternet Explorerは含まれない。
https://help.asana.com/s/article/troubleshooting-browser-and-connectivity-issues

## 参考元

Potionのapp.py（Edge探索と起動）、desktop.py（名前付きイベント）、release.py（自己完結CMD）、native/PotionShell.cs（描画）、native/shell.ps1、scripts/build.py・build.ps1を読み取り専用で確認。
描画はPotionのMITライセンスと、その中のVBA2SRC/OpenAI Codex由来の帰属・Apache-2.0全文を保持して再利用。常駐・トレイは持ち込まない。
VBA2SRCのlauncher.ps1、gui/launcher.py、preview-animation.bat、launcher-notices.txt、docs/codex-recap-animation.mdは演出の参考。
pdftosvgのREADME、src/app.py、src/web/server.py、scripts/build.py・build.bat、packaging/pdftosvg.specは挙動と隔離ビルドの参考。ライセンスが確認できないコードの転載は行わない。

参考元の実設定・認証情報・個人データはコピーしない。

## 仕様参照

- https://learn.microsoft.com/en-us/windows/win32/api/winuser/nf-winuser-setparent
- https://learn.microsoft.com/en-us/windows/win32/hidpi/high-dpi-desktop-application-development-on-windows
- https://pyinstaller.org/en/stable/usage.html

Context7でPyInstaller、Win32、Edgeの資料を確認した。Edgeの資料からアプリモードのタブ仕様を確定できなかったため、実機試験を併用した。
