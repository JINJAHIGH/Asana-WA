# Asana-WA 作業指示

## 最新の合意

- v0.1.0は未完成。利用者は通常Edgeウィンドウをそのまま使う案を不採用とした。
- WebView2の使用は利用者が許可済み。PCにあるRuntimeを使用し、SDKの必要なDLLをEXEに同梱した独自タブUIを実装する。まず中クリックと最終タブ終了を試験する。
- GitへのPushは利用者の最新指示で許可。実装・ビルド・試験後、配布物を含めて既存originへ通常Pushする。
- 最新仕様: ウィンドウの×・最後のタブを閉じた場合は通知領域に常駐し、WebViewを維持する。通知領域メニュー「終了」で完全終了。Ctrl+T/Ctrl+NはAsanaの新規タブ。常駐とデスクトップ通知は利用者が明示許可。
- タブ要件を満たさない単一画面を完成品として扱わない。試作の成功、模擬試験、実機試験を区別する。
- 最新アイコンは利用者の添付マークを加工して各種アイコンとランチャーに適用する。旧公式ブランド素材は使用しない。素材の由来と編集方法をassets/README.mdに記録する。
- タブは添付のブラウザ風デザイン（グレー帯・選択タブは白い角丸・faviconなし・タブ内×・最後のタブの隣に＋）。ドラッグ並び替えと別ウィンドウへの切り離しを実装し、既存WebViewの状態を保持する。

## 技術と参考元

Python標準ライブラリ・ctypes、既存Edge、Windows PowerShell 5.1、C# Add-Type、WinForms、System.Drawing、Win32 API、CMD/BAT、PyInstallerの範囲を守る。
WebView2 SDKのみ追加を許可。Runtimeの自動インストール・同梱は行わない。Electron、Tauri、CEF、PyWebView、Qt、その他の新規外部依存、配布版のSelenium/Playwrightは導入しない。
リモートデバッグ、通信傍受、CORS/CSP無効化、拡張機能、プロファイル・実行ポリシーの変更を行わない。

Potion、pdftosvg、VBA2SRCは読み取り専用。VBA2SRCは演出の参考だけ。実設定・個人データをコピーしない。コード再利用前にライセンスを確認し、NOTICEを保持する。参考元のAGENTS.md固有のGit規則等は本リポジトリに転用しない。

## Context7

ライブラリ・SDK・API・CLI等の仕様に依存する実装はContext7で現在の資料を確認する。正確なID指定がなければresolve-library-idから始め、query-docsは概念ごとに行う。一般的なコード整理は対象外。

## 試作・試験

- `python -m unittest discover -s tests -v`
- `powershell -NoProfile -File scripts/test-renderer.ps1` は描画の模擬試験。実DPI試験ではない。
- `scripts/preview-animation.bat` は本体EXEのビルド、Edge起動、Asanaアクセスをしない。
- `scripts/prototype-tabs.ps1` は開発用の危険性評価用試作。業務ページには使わない。自分で起動して識別した試験ページのHWNDだけを渡す。タイトルやプロセス名だけで対象を決めない。
- 既存Edge/Potionを一括終了しない。試作の終了後は対象ウィンドウが復元されたか、補助プロセスが残っていないかを確認する。

## ビルド・Git

隔離`.venv-build`と固定依存でテスト→C#ホスト生成→PyInstaller onefile/windowed→ランチャー生成→起動確認を行う。ローカルの初版候補をdistへ生成してよい。利用者の最新指示によりGitへのPushを許可。
確定した配布物の`dist/Asana-WebApp.exe`、`dist/Asana-WebApp_START.cmd`、NOTICEは必ずGit追跡する。dist全体やEXE全体を除外しない。試作用EXEはbuild内だけに置き追跡しない。
build、仮想環境、ログ、キャッシュ、認証情報、個人設定は除外する。ユーザーが置いた未追跡の依頼書は無断で変更・追加しない。
自然な日本語でコミットする。既存originへ通常pushする。強制pushはしない。

ウィンドウ間のドラッグ移動・再結合に対応する。scripts/test-transfers.ps1は実WebView2と移動処理の直接呼び出しの統合試験であり、実際のドラッグ操作試験とは区別する。
