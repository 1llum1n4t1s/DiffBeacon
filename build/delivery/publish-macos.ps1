#requires -Version 7.2
# publish-macos.ps1 — 検証済みの Apple Silicon Mac の Velopack 成果物を R2 (diffbeacon.kagayoi.com) へ配信する。
# release-all.ps1 が、Mac CI の成果物を SHA256 照合した後に呼ぶ。許可したファイル名以外が混ざっていれば拒否する。
[CmdletBinding()]
param([Parameter(Mandatory)][string]$ArtifactsPath, [string]$WorkRoot, [string]$RecordRoot)
$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
. (Join-Path $PSScriptRoot 'R2Distribution.Common.ps1')
$repoRoot = Split-Path -Parent (Split-Path -Parent $PSScriptRoot)
# 出力先の安全検査（Assert-ReleasePath）は 3 つのリリーススクリプトで共通の実装を使う。
. (Join-Path $PSScriptRoot 'ReleasePath.Common.ps1')
$releaseTaskId = 'release-' + [Guid]::NewGuid().ToString('N')
$tempBase = if ($env:RUNNER_TEMP) { $env:RUNNER_TEMP } else { [IO.Path]::GetTempPath() }
if (-not $WorkRoot) { $WorkRoot = Join-Path $tempBase "Codex\DiffBeacon\$releaseTaskId" }
if (-not $RecordRoot) { $RecordRoot = Join-Path $tempBase "Codex\TaskArtifacts\DiffBeacon\$releaseTaskId" }
$WorkRoot = Assert-ReleasePath $WorkRoot
$RecordRoot = Assert-ReleasePath $RecordRoot
Write-Host "作業先: $WorkRoot"
Write-Host "再開・清掃記録: $RecordRoot (再開時も同じ -WorkRoot / -RecordRoot を指定)"
$artifacts = Assert-ReleasePath ((Resolve-Path -LiteralPath $ArtifactsPath).Path) $WorkRoot
# Directory.Build.props には PropertyGroup が複数あるため、<Version> を持つノードを直接選ぶ。
$versionNode = ([xml](Get-Content (Join-Path $repoRoot 'Directory.Build.props') -Raw)).SelectSingleNode('/Project/PropertyGroup/Version')
$version = if ($versionNode) { $versionNode.InnerText.Trim() } else { $null }
if (-not $version) { throw 'Directory.Build.props からバージョンを取得できません。' }
$baseUrl = 'https://diffbeacon.kagayoi.com'
$bucket = 'diffbeacon-updates'
$manifestName = 'releases.osx-arm64.json'
$manifest = Get-Content (Join-Path $artifacts $manifestName) -Raw | ConvertFrom-Json
$asset = @($manifest.Assets | Where-Object { $_.Type -eq 'Full' -and $_.Version -eq $version })
if ($asset.Count -ne 1 -or $manifest.Assets.Count -ne 1) { throw 'Mac更新フィードの版と成果物が一致しません。' }
$files = @(Get-ChildItem -LiteralPath $artifacts -File)
foreach ($file in $files) {
    if ($file.Name -notmatch '^(DiffBeacon-.+-osx-arm64-full\.nupkg|DiffBeacon-osx-arm64-(Setup\.pkg|Portable\.zip)|(?:releases|assets)\.osx-arm64\.json|RELEASES-osx-arm64)$') {
        throw "未許可のMac成果物: $($file.Name)"
    }
}
foreach ($required in @($manifestName,$asset[0].FileName,'DiffBeacon-osx-arm64-Setup.pkg','DiffBeacon-osx-arm64-Portable.zip')) {
    if (-not (Test-Path -LiteralPath (Join-Path $artifacts $required))) { throw "Mac成果物なし: $required" }
}
$package = Get-Item -LiteralPath (Join-Path $artifacts $asset[0].FileName)
if ($package.Length -ne $asset[0].Size -or (Get-FileHash $package.FullName -Algorithm SHA256).Hash -ne $asset[0].SHA256) { throw 'Mac更新パッケージのハッシュが不一致です。' }
$previousToken = $env:CLOUDFLARE_API_TOKEN
$previousAccount = $env:CLOUDFLARE_ACCOUNT_ID
try {
    # CI (release.yml) では Environment "release" の Secret が環境変数で渡る。ローカルは secrets.json から必要なキーだけ読む。
    if (-not $env:CLOUDFLARE_API_TOKEN) {
        $env:CLOUDFLARE_API_TOKEN = (Get-Content 'D:\Dev\Secret\secrets.json' -Raw | ConvertFrom-Json).cloudflare.api_token
    }
    if (-not $env:CLOUDFLARE_API_TOKEN) { throw 'Cloudflare の API トークンがありません。' }
    $env:CLOUDFLARE_ACCOUNT_ID = '10901bfadbf1005164774a7350082985'
    $headers = @{Authorization="Bearer $env:CLOUDFLARE_API_TOKEN"}
    $zone = Invoke-RestMethod 'https://api.cloudflare.com/client/v4/zones?name=kagayoi.com' -Headers $headers -TimeoutSec 30
    if (-not $zone.success -or @($zone.result).Count -ne 1) { throw '公開先のゾーンを一意に確認できません。' }
    # payload を先、フィード (releases|assets.*.json・RELEASES*) を最後に送る。
    $ordered = @($files | Where-Object { $_.Name -notmatch '^(?:releases\..*\.json|assets\..*\.json|RELEASES(?:-.*)?)$' }) +
        @($files | Where-Object { $_.Name -match '^(?:releases\..*\.json|assets\..*\.json|RELEASES(?:-.*)?)$' })
    foreach ($file in $ordered) {
        $immutable = $file.Name -match '(?:\.nupkg$|[-_.]\d+\.\d+\.\d+(?:[-_.]|$))'
        $cacheControl = if ($immutable) { 'public, max-age=31536000, immutable' } else { 'no-cache, must-revalidate' }
        $contentType = switch -Regex ($file.Name) { '\.json$' { 'application/json'; break }; '^RELEASES' { 'text/plain'; break }; '\.(zip|nupkg)$' { 'application/zip'; break }; default { 'application/octet-stream' } }
        Publish-R2Object -AccountId $env:CLOUDFLARE_ACCOUNT_ID -Bucket $bucket -FilePath $file.FullName -Immutable:$immutable -CacheControl $cacheControl -ContentType $contentType | Out-Null
    }
    $fixedFiles = @($ordered | Where-Object { $_.Name -notmatch '(?:\.nupkg$|[-_.]\d+\.\d+\.\d+(?:[-_.]|$))' })
    if ($fixedFiles.Count -gt 0) {
        # purge_cache は 1 リクエストあたり最大 30 URL まで。
        for ($i = 0; $i -lt $fixedFiles.Count; $i += 30) {
            $batch = @($fixedFiles[$i..[Math]::Min($i + 29, $fixedFiles.Count - 1)] | ForEach-Object { "$baseUrl/$($_.Name)" })
            $body = ConvertTo-Json -InputObject @{files=$batch} -Compress
            $purge = Invoke-RestMethod -Method Post -Uri "https://api.cloudflare.com/client/v4/zones/$($zone.result[0].id)/purge_cache" -Headers $headers -ContentType 'application/json' -Body $body -TimeoutSec 30
            if (-not $purge.success) { throw 'Mac配信のキャッシュ更新失敗。' }
        }
    }
    Write-Host "Mac v$version アップロード完了: $($files.Count)ファイル、固定URLのキャッシュ削除要求は受理済み"
} finally {
    $env:CLOUDFLARE_API_TOKEN = $previousToken
    $env:CLOUDFLARE_ACCOUNT_ID = $previousAccount
}
