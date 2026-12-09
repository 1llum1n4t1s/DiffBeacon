# 画像の領域照合と差分強調

画像の領域照合・差分強調を変更する前に読む。画像経路には自動テストがないため、いずれも実アプリで目視確認し、確認範囲を区別して報告する。

## 領域照合

画像領域照合経路の変更は `ImageRegionDiffer`・`ImageRegionCommands`・CLI の `--image` を照合し、原本の全pair grid・領域ID・分類・矩形、入力保持と上限拒否を維持する。[領域 fixture](../../tests/Fixtures/ImageRegions/README.md) の原本・golden の SHA-256、ライセンスと `.gitattributes` の `-text` を維持し、再生成は同手順に従う。

## 強調

画像強調経路の変更は `ImageRegionRenderer`・`ImagePanel`・`ImageReport` と CLI の `--image` を照合する。72件の無改変原本の golden を基準に、GUI・CLI・単体／包装HTMLの三者分類・強調・元画素保持、実Bitmapの全BGRA・選択色・強調解除・同期の範囲外据え置きを維持する。[強調fixture](../../tests/Fixtures/ImageHighlight/README.md) の SHA・ライセンスを維持する。採取用 C++ / FreeImage は通常ビルドへ追加しない。
