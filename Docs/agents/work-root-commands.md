# 開発出力の作業rootと実行コマンド

ビルド・テスト・発行を実行する前に読む。

開発出力の作業rootは各ツールの既定の一時フォルダー配下の `Codex/DiffBeacon` を基準にする。このPCでは Git 管理外の `Directory.Build.local.props` の `DiffBeaconWorkRoot` を正本とし、設定が無いcheckoutでは暗黙のfallbackをせずエラーにする。このPCの値は `%TEMP%\Codex\DiffBeacon`。Storage Senseが整理し得るため、成果物はrun単位で作り直せる前提にする。ビルド・テスト・発行は [開発出力の起動経路](../../Docs/DEVELOPMENT.md#開発出力の起動経路) の `build/Dev.ps1` を使い、bin/obj/AOT・結果・log・TEMP/TMPを明示runへ集約する。CI等へこのPCの設定を強要しない。

リポジトリルートで、ビルドと Core／Providers のテストを次で実行する。テストは xUnit v3（VSTest 方式）なので、絞り込みは `--filter` を使い、0件は失敗として扱う。

```powershell
. ./build/DevelopmentOutput.ps1
$workRoot = Get-DiffBeaconWorkRoot
if (-not $workRoot) { $workRoot = Join-Path ([IO.Path]::GetTempPath()) 'Codex/DiffBeacon' }
$runRoot = Join-Path $workRoot 'verify-<一意なrun名>'
& ./build/Dev.ps1 -WorkDirectory $runRoot -Tool dotnet -ToolArguments @('build', 'DiffBeacon.slnx', '-c', 'Release')
& ./build/Dev.ps1 -WorkDirectory $runRoot -Tool dotnet -ToolArguments @('test', 'tests/DiffBeacon.Core.Tests/DiffBeacon.Core.Tests.csproj', '-c', 'Release', '--', 'RunConfiguration.TreatNoTestsAsError=true')
& ./build/Dev.ps1 -WorkDirectory $runRoot -Tool dotnet -ToolArguments @('test', 'tests/DiffBeacon.Providers.Tests/DiffBeacon.Providers.Tests.csproj', '-c', 'Release', '--filter', 'FullyQualifiedName~<クラス名>', '--', 'RunConfiguration.TreatNoTestsAsError=true')
```

ビルド済みなら `test` に `--no-build`（復元済みなら `--no-restore`）を付けて再実行できる。

発行物への起動検査（LaunchTests）は、先に発行し、実行ファイルを環境変数 `DIFFBEACON_APP` で渡して実行する。実行ファイルのパスは BuildTool の `manifest-executable` が返す。`DIFFBEACON_APP` が未指定だと検査はskipされる（CIでは失敗）。

```powershell
& ./build/Dev.ps1 -WorkDirectory $runRoot -Tool publish -ToolArguments @('-Rid', 'win-x64')
$env:DIFFBEACON_APP = & dotnet run --project build/DiffBeacon.BuildTool/DiffBeacon.BuildTool.csproj -c Release -- manifest-executable --publish (Join-Path $runRoot 'publish/win-x64')
& ./build/Dev.ps1 -WorkDirectory $runRoot -Tool dotnet -ToolArguments @('test', 'tests/DiffBeacon.LaunchTests/DiffBeacon.LaunchTests.csproj', '-c', 'Release', '--', 'RunConfiguration.TreatNoTestsAsError=true')
```

CI は同じ `dotnet test` を3構成で実行する。手順の正本は `.github/workflows/main.yml`。
