# DiffBeacon の設計

詳細は話題ごとに `Docs/design/` へ分け、この文書は要約と入口だけを持つ。

## 目的と実装範囲

WinMerge を基にした、Windows / macOS 用のファイル・フォルダー比較とマージのデスクトップアプリ。現行実装は .NET 11 / Avalonia で、Native AOT 発行を採用する。旧 WinMerge の全機能互換は未完成であり、対応状況は [Docs/MIGRATION.md](Docs/MIGRATION.md) を正本とする。旧 C++ / MFC のソースは削除済みで、引き継いだ翻訳・リソース等の関連資産は参照用に残り、`DiffBeacon.slnx` のビルドには含まれない。

## コンポーネントと境界

| コンポーネント | 責務 |
| --- | --- |
| `Src/DiffBeacon.Core` | テキスト・バイナリ・表・JSON の比較と保存、三者マージ、フォルダー比較、unified patch。UI と外部パッケージに依存しない |
| `Src/DiffBeacon.Providers` | 比較用テキスト変換、アーカイブの読込み・作成、明示登録された外部実行ファイルの契約。GUI に依存しない |
| `Src/DiffBeacon.App` | Avalonia の画面、形式別ビュー、CLI、プロジェクト永続化、包装、レポート、フォルダーコピー |
| `tests/DiffBeacon.Core.Tests` / `DiffBeacon.Providers.Tests` / `DiffBeacon.LaunchTests` | xUnit v3 による Core・Providers の単体テストと、発行物を別プロセスで動かす起動検査。固定入力は `tests/Fixtures`、共通補助は `tests/Shared` |
| `build/Publish.ps1` / `.github/workflows/` | 同 OS での AOT 発行と検証 |

外枠・比較画面・共通設定欄の配置は [外枠と画面レイアウト](Docs/design/app-frame-ui.md)、差分タブの編集・表示設定は [本文エディター](Docs/design/diff-text-editor.md) に置く。

## データフロー

起動は `Program.Main` が CLI・デスクトップへ振り分け、比較は取消トークン付きで背景実行し、世代が一致する完成候補だけを採用する。形式別の流れは次を参照する。

- テキスト: [比較・マージ・行内差分](Docs/design/text-comparison.md)、[独立三者Text](Docs/design/independent-text.md)
- 表: [表の比較と編集](Docs/design/table-comparison.md)
- バイナリ: [編集・選択・置換・クリップボード](Docs/design/binary-editing.md)
- フォルダー: [三者比較と条件式](Docs/design/folder-compare.md)、[コピーの安全境界](Docs/design/folder-copy-safety.md)
- 画像: [比較・復号・領域分類](Docs/design/image-comparison.md)、[表示変換・矩形・位置・挿入削除](Docs/design/image-transforms.md)、[コピー編集・保存](Docs/design/image-editing.md)、[ドラッグ・ワイプ](Docs/design/image-interaction.md)
- アーカイブ: [読込み・TAR・TAR.Z](Docs/design/archive-formats.md)、[圧縮鎖・gzip系出力](Docs/design/archive-compression.md)、[内包入力と作業保存](Docs/design/archive-sources.md)
- プロジェクト・包装・レポート・プロバイダー: [プロジェクトと報告](Docs/design/projects-and-reports.md)
- 一般行変換: [置換リスト・literal・関数](Docs/design/line-transform-core.md)、[日時・暦](Docs/design/line-transform-time.md)

### 画像の重ね合わせと時間更新

重ね合わせは `ImageOverlayRenderer` に集約し、表示変換・位置・整列の後に重ね合わせ・強調・ワイプの順で描く。原画・分類・履歴は変えず、取消・古い候補では確定表示を保持する。レポート捕捉・全ページ予算を含む詳細は [画像の重ね合わせと時間更新](Docs/design/image-overlay.md) を参照する。

## 不変条件と採用済み判断

- 行比較の算法は GNU ベースの一種類に統一し、保存は文字コード・BOM・改行・属性を保つ。
- 読取り専用の指定、リンク、保護対象への出力を拒否し、公開は一時ファイルからの原子的置換で行う。
- 比較・展開・描画・正規表現・プロセス応答には上限と取消を持たせ、拒否や古い完了では表示と入力を保持する。
- プロバイダー変換結果は元文書へ書き戻さず、外部実行ファイルは明示登録したものだけを使う。

詳細な不変条件、配布、検証の方針は [不変条件・配布・検証](Docs/design/invariants-and-verification.md) に置く。実行コマンドは [AGENTS.md](AGENTS.md)、手順は [開発手順](Docs/DEVELOPMENT.md) を参照する。
