# DiffBeacon

WinMerge を基にした、ファイル・フォルダー比較アプリです。C# / .NET 11 / Avalonia への移植を進めています。**WinMerge の全機能との互換性はまだ完成していません。** 対応状況は[移行一覧](Docs/MIGRATION.md)を参照してください。

## 対応環境

Windows x64 / ARM64、macOS 14.0 以降（Apple Silicon）。macOS Intel は配布・検証の対象外です。

## ダウンロード

最新版のインストーラーです（署名付き。macOS は署名・公証済み）。

| 環境 | ダウンロード |
| --- | --- |
| Windows x64 | [DiffBeacon-win-Setup.exe](https://diffbeacon.kagayoi.com/DiffBeacon-win-Setup.exe) |
| Windows ARM64 | [DiffBeacon-win-arm64-Setup.exe](https://diffbeacon.kagayoi.com/DiffBeacon-win-arm64-Setup.exe) |
| macOS（Apple Silicon、14.0 以降） | [DiffBeacon-osx-arm64-Setup.pkg](https://diffbeacon.kagayoi.com/DiffBeacon-osx-arm64-Setup.pkg) |

## 入手と起動

版タグの push で、署名付きの `Setup.exe`（Windows x64 / ARM64）と、署名・公証済みの Mac 向け pkg を配信します。インストールした DiffBeacon は、ヘルプメニューの「更新を確認」から更新できます（起動時の自動確認はしません）。

開発中のビルドは、[GitHub Actions](https://github.com/1llum1n4t1s/DiffBeacon/actions) の成功した `.NET CI` のうち、全構成で検証した実行から `DiffBeacon-<RID>` を取得します。署名・公証のない検証用ビルドです。

- Windows：`win-x64` / `win-arm64` を展開し、同梱ファイルを一緒に置いたまま `DiffBeacon.exe` を起動します。
- macOS：`osx-arm64` 内の `DiffBeacon.app.tar.gz` を展開し、`DiffBeacon.app` を起動します。

## 基本の使い方

1. タブ上部の欄で左右（必要なら3番目も）のファイルかフォルダーを選び、「比較」を押します。
2. 差分へ移動し、左右へコピーするか、本文を直接編集します。編集すると自動で再比較します。
3. 編集した側を保存します。文字コードとBOMは読込み時のまま保ちます。

| 操作 | キー |
| --- | --- |
| 次／前の差分 | Alt+↓／Alt+↑（F7／Shift+F7） |
| 右／左へコピー | Alt+→／Alt+← |
| 再比較 | F5 |
| 検索／置換／移動 | Ctrl+F／Ctrl+H／Ctrl+G |
| 元に戻す／やり直し（全ペイン共有） | Ctrl+Z／Ctrl+Y |
| 新しいタブ／閉じる | Ctrl+N／Ctrl+W |

操作欄が隠れるときは縦にスクロールしてください。配色は「表示 > ダーク テーマ」で切り替えます。

### 本文の矩形選択と列の編集

Alt+ドラッグか Alt+Shift+矢印で矩形を選びます。「表示 > 上マージンを表示」で出る列ルーラーをドラッグすると、全行の同じ列を選びます。列は画面上の位置で決まります。

- コピー・切り取りは、各行の選んだ文字をその行の改行でつなぎます。差分表示のための空行は含みません。
- 文字入力・Tab・Delete・Backspace は各行の同じ列に作用します。行末より右への入力は空白で埋めます。切り取り・貼り付けを含め、1回の操作は1回の「元に戻す」で戻ります。
- このアプリで矩形コピー・切り取りした文字列は、列のまま貼り付けます。文書の末尾を超える分は行を足し、折りたたんだ行にかかる場合は貼り付けません。他のアプリの矩形形式には対応せず、その他の文字列は選んだ列を消して左上へそのまま貼ります。
- 矩形選択中の Enter・Shift+Enter・Shift+Tab は本文を変えず、状態欄に理由を表示します。

## できること

- **テキスト**：二者・三者比較、行内差分、空白・コメント・正規表現などの除外、置換フィルター。「行変換…」は比較キーだけを変え、原文を変えません（[式の書き方](Src/DiffBeacon.Core/README.md#一般行変換)）。
- **三者とマージ**：「マージ開始」で入力とは別に結果を作り、差分ごとに採用する側を選びます。祖先があれば自動マージも使えます。「中央の役割」を「比較対象」にすると中央も編集できます。
- **フォルダー**：再帰比較、`.flt` フィルター、列の設定、確認付きのコピー・移動とごみ箱への移動（[詳細](Docs/FOLDER-COPY.md)）。移動は同じボリューム内だけで、上書き・置換した移動先は戻せません。
- **バイナリ**：二者・三者の16進編集、検索・置換、範囲コピー。
- **画像**：二者・三者比較、重ね合わせ、ワイプ、矩形編集、別名保存。複数ページは閲覧・比較だけです（[詳細](Docs/IMAGE-VIEWER.md)）。
- **表（CSV / TSV）・JSON**：行合わせ、セル編集、セル範囲（行×列）のコピー・切り取り・削除・貼り付け（[詳細](Docs/TABLE-EDITOR.md#セル範囲の操作)）、JSON構造の正規化。
- **アーカイブ**：7z / RAR / ZIP / TAR系 / gzip / BZip2 / Z の比較と展開、RAR以外の作成・再梱包（暗号化なし）。内側のファイルも比較でき、内側のアーカイブも再梱包と全件展開ができます。圧縮を重ねた形式（TAR系を除く `zip.gz` など）の新規作成は未対応です。
- **XML / HTML / Web応答 / Office**：比較用テキストへの変換（[詳細](Src/DiffBeacon.Providers/README.md)）。

## 保存と共有

- **プロジェクト**：全タブの入力パスと設定を保存します。旧 `.WinMerge` も読めます。未保存の編集とマージの採用状態は含まれません。
- **アーカイブ内の編集**：元アーカイブへは書き戻さず、作業版として保持します。次回へ残すにはプロジェクトを保存し、JSONと `<JSONファイル名>.assets` を一緒に移動してください。この本文は、元が暗号化アーカイブでも暗号化されません。
- **レポート**：「ツール > レポートの生成」でHTMLを保存します。
- **包装**：「比較を包装…」で文書・レポート・パッチ・プロジェクトを1つのアーカイブにします。展開して `project.json` を開くと再開できます。「一時ZIPを作成してクリップボードへコピー」は保存先を選ばずにコピーします。この一時ZIPはウィンドウを閉じると削除します（異常終了した分は一時フォルダーに残ります）。

## コマンドライン

実行ファイルは Windows が `DiffBeacon.exe`、macOS が `DiffBeacon.app/Contents/MacOS/DiffBeacon` です。全オプションは `--help` で表示します。

```text
DiffBeacon --compare LEFT RIGHT
DiffBeacon --table LEFT RIGHT [--base BASE]
DiffBeacon --image LEFT [MIDDLE] RIGHT
DiffBeacon --word-diff LEFT RIGHT
DiffBeacon --archive-create SOURCE OUTPUT
DiffBeacon --archive-source-repack DESCRIPTOR OUTPUT [--output-gzip-name-code-page N] [--password-stdin]
DiffBeacon --archive-source-extract DESCRIPTOR NEW_DIR [--password-stdin]
DiffBeacon --report-project project.json report.html
DiffBeacon --package-project project.json comparison.zip --report --patch
```

`--archive-source-*` は、内側のアーカイブを指定するJSON（[書式](Src/DiffBeacon.Providers/README.md#明示した内包アーカイブの入力)）を `DESCRIPTOR` に渡します。

比較の終了コードは0が一致、1が差分・競合、2がエラーです。レポート生成は差分があっても成功なら0です。Windows の `DiffBeacon.exe` は GUI アプリなので、端末の `$?` に終了コードが返らないことがあります。`Start-Process -Wait -PassThru`（または `cmd /c start /wait`）で終了コードを受け取ってください。出力は親の端末へ表示され、リダイレクト・パイプも使えます。

## 制限と困ったとき

旧ActiveX / DLLプラグインは未対応です。ブラウザーの画面比較は移植の対象外です。変換した内容は元ファイルへ保存できません。

- **上限エラー**：既定の上限はテキスト64 MiB、バイナリ各16 MiB、画像各64 MiB・1600万ピクセルです。
- **保存できない**：読取り専用の指定・属性と書込み権限を確認し、入力パスを変えた場合は再比較してください。
- **文字化け**：BOMなしの文字コード推定は完全ではありません（[詳細](Src/DiffBeacon.Core/README.md#テキスト比較と保存)）。
- **アーカイブを開けない**：暗号化されていればパスワードを入力してください。分割アーカイブ、リンク、危険・重複した格納名は拒否します。

## 開発

ビルド・検証・発行は[開発手順](Docs/DEVELOPMENT.md)、作業規約は [AGENTS.md](AGENTS.md)、構造は [DESIGN.md](DESIGN.md)、変更履歴は [CHANGELOG.md](CHANGELOG.md) を参照してください。

## ライセンス

元となった [WinMerge](https://github.com/WinMerge/winmerge) と同じ [GNU GPL v2](LICENSE.md) に従い、元の著作権表記を保持しています。依存ライブラリは各パッケージのライセンスに従います。
