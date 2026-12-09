#!/usr/bin/env bash
set -euo pipefail
# Developer ID 署名・公証済みの Apple Silicon 配布物（Velopack 包装）を作成する。
repo_dir="$(cd "$(dirname "${BASH_SOURCE[0]}")/../.." && pwd)"
macos_dir="$repo_dir/build/delivery/macos"
cd "$repo_dir"
if [[ "$(uname -s)" != Darwin || "$(uname -m)" != arm64 ]]; then
  echo "Apple Silicon 搭載の macOS で実行してください。" >&2
  exit 1
fi
for name in APPLE_CERT_APP_P12_BASE64 APPLE_CERT_INSTALLER_P12_BASE64 APPLE_CERT_PASSWORD \
  APPLE_SIGN_APP_IDENTITY APPLE_SIGN_INSTALL_IDENTITY APPLE_ID APPLE_TEAM_ID APPLE_APP_PASSWORD; do
  if [[ -z "${!name:-}" ]]; then
    echo "署名・公証に必要な環境変数が未設定です: $name" >&2
    exit 1
  fi
done
# global.json は rollForward: latestFeature。主版.副版が一致し、指定版以上の SDK を受け入れる。
sdk_version="$(python3 -c 'import json; print(json.load(open("global.json"))["sdk"]["version"])')"
if ! python3 - "$sdk_version" "$(dotnet --version)" <<'PY'
import re, sys
def parse(text):
    m = re.match(r"^(\d+)\.(\d+)\.(\d+)", text)
    return tuple(int(x) for x in m.groups()) if m else None
want, have = parse(sys.argv[1]), parse(sys.argv[2])
sys.exit(0 if want and have and have[:2] == want[:2] and have >= want else 1)
PY
then
  echo "global.json が指定する .NET SDK $sdk_version 以上の同じ主版.副版（例: ${sdk_version%.*}.x）を使用してください。" >&2
  exit 1
fi
app_project="Src/DiffBeacon.App/DiffBeacon.App.csproj"
version="$(dotnet msbuild "$app_project" -getProperty:Version -nologo)"
if [[ ! "$version" =~ ^[0-9]+(\.[0-9]+){1,3}$ ]]; then
  echo "Info.plist に使える数値版を取得できませんでした。" >&2
  exit 1
