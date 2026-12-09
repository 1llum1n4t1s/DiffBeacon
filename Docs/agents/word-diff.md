# 行内差分

行内差分を変更する前に読む。

行内差分の変更は Core の `WordDiffer`・`TextDiffer`、GUI の強調と省略件数、CLI の `--word-diff`・`--compare`、単体・包装 HTML を照合する。[DESIGN.md](../../DESIGN.md#データフロー) の原文区間・ブロック投影・共有予算を維持し、`tests/DiffBeacon.Core.Tests` の `TextDifferTests` で離れた変更・改行横断・上限時の結果を確認する。GUI の表示は目視確認とする。生成済み `WordCharacterProfile.cs` の分類表は直接編集せず、[fixture の出典と再生成手順](../../tests/Fixtures/WordDiffs/README.md) に従う。
