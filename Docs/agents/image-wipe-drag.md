# 画像のドラッグ・ワイプ

画像のドラッグ・ワイプを変更する前に読む。

画像ドラッグ・ワイプの変更は `ImageApplicationOptionsStore`・`ImagePanel.Drag.cs`・`ImagePanel.Wipe.cs`・`ImageWipeRenderer` と CLI の `--image`・`--report-project`、単体／包装HTMLを照合する。[画像の契約](../../Docs/IMAGE-VIEWER.md) に従う。画像経路には自動テストがないため、実アプリで目視確認し、確認範囲を区別して報告する。全体操作設定は一時フォルダーの設定fileを使い、利用者AppDataを変更しない。全タブ共有・保存失敗、MOVE同期、OFFSETのpreview／確定、既存矩形優先、Escape・capturelost・release、取消・失敗・古い候補時の表示保持を維持する。[ワイプfixture](../../tests/Fixtures/ImageWipes/README.md) の固定SHA・全BGRA、単体／包装HTMLの原画・履歴・保存点の保持、不正引数と32MiB出力上限時のstdout空・入力／既存出力保持を維持する。実OSのpointer／保存ダイアログは目視確認とし、採取用DLL・C++を通常ビルドへ追加しない。
