---
name: run-diffbeacon
description: DiffBeacon（Avalonia の差分比較・マージツール）のビルド、起動、実行、操作、スクリーンショット、動作確認、テストを行うときに使う。
---

Windows では `.claude/skills/run-diffbeacon/driver.ps1`（PowerShell 7、UI Automation と PrintWindow）で操作する。専用の Windows デスクトップで動くので使用中の画面には出ず、本人のマウスとキーボードも使わない。
コマンドはすべてリポジトリ直下の pwsh で実行する。必要なもの: Windows x64、`global.json` の .NET SDK。

## ビルド

出力は `build/Dev.ps1` で `%TEMP%\Codex\DiffBeacon\run-skill` に集める。lock file の指定を省くと、復元が追跡中の `packages.lock.json` を書き換える。

```powershell
$r = "$env:TEMP\Codex\DiffBeacon\run-skill"
& ./build/Dev.ps1 -WorkDirectory $r -Tool dotnet -ToolArguments @('build', 'Src/DiffBeacon.App/DiffBeacon.App.csproj', '-c', 'Release', "-p:NuGetLockFilePath=$r\skill.lock.json")
```

## 起動して比較・コピー・保存を通す

```powershell
$d = '.claude/skills/run-diffbeacon/driver.ps1'
$w = "$env:TEMP\run-skills\DiffBeacon"
pwsh -NoProfile -File $d quit
New-Item -ItemType Directory -Force $w | Out-Null
Set-Content "$w\left.txt" 'alpha', 'beta', 'gamma'
Set-Content "$w\right.txt" 'alpha', 'BETA', 'gamma'
pwsh -NoProfile -File $d launch "$w\left.txt" "$w\right.txt"
Start-Sleep 4
pwsh -NoProfile -File $d click frame-toolbar-FirstDiff
Start-Sleep 1
pwsh -NoProfile -File $d click frame-toolbar-L2R      # 左の差分を右へコピー
Start-Sleep 2
pwsh -NoProfile -File $d click '右を保存'
Start-Sleep 2
pwsh -NoProfile -File $d shot "$w\result.png"
pwsh -NoProfile -File $d quit
Get-Content "$w\right.txt"                            # 2 行目が beta になる
```

`result.png` に左右の本文と下部の「保存しました」が写れば成功。画像は開いて確かめる。

| コマンド | 内容 |
|---|---|
| `launch [左] [右]` | 起動して PID を記録し、メインウィンドウを待つ |
| `tree` | 全ウィンドウの要素（種類・AutomationId・名前） |
| `click <名前かid>` / `click x,y` | Invoke など。座標は `shot` の画像上の位置 |
| `set <名前かid> <値>` / `type <文字列>` | 入力欄へ値を設定 / フォーカス先へ文字を送る |
| `shot [png] [ウィンドウ名の正規表現]` | 省略時は一番手前のウィンドウ |
| `quit` | `launch` した PID だけを終了 |

## テスト

出力は `%TEMP%\Codex\DiffBeacon\direct` に出る。

```powershell
$r = "$env:TEMP\Codex\DiffBeacon\run-skill"
& ./build/Dev.ps1 -WorkDirectory $r -Tool dotnet -ToolArguments @('test', 'tests/DiffBeacon.Core.Tests/DiffBeacon.Core.Tests.csproj', '-c', 'Release', "-p:NuGetLockFilePath=$r\skill-test.lock.json", '--filter', 'FullyQualifiedName~TextDifferCompareTests', '--', 'RunConfiguration.TreatNoTestsAsError=true')
```

## 注意

- driver は子プロセスの `USERPROFILE` を一時フォルダーへ差し替え、設定を本人の `%LOCALAPPDATA%\DiffBeacon` から隔離する。アプリを直接起動しない。
- CLI の `--register-shell` はレジストリを書く。実行しない。
