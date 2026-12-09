# プロジェクト・包装・レポート

プロジェクトの保存・復元・包装、レポート出力を変更する前に読む。

## プロジェクト・包装

プロジェクト・包装経路の変更は `WorkspaceStore`、GUI の保存・復元・包装、CLI の `--project-copy`・`--package-project` を照合する。[DESIGN.md](../../DESIGN.md#データフロー) の相対参照・スナップショット・出力保護の境界を維持し、包装の展開・再読込み・パッチ適用まで確認する。発行物のCLIは `tests/DiffBeacon.LaunchTests`、Core側は `tests/DiffBeacon.Core.Tests` に追加して確認する。クリップボードの OS 操作と画面操作は目視確認とする。

## レポート

レポート経路の変更は GUI の `SaveReportAsync`、CLI の `--report`・`--report-project`、包装の `--report` を照合する。[DESIGN.md](../../DESIGN.md#データフロー) の本文確定・出力保護・上限・キャンセルの境界を維持する。単体HTMLは `tests/DiffBeacon.LaunchTests` の `--report` で確認する。画像HTMLは `ImageReport`・`ImageReportPreparation`・`ImagePanel.CaptureReport`・`ProjectReport`・`ComparisonPackage` を照合し、埋込みPNGの画素・包装展開と再読込み・出力保護、全／選択と表示原本スナップショットの保持を維持する（画像経路は自動テストがないため目視確認）。全ページの描画・準備経路を変更する場合は、共有描画予算のHTML構築前検査、準備データの容量制限・取消・一時file解放も確認する。
