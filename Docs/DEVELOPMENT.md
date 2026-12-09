# 開発と検証

開発コマンドは以下の起動経路から実行し、出力先を先に固定する。テストの構成と範囲は [ローカル検証とCI検証](agents/local-and-ci-verification.md)、実行コマンドは [作業rootと実行コマンド](agents/work-root-commands.md) を参照する。

## 開発出力の起動経路

このPCのローカル正本は Git 管理外の `Directory.Build.local.props`（`.git/info/exclude`登録）の `DiffBeaconWorkRoot` で、各ツールの既定の一時フォルダー（PowerShellの `[IO.Path]::GetTempPath()`）配下の `Codex/DiffBeacon` を基準にする。このcheckoutで設定が無い場合は暗黙のfallbackをせずエラーにする。CI/macOS/別利用者にはこのPCのローカル設定を適用しない。直接dotnetの作業root外のTEMP/TMP、正本外のMSBuild出力上書き、似たprefix、junctionは作成前に拒否する。照会専用の `-getProperty` は出力を作らないため利用できる。

```powershell
. ./build/DevelopmentOutput.ps1
$workRoot = Get-DiffBeaconWorkRoot
if (-not $workRoot) { $workRoot = Join-Path ([IO.Path]::GetTempPath()) 'Codex/DiffBeacon' }
$runRoot = Join-Path $workRoot ('verify-' + [guid]::NewGuid().ToString('N'))
& ./build/Dev.ps1 -WorkDirectory $runRoot -Tool dotnet -ToolArguments @('build', 'DiffBeacon.slnx', '-c', 'Release')
& ./build/Dev.ps1 -WorkDirectory $runRoot -Tool dotnet -ToolArguments @('test', 'tests/DiffBeacon.Core.Tests/DiffBeacon.Core.Tests.csproj', '-c', 'Release', '--', 'RunConfiguration.TreatNoTestsAsError=true')
& ./build/Dev.ps1 -WorkDirectory $runRoot -Tool publish -ToolArguments @('-Rid', 'win-x64')
```

`-Tool pwsh -ToolArguments @('-NoProfile', '-File', '<bootstrap script>', ...)` は同じTEMP/TMPを継承する。bin/obj/AOT中間物は `<run>/build`、発行は `<run>/publish`、TEMP/TMP/TMPDIRは `<run>/temp`。 同じrunの中間物はbuild→publishや再発行で再利用する。既存RID発行先の停止・削除計画とは区別し、中間物の存在だけでは停止しない。境界外・発行先との重複・リンク祖先は引き続き拒否する。製品の通常保存先は制限しない。SDKホスト自身の共有cacheと既存NuGet package cacheは、このガードが動く前の処理とは区別する。MSBuildのbinary/file loggerも初期targetより先に開くため、loggerを使う起動は必ずwrapperを通す。wrapperは既定file loggerと正本外のlogger pathを起動前に拒否する。 明示response file（`@...`）と重複LogFile指定は展開せず起動前に拒否する。build／restore／publish／pack／msbuildには`-noAutoResponse`を付ける。runではこのswitchがアプリ引数になるため付けず、project・作業directoryの祖先とSDK内のMSBuild.rsp／Directory.Build.rspが存在したら停止する。runのカスタムSDK探索pathsも検査対象を確定できないため停止する。必要な引数は直接指定する。

必要環境は.NET SDK 11.0.100（runtime 11.0.0、TFM `net11.0`）とPowerShell 7。UIはAvalonia 12.1.6。CIの発行は `dotnet run --project build/DiffBeacon.BuildTool/DiffBeacon.BuildTool.csproj -c Release -- publish` を使う。テストにPythonやC compilerは要らない。固定fixtureの再採取・再生成にだけ、各fixtureの説明にあるPythonやcompilerを使い、アプリの実行・発行依存にはしない。正規のソースディレクトリ名は`Src`であり、macOSでもこの大文字小文字を維持する。通常ビルドは旧C++プロジェクトやsubmoduleに依存しない。

## 固定fixtureのGit属性

固定SHAを持つ原本・manifest・goldenは、最も近い`.gitattributes`で`-text`を指定し、継承した`eol`指定も解除する。親ディレクトリの属性はルートの指定より優先されるため、ルートに規則を書いただけでは保護を確認できない。TAR.Zは[専用属性](../tests/Fixtures/Archives/TarZ/.gitattributes)を使う。原文の改行・空白は変更せず、必要なwhitespace設定を属性側へ記載する。fixtureの全体像は [fixture README](../tests/Fixtures/README.md) を参照する。

