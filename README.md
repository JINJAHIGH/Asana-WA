# Asana-WA 0.1.0（試作中・未リリース）

Asana Web版を専用ウィンドウで使うための非公式Windowsクライアントの試作です。Asana公式製品ではなく、Asana社による承認・提携を意味しません。

**現時点では完成品のEXEはありません。** 同一ウィンドウ内のタブを必須とし、通常Edgeの画面をそのまま採用せず、新規依存も追加しない方針で検証しています。要件を満たす方式が確立するまで配布版を確定しない、という利用者の追加指示に従っています。

## 現在あるもの

- Potion/VBA2SRCと共通の水中描画を再利用した起動演出。表示名・メッセージ・アクセントを変更し、帰属表示を保持。
- EdgeのウィンドウをWinForms内に取り込む開発用試作。製品のタブ実装ではなく、入力・描画・終了を調べるためのコード。
- 業務データを含まない通常リンク・JavaScriptボタン・入力欄の試験ページ。
- [方式検討](docs/architecture.md)、[試験記録](docs/verification.md)。

## 動作対象と開発環境

製品の予定対象はWindows 10/11と既存Microsoft Edge。追加ランタイムの導入や管理者権限、設定編集を利用者に要求しない計画です。実機試験はWindows 11 Enterprise x64で実施しています。

現在の試作の開発・生成にはPython 3.12とWindows PowerShell 5.1/.NET Frameworkを使用します。新しい外部依存は導入していません。WebView2等は追加していません。

## 演出のプレビュー

`scripts/preview-animation.bat` をダブルクリックします。本体EXEのビルド、Edgeの起動、Asanaへのアクセスはありません。Escまたは×で閉じます。本番用CMDの生成と同じC#描画コードを使用します。

本番の起動予定名は`dist/Asana-WebApp_START.cmd`と`dist/Asana-WebApp.exe`ですが、現段階では配布しません。`python -m asana_webapp.release` はランチャーだけを生成する開発用処理であり、製品を完成させるビルドではありません。

## タブの状態

| 操作 | 現状 |
| --- | --- |
| Asana専用外観 | Edgeアプリモードで表示可能 |
| 中クリックで同じ専用ウィンドウの背面タブ | 未達。アプリモードでは通常Edge側へ出る |
| ＋/Ctrl+T、タブ切替・状態保持・閉鎖 | 製品として未実装 |
| 最後のタブで本体・補助処理終了 | 製品として未検証 |
| 右クリック・IME・コピー等 | Asana画面を改変しない方針。試作内での保証は未確認 |

## アイコン

[公式ガイドライン](https://asana.com/brand)で自作アイコンへの素材利用が制限されており、今回の埋め込みとGit再配布の許諾を確認できませんでした。利用者の追加指示で、ローカルのランチャープレビューには公式ロゴを追加しました。素材と素材入りCMDはGit対象外のbuild内に置き、配布物にはまだ含めません。類似ロゴは生成しません。[出典と差し替え箇所](assets/README.md)を参照してください。

## テスト

```powershell
python -m unittest discover -s tests -v
powershell -NoProfile -File scripts/test-renderer.ps1
powershell -NoProfile -File scripts/test-launcher.ps1
```

実DPI、複数モニター、VDI、UNC、認証・業務操作の検証は別途必要です。試作を製品として配布しないでください。
