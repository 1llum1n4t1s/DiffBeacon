# 画像の回転・反転・表示位置・行列の挿入削除

画像の表示変換・表示位置・行列の挿入削除を変更する前に読む。画像経路には自動テストがないため、いずれも実アプリで目視確認し、確認範囲を区別して報告する。

## 回転・反転

画像の回転・反転の変更は `ImageOrientation`・`ImageComparisonEngine`・`ImageEditSession`・`ImagePanel.Settings.cs` と CLI の `--image`、プロジェクト保存・復元、単体／包装HTMLの呼び出し元を照合する。[表示変換fixture](../../tests/Fixtures/ImageTransforms/README.md) の原本SHA・ライセンス・全BGRAを維持する。[設計のデータフロー](../../DESIGN.md#データフロー) の変換順・表示座標と原画の境界・共有作業予算を保ち、変換後のコピー、共有Undo／Redo・保存点、原画PNGの再読込み、読取り専用、不正設定と出力保護、TIFFページ切替、取消・古い完了時の表示保持を維持する。採取用DLL・C++を通常ビルドへ追加しない。

## 表示位置

画像の表示位置の変更は `ImageOffset`・`ImageComparisonEngine`・`ImageRegionDiffer`・`ImageRegionRenderer`・`ImageEditSession`・`ImagePanel.Settings.cs` と、CLI の `--image`・`--report-project`、プロジェクト保存・復元、単体／包装HTMLを照合する。[設計のデータフロー](../../DESIGN.md#データフロー)の支持矩形・正規化・原画と表示位置の境界を維持し、[位置fixture](../../tests/Fixtures/ImageOffsets/README.md)の原本SHA・ライセンス・全BGRAを保持する。位置と方向の復元・コピー拡張とUndo後の位置保持、原画PNGの再読込み、設定JSONの往復、HTMLの位置キャンバス、読取り専用、取消・古い完了時の表示保持、不正座標・整数極値・巨大キャンバスの拒否と入力・出力の保持を維持する。採取用DLL・C++は通常ビルドへ追加しない。

## 行・列の挿入削除

画像の行・列挿入削除の変更は `ImageLineDiffer`・`ImageLineAlignment`・`ImageComparisonEngine`・`ImageEditSession`・`ImageRegionRenderer`・`ImagePanel`、CLI の `--image`、設定保存・復元、単体／包装HTMLを照合する。[画像の契約](../../Docs/IMAGE-VIEWER.md#行列の挿入と削除) と [設計のデータフロー](../../DESIGN.md#データフロー) に従い、固定Myers・座標写像・構造コピー・原画保存の境界、共有作業予算と上限時の拒否を維持する。全整列BGRA・座標対応・透明実画素と表示用空白の区別、構造コピーと共有Undo／Redo、原画PNGの再読込み、取消・古い完了時の保持を維持する。[行](../../tests/Fixtures/ImageLines/README.md)・[挿入削除](../../tests/Fixtures/ImageInsertions/README.md)・[強調](../../tests/Fixtures/ImageInsertionHighlight/README.md) fixtureの原本SHA・golden・`-text` を保持し、採取用DLL・C++を通常ビルドへ追加しない。