stage後は実効属性とGit indexの原本bytesを確認する。次はPython標準ライブラリだけで、Git blobをバイナリのまま取得してSHA-256を照合する例。期待SHAの正本とも照合し、改行を正規化して一致扱いにしない。

```powershell
git check-attr --all -- tests/Fixtures/Archives/TarZ/manifest.json
git check-attr --cached --all -- tests/Fixtures/Archives/TarZ/manifest.json
$verifyFixtureGitBytes = @'
import hashlib, subprocess, sys
from pathlib import Path
working = hashlib.sha256(Path(sys.argv[1]).read_bytes()).hexdigest()
blob = subprocess.run(["git", "cat-file", "blob", sys.argv[2]], check=True, stdout=subprocess.PIPE).stdout
stored = hashlib.sha256(blob).hexdigest()
assert working == stored, (working, stored)
print(stored)
'@
python -c $verifyFixtureGitBytes 'tests/Fixtures/Archives/TarZ/manifest.json' ':tests/Fixtures/Archives/TarZ/manifest.json'
```

commit後も第2引数を`HEAD:tests/Fixtures/Archives/TarZ/manifest.json`へ替えて照合する。

## 内包テキストの作業保存

実在する内包Textの通常保存・相対アセット・包装・復元は、Providers のテストで原本ZIPの全CRC・保存bytes・HTML原文と改行・workspaceのSHA・包装全entryを照合する。保存ダイアログはpath picker注入であり、ネイティブダイアログの操作検証とは区別する。画面操作の自動検証はないため、変更時は実アプリで確認する。

## 検証build／Native発行のNuGet lock隔離

SDK RID／ILCompilerの復元が保護対象の `packages.lock.json` に工具graphを追加する場合、検証用のbuild／publishだけ外部lockへ隔離する。依存更新・version変更の手順ではなく、リポジトリの正本lockを維持するための方法である。

1. 冒頭の正本workroot配下の `<一意なrun名>` を絶対パスへ解決し、repoと利用者の `.codex`／解決済み `CODEX_HOME` の外で、既存データやリンク先が混在しない新directoryにする。全project（App・Core・Providers・Core.Tests・Providers.Tests・LaunchTests）の正本lockをbytesのままバックアップし、raw SHA・属性・復元先を記録する。`locks/<MSBuildProjectName>.packages.lock.json` に同じbytesをseedする。出力・ログもこのrunへ指定する。
2. run直下へ次の `ExternalLockFiles.props` を保存する。projectごとの名前はprops内で展開する。CLIに `-p:NuGetLockFilePath=...$(MSBuildProjectName)...` を直接渡す方法は名前が展開されずlockが衝突するため使わない。

```xml
<Project>
  <PropertyGroup>
    <NuGetLockFilePath>$(MSBuildThisFileDirectory)locks\$(MSBuildProjectName).packages.lock.json</NuGetLockFilePath>
  </PropertyGroup>
</Project>
```

3. 専用の新しいPowerShell processで、設定前に `CustomBeforeMicrosoftCommonTargets` のprocess環境値と各projectの `dotnet msbuild <project> -getProperty:NuGetLockFilePath,CustomBeforeMicrosoftCommonTargets -nologo` を記録する。既存の有効なcustom importがある場合は上書きせず停止する。その専用processだけで `$env:CustomBeforeMicrosoftCommonTargets = '<runの絶対パス>/ExternalLockFiles.props'` と設定し、同じprobeで全projectのlockがrun内の別々のseedへ解決されることを確認する。
4. buildは通常tokenの専用processから `& ./build/Dev.ps1 -WorkDirectory $runRoot -Tool dotnet -ToolArguments @('build', 'DiffBeacon.slnx', '-c', 'Release')` を実行する。publishは後述のVisual Studio 2026開発シェル手順で既存DevShellと `IlcUseEnvironmentalTools=true`、実 `link.exe`／`LIB` を確認してから実行する。publish process内でも同じ外部propsをprocess環境へ設定し、probeで継承を確認する。ユーザー／machine環境設定やproject・props正本は変更せず、完了後は専用processを終了する。出力先は未使用のdirectoryにし、既存発行物の清掃を必要としない。
5. build／publishそれぞれの実終了・ログと前後raw SHAを読み、正本lock・保護file・sourceの保持を確認する。不一致があれば成功扱いせず停止し、変更された対象を退避してから記録済み原bytes／属性へ復元し、復元SHAを確認する。未検証のOS／RIDへ隔離方式や発行の成功資格を広げない。

