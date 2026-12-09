# ローカル検証とCI検証

コード変更後の検証は二段階に分ける。全体のテスト・発行・起動検査はCIで行い、毎回のローカル実行は求めない。

1. **ローカル（変更ごと）**: Release build（警告0）と、変更した経路に対応する `tests/DiffBeacon.Core.Tests`・`tests/DiffBeacon.Providers.Tests` のテスト。対応するテストが無い経路は、近いテストクラスへ追加してから実行する。発行物の起動に影響する変更（CLI引数、起動経路、AOT）は `tests/DiffBeacon.LaunchTests` も実行する。
2. **全体（CI）**: Core／Providers のテスト、Native AOT 発行、発行物への起動検査は `.github/workflows/main.yml` で実行し、結果を確認する。作業ブランチへのpushはwin-x64だけ、mainへのpush・PR・手動実行・週1回の定期実行は全構成（win-x64・win-arm64・osx-arm64）を回す。ローカルで全体を実行するのは、共通基盤（`Directory.Build.*`、`tests/Shared`、`build/*.ps1`、BuildTool）を変えた場合と、本人が求めた場合に限る。

各機能文書の「テスト」は、1と2の実行を指す。完了報告ではローカルの限定実行とCIの全体結果を区別し、CIを確認していなければ未確認と書く。実行コマンドは [work-root-commands.md](work-root-commands.md) を参照する。

## UI変更

UIには自動の描画検証がない。UI変更では実アプリを起動して画面・操作を目視で確認し、確認した範囲と未確認の範囲を区別して報告する。ロジックはUIから分けて Core／Providers 側のテストで確認する。

## 回帰検証・macOS・AOT・CI

- 回帰検証は Core／Providers のテストに追加する。想定する失敗と期待結果を先に整理し、固定入力は `tests/Fixtures`（[概要](../../tests/Fixtures/README.md)）、共通補助は `tests/Shared` を使う。実アプリを別プロセスで呼ぶ検査は LaunchTests に追加し、実行ファイルは環境変数 `DIFFBEACON_APP` で指定する（未指定のローカル実行はskip、CIでは失敗）。
- Native AOT に影響する変更は対象と同じ OS で `./build/Dev.ps1 -WorkDirectory <run> -Tool publish -ToolArguments @('-Rid', '<RID>')` を実行する。対応 RID は `win-x64`、`win-arm64`、`osx-x64`、`osx-arm64`。生成先に手作業のファイルを置かない。Windowsの既存発行先は自動削除されず、paths JSONと正規CMDコマンドを準備して停止する。呼出側がPrunletをCMD直接で実行し元パス不在を確認してから再実行するか、未使用の `-OutputRoot <正本配下の一意run>/publish` で旧発行物を保持する。`-OwnerAttestsQuiescentAndNoMixedWork` は利用中プロセスと他作業の混在がないことを確認してから付ける（[発行手順](../../Docs/DEVELOPMENT.md)）。
- CI は検証専用で、`.github/workflows/main.yml` の3構成で Core／Providers のテスト・AOT 発行・LaunchTests、`codeql-analysis.yml` でmainとPRのC# 解析を行う。配布は版タグの push で `release.yml` が行い（[リリース手順](release-process.md)）、`main.yml` の発行物は配布に使わない。`artifacts/` と `bin/`・`obj/` は Git に登録しない。
