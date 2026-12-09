#requires -Version 7.2
# release-all.ps1 — Windows と Apple Silicon Mac の署名付きリリースを通しで行う。
#
# 通常は GitHub Actions の release.yml が版タグの push で実行する。ローカル実行も同じ手順で動く。
#   1. macos-release.yml をリリースタグ (--ref v<版>) で起動して完了を待つ (Native AOT・署名・公証・更新適用検証)
#   2. Mac 成果物を R2 の作業用 bucket から受け取り、SHA256SUMS と照合する
#   3. Windows を release-local.ps1 で build・署名・配信する
#   4. 検証済みの Mac 成果物を publish-macos.ps1 で配信する
# 手順 3・4 の完了は記録ファイルに残し、同じ -WorkRoot / -RecordRoot を指定すれば途中から再開できる。
#
# 前提: 作業ツリーが clean で、HEAD がリリースタグ v<版> の commit であること。
#       環境変数 R2_ARTIFACT_BUCKET (Mac 成果物の作業用 bucket 名)、CLOUDFLARE_API_TOKEN (なければ secrets.json)、
#       GH_TOKEN (gh CLI) が必要。
[CmdletBinding()]
param([string]$WorkRoot, [string]$RecordRoot, [string]$StatePath)
$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
. (Join-Path $PSScriptRoot 'R2Artifact.Common.ps1')
$repoRoot = Split-Path -Parent (Split-Path -Parent $PSScriptRoot)
# 出力先の安全検査（Assert-ReleasePath）は 3 つのリリーススクリプトで共通の実装を使う。
. (Join-Path $PSScriptRoot 'ReleasePath.Common.ps1')
$releaseTaskId = 'release-' + [Guid]::NewGuid().ToString('N')
# 既定の作業先・記録先は release-local.ps1 と同じ。BuildTool が発行出力を <TEMP|RUNNER_TEMP>/Codex/DiffBeacon 配下に限る。
$tempBase = if ($env:RUNNER_TEMP) { $env:RUNNER_TEMP } else { [IO.Path]::GetTempPath() }
if (-not $WorkRoot) { $WorkRoot = Join-Path $tempBase "Codex\DiffBeacon\$releaseTaskId" }
if (-not $RecordRoot) { $RecordRoot = Join-Path $tempBase "Codex\TaskArtifacts\DiffBeacon\$releaseTaskId" }
$WorkRoot = Assert-ReleasePath $WorkRoot
$RecordRoot = Assert-ReleasePath $RecordRoot
Write-Host "作業先: $WorkRoot"
Write-Host "再開・清掃記録: $RecordRoot (再開時も同じ -WorkRoot / -RecordRoot を指定)"
Set-Location $repoRoot
$repository = '1llum1n4t1s/DiffBeacon'
# Directory.Build.props には PropertyGroup が複数あるため、<Version> を持つノードを直接選ぶ。
$versionNode = ([xml](Get-Content (Join-Path $repoRoot 'Directory.Build.props') -Raw)).SelectSingleNode('/Project/PropertyGroup/Version')
$version = if ($versionNode) { $versionNode.InnerText.Trim() } else { $null }
if (-not $version) { throw 'Directory.Build.props からバージョンを取得できません。' }
$releaseTag = "v$version"
$head = (& git rev-parse HEAD).Trim()
if ($LASTEXITCODE -ne 0) { throw 'Git HEADを取得できません。' }
$dirty = @(& git status --porcelain --untracked-files=all)
if ($dirty.Count -gt 0) { throw '検証済みソースをcommit/pushしてからリリースしてください。' }
# リリースタグ以外で起動した Mac run の成果物を、同じ SHA というだけで使わないよう、タグ名 (head_branch) でも絞る。
function Get-MacRun {
    $response = (& gh api "repos/$repository/actions/workflows/macos-release.yml/runs?head_sha=$head&branch=$releaseTag&per_page=100" | ConvertFrom-Json)
    if ($LASTEXITCODE -ne 0) { throw 'Mac CIの状態を取得できません。' }
    return $response.workflow_runs | Sort-Object created_at -Descending | Select-Object -First 1
}
# 正本は main の commit に付けた軽量タグ v<版>。毎回、タグが軽量タグ (commit を直接指す) で HEAD と一致することを確認する。
$tagRef = (& gh api "repos/$repository/git/ref/tags/$releaseTag" | ConvertFrom-Json)
if ($LASTEXITCODE -ne 0 -or $tagRef.object.type -ne 'commit' -or $tagRef.object.sha -ne $head) { throw 'リリースタグが軽量タグでない、または検証対象HEADと一致しません。' }
$run = Get-MacRun
if (-not $run) {
    & gh workflow run macos-release.yml --repo $repository --ref $releaseTag
    if ($LASTEXITCODE -ne 0) { throw 'Mac CIの開始に失敗しました。' }
    # 起動した run が一覧 API に出るまで 5 秒を超えることがあるため、最大約 1 分照会を繰り返す。
    for ($attempt = 1; $attempt -le 12 -and -not $run; $attempt++) {
        Start-Sleep -Seconds 5
        $run = Get-MacRun
    }
    if (-not $run) { throw 'Mac CIの実行を特定できません。' }
}
if ($run.status -ne 'completed') {
    & gh run watch $run.id --repo $repository --compact --exit-status
    if ($LASTEXITCODE -ne 0) { throw "Mac CIが成功しませんでした: $($run.html_url)" }
    # watch の完了直後は REST の応答に完了状態がまだ反映されていないことがあるため、反映されるまで最大約 1 分待つ。
    for ($attempt = 1; $attempt -le 12; $attempt++) {
        $run = (& gh api "repos/$repository/actions/runs/$($run.id)" | ConvertFrom-Json)
        if ($LASTEXITCODE -ne 0) { throw 'Mac CIの取得失敗。' }
        if ($run.status -eq 'completed' -and $run.conclusion) { break }
        Write-Host "Mac CIの完了状態の反映待ち ($attempt/12): status=$($run.status)"
        Start-Sleep -Seconds 5
    }
}
if ($run.conclusion -ne 'success' -or $run.head_sha -ne $head) { throw "Mac署名・公証・E2E検証が未完了: $($run.html_url)" }
$attemptId = [Guid]::NewGuid().ToString('N')
$download = Join-Path $WorkRoot "packages\mac-ci-$($run.id)-$attemptId"
$evidence = Join-Path $WorkRoot "verification\mac-ci-$($run.id)-$attemptId"
$download = Assert-ReleasePath $download $WorkRoot
$evidence = Assert-ReleasePath $evidence $WorkRoot
if (-not $StatePath) { $StatePath = Join-Path $RecordRoot "release-$head.json" }
$StatePath = Assert-ReleasePath $StatePath $RecordRoot
New-Item -ItemType Directory -Path (Split-Path -Parent $StatePath) -Force | Out-Null
$state = @{head=$head;runId=$run.id;workRoot=$WorkRoot;windowsPublished=$false;macPublished=$false}
if (Test-Path -LiteralPath $StatePath) {
    $saved = Get-Content $StatePath -Raw | ConvertFrom-Json
    if ($saved.head -ne $head -or $saved.runId -ne $run.id -or $saved.workRoot -ne $WorkRoot) { throw '再開記録とCI入力・作業先が一致しません。' }
    $state.windowsPublished = $saved.windowsPublished
    $state.macPublished = $saved.macPublished
}
# 成功した単一 Mac job の commit/run/attempt を固定し、新しい専用ディレクトリへ取得する。
$artifactToken = $env:CLOUDFLARE_API_TOKEN
if (-not $artifactToken) { $artifactToken = (Get-Content 'D:\Dev\Secret\secrets.json' -Raw | ConvertFrom-Json).cloudflare.api_token }
# Mac 成果物の作業用 bucket は macos-release.yml が使う Variable R2_ARTIFACT_BUCKET と同じ。
$artifactBucket = $env:R2_ARTIFACT_BUCKET
if (-not $artifactBucket) { throw 'R2_ARTIFACT_BUCKET (Mac 成果物の作業用 bucket 名) が未設定です。' }
$artifactIdentity = @{
    AccountId = '10901bfadbf1005164774a7350082985'
    Bucket = $artifactBucket
    Repository = $repository
    Commit = [string]$run.head_sha
    RunId = [string]$run.id
    RunAttempt = [string]$run.run_attempt
    ApiToken = $artifactToken
    AccessKeyId = ''
    SecretAccessKey = ''
}
try {
    Receive-R2Artifact @artifactIdentity -Name 'velopack.osx-arm64' -Destination $download | Out-Null
    Receive-R2Artifact @artifactIdentity -Name 'verification.osx-arm64' -Destination $evidence | Out-Null
} finally { $artifactToken = $null; $artifactIdentity = $null }
$checksum = @(Get-ChildItem -LiteralPath $evidence -Recurse -Filter SHA256SUMS)
if ($checksum.Count -ne 1) { throw 'Mac CIのハッシュ記録を特定できません。' }
foreach ($line in Get-Content $checksum[0].FullName) {
    if ($line -notmatch '^([a-fA-F0-9]{64})\s+\./([^/\\]+)$') { throw '不正なCIハッシュ記録。' }
    if ((Get-FileHash (Join-Path $download $Matches[2]) -Algorithm SHA256).Hash -ne $Matches[1]) { throw 'CI成果物のSHA256不一致。' }
}
if (-not $state.windowsPublished) {
    & (Join-Path $PSScriptRoot 'release-local.ps1') -WorkRoot $WorkRoot -RecordRoot $RecordRoot
    $state.windowsPublished = $true
    $state | ConvertTo-Json | Set-Content -LiteralPath $StatePath -Encoding utf8
}
if (-not $state.macPublished) {
    & (Join-Path $PSScriptRoot 'publish-macos.ps1') -ArtifactsPath $download -WorkRoot $WorkRoot -RecordRoot $RecordRoot
    $state.macPublished = $true
    $state | ConvertTo-Json | Set-Content -LiteralPath $StatePath -Encoding utf8
}
Write-Host "Windows / Apple Silicon Mac リリース完了: source=$head, Mac CI=$($run.html_url)"
