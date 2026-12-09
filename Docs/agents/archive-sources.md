# 内包アーカイブ入力と作業保存

内包アーカイブ入力・内包Textの作業保存・不在Textの編集を変更する前に読む。

## 内包アーカイブ入力

内包アーカイブ入力の変更は Providers の `ArchiveSource`・`ManagedArchive.Sources`、App の `ArchiveProjectInput`・`ProjectInputReader`・`ArchivePanel`・`MainWindow.ArchiveSources`・`WorkspaceStore`・`ProjectReport`・`ComparisonPackage` と Source専用CLI、project-copy・report-project・包装を照合する。`tests/DiffBeacon.Providers.Tests` の `ArchiveSourceTests` と、発行物への `tests/DiffBeacon.LaunchTests`（`--archive-list`・`--archive-source-repack`）を実行する。固定入力SHA・全entry、共有予算・深度・後続破損、rootの同size／mtime差替え、原本containerと内包Archiveの固定読取り専用・継承readonly・全タブ出力保護、子比較の取消・古い完了の破棄、階層別password再入力、包装展開・再読込み・外部leafへのpatch適用を維持する。画面側（App）に自動検証はないため、変更した画面経路は実アプリで目視確認し、確認範囲を区別して報告する。不在入力の変更は Core の `UnifiedPatch` と CLI の `--patch-apply` も照合し、不在と実在する空fileの区別、後続破損・SHA不一致の拒否と入力・既存出力の保持を維持する。設計境界は [DESIGN.md](../../DESIGN.md#データフロー)。passwordと原本の復号bufferを永続化せず、仮想格納名をOS pathへ渡さない。

## 実在する内包Textの作業保存

実在する内包Textの作業保存は `ArchiveWorkingStore`（`ArchiveTextWorkingStore.cs`）・`ArchiveWindowLifetime`・`MainWindow.TextSaving.cs`・`WorkspaceStore`・`ProjectInputReader` と親一覧／preview・兄弟タブ・祖先・マージ・CLIのproject-copy／report-project・包装の呼び出し元を照合する。[作業保存の手順](../../Docs/DEVELOPMENT.md#内包テキストの作業保存)に従い、原本保持・保存bytes／文字コード／BOM／改行・revision競合・共有容量上限・相対assetの復元／包装・出力保護・暗号化枝別の再入力・祖先同期と手動マージの履歴／dirty保持を維持する。保存版の寿命と原本／編集本文／assetの境界は [DESIGN.md](../../DESIGN.md#データフロー)。自動検証は Core／Providers の範囲に限られ、ネイティブ保存ダイアログを含む画面操作は目視確認とする。

## 不在Textの編集・外部保存

不在Textの編集・外部保存は `MainWindow.TextSaving.cs`・Coreの `TextDocument.SaveCopyAsync` と通常文書保存の呼び出し元も照合する。継承readonlyの多段伝播・省略時の拒否・DTO往復、同じ側の編集／差分コピー、未保存本文のHTML反映とworkspace保存／包装拒否、保存した側だけの通常文書化・再比較・復元・包装・外部patch適用を維持する。公開直前の全タブ入力・元root・filter・workspace・readonly・link保護、取消・古い完了・公開後の採用失敗・保存中の新しい編集・実在0byte保存、通常文書化後の元root保護も保つ。Core側は `tests/DiffBeacon.Core.Tests` の `TextDocumentTests` に追加して確認し、画面操作は目視確認とする。設計境界は [DESIGN.md](../../DESIGN.md#データフロー)。
