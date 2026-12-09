# 表の比較・編集

表の経路を変更する前に読む。

表の経路の変更は Core の `ParseTable`・`CompareTables`・`WordLineAlignment`・`ReplaceCell`、GUI の `ComparisonPane.Table`・`TablePanel`、CLI の `--table`、単体・包装 HTML を照合する。[表の契約](../../Docs/TABLE-EDITOR.md#比較と原文の契約) を維持し、`tests/DiffBeacon.Core.Tests` の `TablePatchTests` で元行対応・全セル保持・上限を確認する。セル編集・Undo/Redo・保存再読込み・検索・読取り専用と古い座標の拒否は画面側にあり、自動検証がないため目視確認とする。三者の行対応は復号一致アンカー・4096境界・全ブロック共有予算・CLI/HTML の対応を維持する。旧関数採取 fixture の出典・SHA-256 と `.gitattributes` の `-text` を維持し、再生成は [行対応 fixture の手順](../../tests/Fixtures/LineAlignment/README.md) に従う。採取用 C++/MSVC は通常ビルドの依存に追加しない。
