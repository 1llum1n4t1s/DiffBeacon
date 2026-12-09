# バイナリ・フォルダー比較

バイナリ比較・フォルダー比較・コピーを変更する前に読む。

バイナリの編集・保存・比較候補の採用境界・選択・直接入力・クリップボード、およびフォルダー比較・コピーの変更は、Core の比較・保存の呼び出し元を照合し、`tests/DiffBeacon.Core.Tests` の `BinaryTests`・`DirectoryTests` に対応するテストを追加・実行する。発行物の CLI（`--binary`・`--folder`）は `tests/DiffBeacon.LaunchTests` で確認する。契約は [フォルダーコピー](../../Docs/FOLDER-COPY.md) と各設計文書に従う。画面操作とOSクリップボードは自動検証がないため目視確認とする。
