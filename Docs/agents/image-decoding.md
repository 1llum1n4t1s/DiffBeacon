# 画像の読込み・復号

画像の読込み・復号経路を変更する前に読む。

画像経路の変更は App の `ImageComparisonEngine`・`ApngImage`・`TiffImage`・`ImageRegionDiffer`・`ImageRegionRenderer`・`SpecializedViews.ImagePanel`（`ImagePanel.cs`）、CLI の `--image` を照合する。[画像の契約](../../Docs/IMAGE-VIEWER.md) の入力・キャンバス・フレーム数・復号作業量の上限と復号完全性の境界を維持する。画像経路には自動テストがないため、後続フレーム・枚数差・透明度・disposal・閾値・取消・古い完了の破棄とリソース解放を、実アプリと固定 fixture で目視確認し、確認範囲を区別して報告する。APNG は全 BGRA・SOURCE/OVER・制御チャンクの順序／CRC・不正入力の拒否、TIFF はページごとの全 BGRA・全主 IFD の復号前検査・padding を含む作業量を契約とする。TiffLibrary／JpegLibrary のライセンスは通常出力と AOT 発行物へ同梱する。[画像](../../tests/Fixtures/Images/README.md)・[APNG](../../tests/Fixtures/Images/Apng/README.md)・[TIFF](../../tests/Fixtures/Images/Tiff/README.md) fixture の入力 SHA・画素期待値・再生成手順と `.gitattributes` の固定 SHA 保護を維持する。
