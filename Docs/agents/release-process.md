# リリース手順（版タグ配信）

リリース・配信スクリプト・`release.yml`・`macos-release.yml` に触れる前に読む。`main.yml` は検証専用で、配布には使わない。GitHub Release は作らず、Cloudflare R2 だけへ配信する。

## 流れ

1. `Directory.Build.props` の `<Version>` を上げた commit を main に入れ、その commit に軽量タグ `v<版>` を付けて push する（通常は `/vava`）。`v2.16.*`（upstream の WinMerge 由来）は起動しない。
2. `.github/workflows/release.yml` が起動する。`guard`（タグ形式・軽量タグ・main の祖先・`<Version>` との一致）を Secrets なしで通した後、`release` ジョブ（Environment `release`）が R2 転送の mock 検証と Core／Providers のテストを行い、`build/delivery/release-all.ps1` を実行する。
3. `release-all.ps1` は `macos-release.yml` を同じタグで起動して待ち、Mac 成果物を R2 の作業用 bucket から受け取って `SHA256SUMS` と照合する。続けて Windows（win-x64・win-arm64）を `release-local.ps1` で発行・署名・検証・配信し、Mac を `publish-macos.ps1` で配信する。完了状態は記録ファイルに残り、同じ `-WorkRoot`／`-RecordRoot` で再開できる。

作業ツリーが clean でないと `release-all.ps1` は止まる。Windows の署名は Sigilune（Certum SimplySign のクラウド鍵）で、win-arm64 は windows-2025（x64）からのクロス発行。

## 必要な設定（名前のみ）

- Environment `release`（版タグだけを許可）の Secrets: `SIGILUNE_EMAIL`・`SIGILUNE_TOTP_URI`・`CLOUDFLARE_API_TOKEN`。
- リポジトリ Secrets（Mac 用、`macos-release.yml`）: `APPLE_CERT_APP_P12_BASE64`・`APPLE_CERT_INSTALLER_P12_BASE64`・`APPLE_CERT_PASSWORD`・`APPLE_SIGN_APP_IDENTITY`・`APPLE_SIGN_INSTALL_IDENTITY`・`APPLE_ID`・`APPLE_TEAM_ID`・`APPLE_APP_PASSWORD`・`R2_ARTIFACT_ACCESS_KEY_ID`・`R2_ARTIFACT_SECRET_ACCESS_KEY`。
- Variables: `CLOUDFLARE_ACCOUNT_ID`・`R2_ARTIFACT_BUCKET`（Mac 成果物の作業用 bucket。`CLOUDFLARE_API_TOKEN` がこの bucket を読める必要がある）。

## R2 の構成

- 配信先 bucket `diffbeacon-updates`、公開 URL `https://diffbeacon.kagayoi.com`。チャンネルは `win`・`win-arm64`・`osx-arm64`。
- 固定名（`DiffBeacon-<ch>-Setup.*`・`Portable.zip`・`RELEASES-<ch>`・`releases.<ch>.json`・`assets.<ch>.json`）は毎回上書きしてキャッシュを削除し、版付き `nupkg` は不変キャッシュで置く。フィードは payload の後に送る。
- 旧版の `nupkg` は直近2版と、各チャンネルの公開フィードが参照するものだけ残して削除する。

## 再実行と確認

- 失敗や中断のときは、同じタグを指定して `gh workflow run release.yml --ref v<版>` で再実行する（タグ以外の ref は `guard` が拒否する）。`skip_upload` を true にすると、Mac CI の起動と R2 への配信をせず、Windows の発行・署名・検証だけ行う。
- win-arm64 の起動確認は `release.yml` に含まれない。`main.yml` の `windows-11-arm` で補う。署名後の Windows 配布物の検証は `verify-windows-package.ps1` の静的検証で、起動検査（LaunchTests）は同じ commit の `main.yml` が担う。
- Mac の初回公証や証明書まわりは、リリース前に `macos-release.yml` を `workflow_dispatch` で単独実行して先に試せる（配信はしない）。
