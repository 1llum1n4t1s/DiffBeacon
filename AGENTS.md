# DiffBeacon の作業規約

## 対象と参照先

- 現行アプリの入口は `DiffBeacon.slnx`。`Src/DiffBeacon.App`、`Src/DiffBeacon.Core`、`Src/DiffBeacon.Providers` と `tests/` の C# プロジェクトを使う。通常ビルドに旧C++/MFCプロジェクト・submoduleは不要。
- `Src` の大文字小文字を維持する。旧 WinMerge から引き継いだ翻訳・リソース・利用者向け文書などは未移植機能の参照用であり、存在だけで現行アプリの対応機能と判断しない。旧C++ソースと旧自己検証・E2Eは削除済みで、検証は `tests/` のテストが担う。
- 構造・設計境界は [DESIGN.md](DESIGN.md)、操作は [README.md](README.md)、発行手順は [Docs/DEVELOPMENT.md](Docs/DEVELOPMENT.md)、互換性・実測範囲は [Docs/MIGRATION.md](Docs/MIGRATION.md) を参照する。

## 必須の検証

.NET 11 SDK 11.0.100（`global.json`）、PowerShell 7、Avalonia 12.2.1 を使う。テストは xUnit v3 の `tests/DiffBeacon.Core.Tests`・`tests/DiffBeacon.Providers.Tests` と、発行物を別プロセスで動かす `tests/DiffBeacon.LaunchTests`。Python や MSVC／clang は不要。実行は `build/Dev.ps1` 経由の `dotnet test` で、コマンドは [work-root-commands](Docs/agents/work-root-commands.md)。

- **ローカル（変更ごと）**: Release build（警告0）と、変更した経路に対応する Core／Providers のテスト（`dotnet test <プロジェクト> --filter "FullyQualifiedName~<クラス名>"` で絞る）。対応するテストが無い経路は、近いテストクラスへ追加してから実行する。発行物の起動に影響する変更は LaunchTests も実行する。
- **全体（CI）**: Core／Providers のテスト、Native AOT 発行、発行物への LaunchTests を `.github/workflows/main.yml` の3構成（win-x64・win-arm64・osx-arm64）で実行して結果を確認する。ローカルの全体実行は、共通基盤を変えた場合と本人が求めた場合に限る。
- 完了報告ではローカルの限定実行とCIの全体結果を区別し、CIを確認していなければ未確認と書く。

## 実装上の制約

- 共通設定は `Directory.Build.props`。nullable・AOT 互換性解析を維持し、Core は外部パッケージや実行時 DLL 探索に依存させない。
- パスを入力する欄を追加・変更するときは、前後の空白の除去を `PathText`（App）と `PathInput.Trim`（Core）に通す。`string.Trim` だけでは、空白を含む名前で実在する別の項目を指すパスに書き換わる。
- 保存時の文字コード・BOM・改行・既存ファイル属性、比較の処理上限、キャンセル、リンクとルート外パスの拒否を保つ。
- プロバイダー変換結果を元ファイルにテキスト保存しない。外部実行ファイルは明示登録・選択したものだけを使う。
- 機能を変えたら利用者向け説明と移行対応表を更新する。同じ説明を複製しない。

## 変更前に読む文書

該当する経路・作業の前に読む。

- 検証の詳細・UI・AOT・CI: [local-and-ci-verification](Docs/agents/local-and-ci-verification.md)
- 実行コマンド・作業root: [work-root-commands](Docs/agents/work-root-commands.md)
- 成果物の容量管理: [disk-usage](Docs/agents/disk-usage.md)
- ビルド設定・不変条件: [build-constraints](Docs/agents/build-constraints.md)
- 版タグ配信・リリース: [release-process](Docs/agents/release-process.md)
- GNU 行算法: [gnu-line-diff](Docs/agents/gnu-line-diff.md)
- 行内差分: [word-diff](Docs/agents/word-diff.md)
- 表: [table-pipeline](Docs/agents/table-pipeline.md)
- バイナリ・フォルダー: [binary-and-folder](Docs/agents/binary-and-folder.md)
- 画像の復号: [image-decoding](Docs/agents/image-decoding.md)
- 画像の領域・強調: [image-regions](Docs/agents/image-regions.md)
- 画像の編集・保存: [image-editing](Docs/agents/image-editing.md)
- 画像の回転・位置・挿入削除: [image-geometry](Docs/agents/image-geometry.md)
- 画像のドラッグ・ワイプ: [image-wipe-drag](Docs/agents/image-wipe-drag.md)
- 画像設定の保存: [image-settings](Docs/agents/image-settings.md)
- 画像の重ね合わせ: [image-overlay](Docs/agents/image-overlay.md)
- アーカイブ形式・多段圧縮: [archive-formats](Docs/agents/archive-formats.md)
- 内包アーカイブ入力・作業保存: [archive-sources](Docs/agents/archive-sources.md)
- プロジェクト・包装・レポート: [project-and-report](Docs/agents/project-and-report.md)