## 検証成果物の容量管理

ローカルで保持するのは最新のbuild／発行物と、次の実装に必要な原本採取に限る。ビルドの`bin/obj`は通常の増分ビルドで再利用し、毎回コピーしない。用途を終えたrunは整理し、各RIDの発行物を展開したまま積み上げない。GitHub Actions のartifactは必要なものだけ取得し、照合後に整理する。

## 固定fixtureの再採取

固定fixtureの出典・ライセンス・SHAは各fixtureのREADMEを参照する。再採取は、入力のない新directoryへ出力し、固定原本を上書きしない。通常buildにMSVCやFreeImageを追加せず、固定goldenを使う。

- 画像領域: `uv run --no-project python tests/Fixtures/ImageRegions/generate-reference.py --output $runRoot/verification/image-regions-reference/reproduced`（[fixture説明](../tests/Fixtures/ImageRegions/README.md)、画像の照合は[画像の説明](IMAGE-VIEWER.md#原本照合の入口)）。
- 画像強調: `uv run --no-project python tests/Fixtures/ImageHighlight/generate-reference.py --output $runRoot/verification/image-highlight-reference/reproduced`（[fixture](../tests/Fixtures/ImageHighlight/README.md)の出典・SHA・GPLを保持する）。
- 静止画像コピー核: `uv run --no-project python tests/Fixtures/ImageCopy/generate-reference.py --output $runRoot/verification/image-copy-reference/reproduced`（[fixture](../tests/Fixtures/ImageCopy/README.md)のFreeImage未実測のadapter境界を維持する。旧診断CLIは削除済み、[画像の説明](IMAGE-VIEWER.md#静止画像コピー核の診断)）。
- 矩形削除・貼り付け: MSVC x64環境で `python tests/Fixtures/ImageRectangles/extract.py --output <空の採取先>`。貼り付け前Resizeの呼出し順序は `python tests/Fixtures/ImageResize/generate-reference.py --output <空の採取先>`（[矩形](../tests/Fixtures/ImageRectangles/README.md)と[Resize](../tests/Fixtures/ImageResize/README.md)）。
- GNU既定算法: 固定した採取結果を使う（[出典と照合範囲](../tests/Fixtures/GnuLines/README.md)）。再採取の道具は削除済みで、コミット `1e20ea61e` の git 履歴で参照できる。通常 `--compare` は `lineWorkUsed`・`lineFallback`・`lineFallbackReason` と全元行を返す。予算契約は [Core README](../Src/DiffBeacon.Core/README.md#テキスト比較と保存) を参照する。
- 表行対応の元関数: 再採取スクリプトは削除済みで、コミット `1e20ea61e` の git 履歴で参照できる。出典は[fixtureの出典](../tests/Fixtures/LineAlignment/README.md)を参照する。
- TAR.Z／Z包装: [TAR.Z fixture](../tests/Fixtures/Archives/TarZ/README.md) と [Wrappers](../tests/Fixtures/Archives/Wrappers/README.md) の `regenerate.py` を使う。公式ncompressのreference buildは `dotnet run --project build/DiffBeacon.BuildTool/DiffBeacon.BuildTool.csproj -c Release -- z-reference`（または `build/Dev.ps1 -Tool z-reference`）で作れる。

画像HTMLは `--report-project INPUT_PROJECT OUTPUT_HTML [--entry N] [--left-frame N [--middle-frame N] --right-frame N] [--threshold X]` で生成する。番号・閾値は画像比較にだけ指定でき、保存した画像設定を既定として使う。画像設定を省略した既存プロジェクトは全同番号フレームと閾値0。明示したCLI指定が保存設定より優先する。契約は [画像の説明](IMAGE-VIEWER.md) を参照する。

## Native AOT 発行

Native AOT の Windows 発行には Visual Studio の C++ ビルドツールと Windows SDK、macOS 発行には Xcode のネイティブツールが必要。発行は対象と同じ OS で実行する。

```powershell
$runRoot = Join-Path $workRoot ('verify-' + [guid]::NewGuid().ToString('N'))
# Windows 上
& ./build/Dev.ps1 -WorkDirectory $runRoot -Tool publish -ToolArguments @('-Rid', 'win-x64')
& ./build/Dev.ps1 -WorkDirectory $runRoot -Tool publish -ToolArguments @('-Rid', 'win-arm64')
# macOS 上
./build/Publish.ps1 -Rid osx-x64 -OutputRoot "$runRoot/publish"
./build/Publish.ps1 -Rid osx-arm64 -OutputRoot "$runRoot/publish"
```

ローカルのVisual Studio 2026構成では、SDKのC++コンポーネント検索が空となり、既存linkerの自動検出に失敗した。MSVC／Windows SDKが存在するこの環境では、開発シェルを読み込んでから発行できる。`IlcUseEnvironmentalTools`の実MSBuild値が`true`で、`link.exe`と`LIB`が既存ツールを指すことを確認する。

```powershell
$runRoot = Join-Path $workRoot ('verify-' + [guid]::NewGuid().ToString('N'))
Import-Module 'C:/Program Files/Microsoft Visual Studio/18/Community/Common7/Tools/Microsoft.VisualStudio.DevShell.dll'
Enter-VsDevShell -VsInstallPath 'C:/Program Files/Microsoft Visual Studio/18/Community' -DevCmdArguments '-arch=x64 -host_arch=x64' -SkipAutomaticLocation
$env:IlcUseEnvironmentalTools = 'true'
& ./build/Publish.ps1 -Rid win-x64 -OwnerAttestsQuiescentAndNoMixedWork -OutputRoot "$runRoot/publish"
```

発行物は 指定した`$runRoot/publish/<RID>`（省略時もローカル正本設定があれば正本workroot配下の一意run。設定のないCI/macOS/別利用者は外部Temp配下） に生成する。Windowsで発行先のRID directoryが既にある場合、上記switchで所有者の静止・混在なしを確認しても自動削除せず、正本workroot配下のpublish-cleanupへpaths JSON・予定結果path・正規CMDコマンドを記録して発行を停止する。呼出側がインストール済みPrunletをshell=cmd.exe, login=falseで直接実行し、結果と元パス不在を確認してから同じ起動をやり直す。未使用OutputRootへ切り替えれば旧発行物を保持したまま進められる。出力設定だけの確認には-CheckOutputOnlyを指定でき、実buildは行わない。macOSは従来の同OS清掃経路を使う。発行物の起動検査は `tests/DiffBeacon.LaunchTests` が行い、実行ファイルのパスは BuildTool の `manifest-executable` で得る（[実行コマンド](agents/work-root-commands.md)）。

macOS の成果物は `DiffBeacon.app` と、実行権限を保持する `DiffBeacon.app.tar.gz`。GitHub artifact をダウンロードした場合は tar を展開して起動する。署名・公証・配布はこのスクリプトの工程に含めない（配布は版タグの push で `release.yml` が行う。[リリース手順](agents/release-process.md)）。

## CI

`.github/workflows/main.yml` は検証専用で、Windows x64 / ARM64（GitHubホスト）と macOS ARM64（GitHubホストの`macos-15`）上で Native AOT 発行、Core／Providers のテスト、発行物への起動検査（LaunchTests）を行う。作業ブランチへのpushはwin-x64だけ、mainへのpush・PR・手動実行・毎週日曜18:00 UTCの定期実行は全構成で、同じrefの古いrunは新しいpushで打ち切る。文書（トップ階層の`*.md`、`Docs/`、`Src/DiffBeacon.*`配下の`*.md`）と、`Src/DiffBeacon.*`以外の`Src/`・`Translations/`だけの変更では起動しない。fixtureのREADMEは対象から除外しない。発行物は全構成のrunだけ保存する。配布は版タグの push で `release.yml` が行い（[リリース手順](agents/release-process.md)）、このCIの発行物は配布に使わない。CodeQL は mainとPRの製品コード変更、手動実行、週1回の定期実行で C# の手動ビルドを解析する。ローカル結果と GitHub 上の実行結果は区別し、CI の完了は実際の run を確認する。

機能の対応状況と保留事項は [MIGRATION.md](MIGRATION.md) を参照する。

共有compilerが大きなメモリを保持している場合は、利用中clientがないことを確認して `dotnet build-server shutdown --vbcscompiler` を使う。重複compileを避け、必要な一回のbuildを `-p:UseSharedCompilation=false` で行える。共有cacheや他作業のファイルを清掃しない。
