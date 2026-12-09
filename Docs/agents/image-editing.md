# 静止画像の編集・保存・クリップボード

静止画像の編集・保存・矩形編集・クリップボードを変更する前に読む。

## 編集・保存

静止画像編集・保存の変更は `ImageEditSession`・`ImagePngStore`・`ImageCopyCommands`・`ImagePanel`（`ImagePanel.Editing.cs`）・`ComparisonPane`（`MainWindow.ImageEditing.cs`）を照合する。[コピーfixture](../../tests/Fixtures/ImageCopy/README.md) の原本SHA・golden・adapter境界と `-text` を保持する。原画全BGRA・領域mask・共有履歴／dirtyと保存PNGの再読込み、入力／readonly／リンク保護、予算の拒否理由、取消・失敗時の表示保持、共有Undo／Redo、全タブの出力保護、保存した側だけのパス・保存点更新、未保存原画のHTML反映と包装拒否を維持する。画像編集には自動テストがないため、実アプリで目視確認し、ネイティブ保存ダイアログ・元形式／多ページ保存を検証済み扱いにしない。

## 矩形編集・サイズ変更・クリップボード

静止画像の矩形編集・サイズ変更・画像クリップボードの変更は `ImageEditSession.Rectangles.cs`・`ImagePanel.Rectangles.cs`・`ImageClipboard`・`WindowsImageClipboard` を照合する（旧診断CLI `--image-copy` は削除済み）。前述の編集・保存の契約に加え、座標境界、Resizeと浮動確定の独立履歴、pointer capture・Cut公開失敗時の原画保持を維持する。[矩形fixture](../../tests/Fixtures/ImageRectangles/README.md)と[Resize fixture](../../tests/Fixtures/ImageResize/README.md)の固定SHA・ライセンス・adapter境界と `.gitattributes` を保持し、採取用MSVC／FreeImageを通常ビルドへ追加しない。実OSクリップボードは自動検証がないため、実機で別writer／readerプロセスを使って確認し、利用者のクリップボードを無断で置換しない。
