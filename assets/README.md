# アプリアイコン

現在の `asana.png` は、利用者が2026-12-23 JSTの依頼に添付し、加工・各種アイコンへの適用を指定した赤い6枚の花びら状のマークを、imagegenの組み込み画像編集で整えたものです。Asana公式ブランド素材を取得・加工したものではありません。利用者提供素材として扱い、第三者に対する商標権や独占的な権利を主張しません。利用者の最新指示により、配布物とともにGitへ登録・Pushします。

- 編集: 元画像の形・向き・赤系の配色を保ち、背景を透明化し輪郭を整える。
- 保存先: `assets/asana.png`。実行時に外部取得しない。
- 変換: `scripts/build-icons.ps1` がSystem.DrawingでICOへ変換。16/24/32/48/64/128/256pxのRGBA PNGフレームを収録する。
- 適用先: 配布EXE、内部C#ホスト、ウィンドウ、タスクバー、Alt+Tab、通知領域、起動演出と演出ウィンドウ。
- Windows通知のアプリ名の横には、配布EXEと同じ128pxマークを使う。通知センターでの色反転対策として、ビルド時に通知用PNGの外周8pxの完全に透明な部分だけに、上半分は白、下半分は黒を不透明度2/255で加える。元画像、ICO、マーク本体の画素は変えない。
- タブにはfaviconを表示しない。AsanaのWebコンテンツ内の画像やアイコンは変更しない。
- 元画像はラスター画像のため、公式SVGとしてのファイルは作らない。

編集に使用したプロンプト（組み込みimagegen、CLI/APIキー不使用）:

> Use case: background-extraction. Edit the supplied small red flower/sun mark into a crisp clean application icon on a truly transparent background. Preserve the exact six red teardrop petals arranged around the hollow center, their orientations, proportions and coral-red color. Remove the off-white textured background and raster noise. Smooth precise antialiased edges, flat clean fills, no outlines, no shadows, no text, no extra petals or dots. Square canvas, centered mark filling 85 percent of canvas, appropriate for Windows application icons. The source image is the edit target, preserve its identity.

以前の `build/brand/asana-official.png` は公式ブランド素材のローカル調査用であり、現行ランチャー・プレビュー・配布物では参照しない。公式素材の再配布許諾を取得したという意味ではない。

## 操作用アイコン

設定、閲覧履歴、テンプレート、メニュー、タブ操作のアイコンには、[Font Awesome Free 6.7.2](https://github.com/FortAwesome/Font-Awesome/tree/6.7.2/svgs) by [@fontawesome](https://fontawesome.com/) のSVGを使用しています。Copyright 2024 Fonticons, Inc. アイコンは [CC BY 4.0](https://creativecommons.org/licenses/by/4.0/) で提供されています。[配布元の利用条件](https://fontawesome.com/license/free) と [同梱ライセンス](../licenses/Font-Awesome-Free-LICENSE.txt) を参照してください。

- `assets/fontawesome-icons.json` の各 `source` は元の `svgs/` 以下のパスです。星の輪郭は regular、その他は solid から抽出しました。
- 元の輪郭を絶対座標の M、L、C、Z に統一し、円弧を3次ベジェ曲線に変換しました。`horizontal` と `insert` は時計回りに90度回転しています。表示時に各ボタンのサイズと色を適用します。
- JSONをEXEに埋め込み、WinFormsと設定用WebViewの両方から参照します。表示時の外部通信やフォントのインストールは不要です。EXEや通知のアプリマークは上記の赤いマークを維持します。
