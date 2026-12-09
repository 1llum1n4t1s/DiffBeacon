# 固定fixture

製品を直接動かして比べる固定の入力・期待値（golden）と、その出典・再生成手順（`regenerate.py`・`generate*.py`・`capture.py` など）を置く。テストの構成は [ローカル検証とCI検証](../../Docs/agents/local-and-ci-verification.md)、実行コマンドは [work-root-commands](../../Docs/agents/work-root-commands.md) を参照する。

- 現行のテスト（`tests/DiffBeacon.Core.Tests`・`tests/DiffBeacon.Providers.Tests`・`tests/DiffBeacon.LaunchTests`）が読むのは `Archives/` 配下（`manifest.json`、`Sources/`、各形式の原本）だけで、`tests/Shared` の `TestFiles.Fixture` で参照する。ここを移動・削除しない。
- それ以外の fixture は、旧E2E・自己検証で使った原本・golden・出典記録として残している。旧E2E（`tests/DiffBeacon.E2E`）・`verify*.py` の独立reader・`fixed-manifest.json`（読込み専用ファイルのSHA一覧）は削除済みで、各 fixture の README にある「E2E」「`verify.py`」「自己検証」「`--*-only`」の記述は当時の手順の記録であり、現在は実行できない。
- 再生成した場合は、近い `.gitattributes` の `-text` と原本SHAを `Docs/DEVELOPMENT.md` の「固定fixtureのGit属性」で確認する。新しい検証が必要になったら、Core／Providers のテストへ追加し、必要な fixture をここから参照する。
