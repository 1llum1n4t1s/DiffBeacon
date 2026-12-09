# GNU 行算法

GNU 行算法を変更する前に読む。

GNU 行算法の変更は Core の `GnuLineDiffer`・`GnuLineMatcher`・`TextDiffer`・`CompareTables`、三者マージ・パッチ、CLI の `--compare`・`--table`、GUI・HTML の呼び出し元を照合する。`tests/DiffBeacon.Core.Tests` の `TextDifferTests`・`MergeTests`・`TablePatchTests` を実行し、必要なら追加する。共通端・全元行の保持、共有予算・退避理由・取消を維持する。原本 fixture の出典・SHA-256 と `.gitattributes` の `-text` を保ち、再生成は [GNU fixture](../../tests/Fixtures/GnuLines/README.md) に従う。採取用 C++/MSVC は通常ビルドへ追加しない。
