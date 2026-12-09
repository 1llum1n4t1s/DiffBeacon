# 画像設定の永続化・復元

画像設定の保存・復元や差分色の不透明度を変更する前に読む。

画像設定の永続化・復元の変更は `ImageViewSettings`・`WorkspaceStore`・`ImagePanel.Settings.cs`・`MainWindow.Projects.cs`・`ProjectReport`・`ComparisonPackage` を照合する。画像経路には自動テストがないため、実アプリで目視確認し、確認範囲を区別して報告する。差分色の不透明度を変更する場合は通常CLIと `--report-project` の `--highlight-alpha`、原本alpha別全画素・HTML照合、矩形選択・浮動貼り付けの保持も確認する。重ね合わせ不透明度との独立性、採用済み設定だけの保存、不正値の拒否、取消・古い完了時の表示保持、省略時の既定値・全設定の往復・閾値のDouble精度・CLI上書き・単体／包装HTMLの原画全BGRA、不正設定・存在しないページでの入力と既存出力の保持を維持する（境界は [DESIGN.md](../../DESIGN.md#データフロー)）。