fi
# アプリが参照する Velopack と同じ版の vpk を使う。
vpk_version="$(sed -n 's/.*<PackageReference Include="Velopack" Version="\([^"]*\)".*/\1/p' "$app_project" | head -n 1)"
if [[ ! "$vpk_version" =~ ^[0-9]+\.[0-9]+\.[0-9]+$ ]]; then
  echo "Velopack の版を $app_project から取得できませんでした。" >&2
  exit 1
fi
# CI とローカル実行で同じ外部作業先を使う。作成前にリンクと禁止先を検証する。
temp_root="${RUNNER_TEMP:-${TMPDIR:-/tmp}}"
temp_root="${temp_root%/}"
build_dir="${DIFFBEACON_WORK_ROOT:-$temp_root/Codex/DiffBeacon/release-$(uuidgen)}"
if [[ "$build_dir" != /* ]]; then
  echo "DIFFBEACON_WORK_ROOT は絶対パスで指定してください。" >&2
  exit 1
fi
if [[ "$build_dir" == "$repo_dir" || "$build_dir" == "$repo_dir"/* || "$build_dir" == "$HOME/.codex"* ]] \
  || [[ "/$build_dir/" == */artifacts/* || "/$build_dir/" == */../* ]]; then
  echo "禁止された保存先です: $build_dir" >&2
  exit 1
fi
if [[ "$build_dir" != "$temp_root"/* ]]; then
  echo "外部一時ディレクトリ配下を指定してください: $build_dir" >&2
  exit 1
fi
# 既存の祖先と作成先にリンクがあれば停止する。
probe="$build_dir"
while [[ "$probe" != / && "$probe" != "$temp_root" ]]; do
  if [[ -L "$probe" ]]; then
    echo "リンクを含む保存先は使用できません: $probe" >&2
    exit 1
  fi
  probe="$(dirname "$probe")"
done
artifacts="$build_dir/packages"
verification="$build_dir/verification"
mkdir -p "$artifacts" "$verification"
for target in "$artifacts" "$verification"; do
  if [[ -L "$target" ]]; then
    echo "リンクを含む保存先は使用できません: $target" >&2
    exit 1
  fi
done
if [[ -n "$(find "$artifacts" -mindepth 1 -maxdepth 1 -print -quit)" ]]; then
  echo "既存の配布物があるため停止します: $artifacts" >&2
  exit 1
fi
# BuildTool の作業先検査に、この作業先を許可させる。
export DIFFBEACON_WORK_DIRECTORY="$build_dir"
# 今回生成する秘密素材だけを専用一時ディレクトリで管理する。
work_dir="$(mktemp -d "$build_dir/signing.XXXXXX")"
keychain="$work_dir/signing.keychain-db"
keychain_password="$(openssl rand -base64 32)"
pack_pid=""
monitor_pid=""
original_keychains=()
while IFS= read -r item; do
  item="$(printf '%s' "$item" | sed 's/^[[:space:]]*"//;s/"[[:space:]]*$//')"
  [[ -n "$item" ]] && original_keychains+=("$item")
done < <(security list-keychains -d user)
cleanup() {
  status=$?
  trap - EXIT
  [[ -n "$monitor_pid" ]] && kill "$monitor_pid" 2>/dev/null || true
  [[ -n "$pack_pid" ]] && kill "$pack_pid" 2>/dev/null || true
  security list-keychains -d user -s "${original_keychains[@]}" || true
  security delete-keychain "$keychain" >/dev/null 2>&1 || true
  rm -rf -- "$work_dir"
  exit "$status"
}
trap cleanup EXIT
security create-keychain -p "$keychain_password" "$keychain"
security set-keychain-settings -lut 21600 "$keychain"
security unlock-keychain -p "$keychain_password" "$keychain"
for name in APPLE_CERT_APP_P12_BASE64 APPLE_CERT_INSTALLER_P12_BASE64; do
  p12="$work_dir/$name.p12"
  printf '%s' "${!name}" | base64 --decode > "$p12"
  security import "$p12" -P "$APPLE_CERT_PASSWORD" -t cert -f pkcs12 \
    -k "$keychain" -T /usr/bin/codesign -T /usr/bin/productsign -T /usr/bin/productbuild >/dev/null
  rm -f -- "$p12"
done
security set-key-partition-list -S apple-tool:,apple:,codesign: -s \
  -k "$keychain_password" "$keychain" >/dev/null
security list-keychains -d user -s "$keychain" "${original_keychains[@]}"
xcrun notarytool store-credentials diffbeacon-notary --apple-id "$APPLE_ID" \
  --team-id "$APPLE_TEAM_ID" --password "$APPLE_APP_PASSWORD" --keychain "$keychain" >/dev/null
# BuildTool が Native AOT 発行と DiffBeacon.app の組み立てを行う。同梱される tar.gz は署名前なので配布に使わない。
dotnet run --project build/DiffBeacon.BuildTool/DiffBeacon.BuildTool.csproj -c Release -- \
  publish --rid osx-arm64 --output "$build_dir/publish" --artifacts "$build_dir/build-osx-arm64" --timeout 1200
prepared_bundle="$build_dir/publish/osx-arm64/DiffBeacon.app"
test -d "$prepared_bundle"
test -f "$prepared_bundle/Contents/MacOS/DiffBeacon"
test -f "$prepared_bundle/Contents/MacOS/libdiffbeacon-mac.dylib"
if [[ "$(lipo -archs "$prepared_bundle/Contents/MacOS/DiffBeacon")" != arm64 ]]; then
  echo "Native AOT 実行ファイルが Apple Silicon 専用ではありません。" >&2
  exit 1
fi
# --deep を使わず、すべてのネイティブ実行ファイル・ライブラリを個別に署名する。
# Resources のデータは .app 全体の署名（vpk）で封印する。
while IFS= read -r -d '' binary; do
  if file -b "$binary" | grep -q 'Mach-O'; then
    lipo "$binary" -verify_arch arm64
    codesign --force --sign "$APPLE_SIGN_APP_IDENTITY" --keychain "$keychain" \
      --options runtime --timestamp --entitlements "$macos_dir/NativeAot.entitlements" "$binary"
    codesign --verify --strict "$binary"
  fi
done < <(find "$prepared_bundle" -type f -print0)
test -d "$prepared_bundle/Contents/Resources/Translations"
dotnet tool install vpk --version "$vpk_version" --tool-path "$work_dir/tools"
# vpk は .NET 10 向けのツールで、固定 SDK（.NET 11）だけを導入した環境には .NET 10 の実行環境がない。
# 新しい主バージョンの実行環境で動かすため、vpk の起動にだけロールフォワードを許可する。
# --packDir には .app 自体を渡す（親ディレクトリだと vpk が mainExe を直下に探して失敗する）。
DOTNET_ROLL_FORWARD=Major "$work_dir/tools/vpk" --verbose pack --packId DiffBeacon --packTitle DiffBeacon --packVersion "$version" \
  --mainExe DiffBeacon --packDir "$prepared_bundle" --outputDir "$artifacts" \
  --runtime osx-arm64 --channel osx-arm64 \
  --signAppIdentity "$APPLE_SIGN_APP_IDENTITY" \
  --signInstallIdentity "$APPLE_SIGN_INSTALL_IDENTITY" --signDisableDeep \
  --signEntitlements "$macos_dir/NativeAot.entitlements" \
  --notaryProfile diffbeacon-notary --keychain "$keychain" &
pack_pid=$!
# CLI引数には署名情報があるため、診断は実行ファイル名とCPU・メモリーだけに限定する。
(
  while kill -0 "$pack_pid" 2>/dev/null; do
    date -u '+%Y-%m-%dT%H:%M:%SZ'
    ps -Ao pid,ppid,state,%cpu,rss,etime,comm | \
      awk 'NR == 1 || /vpk|dotnet|ditto|\/cp$|notarytool|codesign|productbuild/'
    sleep 30
  done
) &
monitor_pid=$!
if wait "$pack_pid"; then
  pack_status=0
else
  pack_status=$?
fi
pack_pid=""
kill "$monitor_pid" 2>/dev/null || true
wait "$monitor_pid" 2>/dev/null || true
monitor_pid=""
[[ "$pack_status" == 0 ]] || exit "$pack_status"
# 配布 ZIP の中身を検証する。
portable="$artifacts/DiffBeacon-osx-arm64-Portable.zip"
installer="$artifacts/DiffBeacon-osx-arm64-Setup.pkg"
test -f "$portable"
test -f "$installer"
test -f "$artifacts/releases.osx-arm64.json"
ditto -x -k "$portable" "$work_dir/verify"
bundle="$work_dir/verify/DiffBeacon.app"
codesign --verify --deep --strict "$bundle"
spctl --assess --type execute --verbose=4 "$bundle"
bash "$macos_dir/validate-notarization.sh" "$bundle" "$verification/notarization/app"
pkgutil --check-signature "$installer"
spctl --assess --type install --verbose=4 "$installer"
bash "$macos_dir/validate-notarization.sh" "$installer" "$verification/notarization/installer"
while IFS= read -r -d '' binary; do
  if file -b "$binary" | grep -q 'Mach-O'; then
    lipo "$binary" -verify_arch arm64
    codesign --verify --strict "$binary"
  fi
done < <(find "$bundle" -type f -print0)
bash "$macos_dir/verify-update-apply.sh" "$bundle" "$artifacts" "$verification/update-apply"
(cd "$artifacts" && shasum -a 256 ./*) > "$verification/SHA256SUMS"
printf '{"version":"%s","runtime":"osx-arm64","vpk":"%s","signed":true,"notarizedApp":true,"notarizedInstaller":true,"machOVerified":true,"updateApplyVerified":true}\n' \
  "$version" "$vpk_version" > "$verification/distribution.json"
printf '配布物: %s\n検証記録: %s\n' "$artifacts" "$verification"
