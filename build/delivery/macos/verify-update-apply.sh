#!/usr/bin/env bash
set -euo pipefail
# Velopack の UpdateMac apply で実 .app を同版パッケージに置換し、署名・再起動を検証する。
# 検出対象: CLI 不整合、置換失敗、署名破損、再起動失敗。
if [[ "$(uname -s)" != Darwin || "$(uname -m)" != arm64 ]]; then
  echo "更新適用の検証には Apple Silicon macOS が必要です。" >&2
  exit 1
fi
if [[ "$#" -ne 3 ]]; then
  echo "使用法: verify-update-apply.sh SOURCE.app ARTIFACTS RECORD_DIRECTORY" >&2
  exit 1
fi
source_bundle="$(cd "$1" && pwd)"
artifacts="$(cd "$2" && pwd)"
mkdir -p "$3"
record_dir="$(cd "$3" && pwd)"
if pgrep -x DiffBeacon >/dev/null; then
  echo "既存 DiffBeacon が起動中のため、更新適用検証を停止します。" >&2
  exit 1
fi
shopt -s nullglob
full_packages=("$artifacts"/*-full.nupkg)
shopt -u nullglob
if [[ "${#full_packages[@]}" -ne 1 ]]; then
  echo "新規配布物に full.nupkg が 1 個必要です。" >&2
  exit 1
fi
work_dir="$(mktemp -d "$record_dir/work.XXXXXX")"
root="$work_dir/DiffBeacon.app"
home_dir="$work_dir/home"
package_dir="$home_dir/Library/Caches/velopack/DiffBeacon/packages"
updater_pid=""
native_pid=""
stage=prepare
cleanup() {
  status=$?
  trap - EXIT
  if [[ -n "$updater_pid" ]] && kill -0 "$updater_pid" 2>/dev/null; then
    kill "$updater_pid" 2>/dev/null || true
  fi
  # 失敗時も今回のコピーから起動したアプリだけを止める。
  if [[ -z "$native_pid" ]]; then
    native_pid="$(pgrep -x DiffBeacon || true)"
  fi
  if [[ "$native_pid" =~ ^[0-9]+$ ]] && kill -0 "$native_pid" 2>/dev/null; then
    command_line="$(ps -p "$native_pid" -o command= || true)"
    if [[ "$command_line" == "$root/Contents/MacOS/DiffBeacon"* ]]; then
      kill "$native_pid" 2>/dev/null || true
    fi
  fi
  if [[ "$status" -ne 0 ]]; then
    printf '{"success":false,"stage":"%s","exitCode":%s}\n' "$stage" "$status" > "$record_dir/result.json"
  fi
  rm -rf -- "$work_dir"
  exit "$status"
}
trap cleanup EXIT
mkdir -p "$package_dir"
ditto "$source_bundle" "$root"
package="$package_dir/$(basename "${full_packages[0]}")"
cp "${full_packages[0]}" "$package"
updater="$root/Contents/MacOS/UpdateMac"
test -x "$updater"
env HOME="$home_dir" "$updater" --help > "$record_dir/updater-help.txt" 2>&1
env HOME="$home_dir" "$updater" apply --help > "$record_dir/apply-help.txt" 2>&1
for option in rootDir packageDir log silent; do
  grep -q -- "--$option" "$record_dir/updater-help.txt"
done
grep -q -- '--package' "$record_dir/apply-help.txt"
grep -q -- '--norestart' "$record_dir/apply-help.txt"
# 更新前後が同版であることをパッケージと実 .app のメタデータで照合する。
version="$(python3 - "$root" "$package" <<'PY'
import pathlib, plistlib, sys, zipfile, xml.etree.ElementTree as ET
root, package = pathlib.Path(sys.argv[1]), pathlib.Path(sys.argv[2])
def version_from_xml(data):
    node = ET.fromstring(data)
    return next(e.text for e in node.iter() if e.tag.split('}')[-1] == 'version')
current = version_from_xml((root / 'Contents/Resources/sq.version').read_bytes())
with zipfile.ZipFile(package) as archive:
    manifests = [n for n in archive.namelist() if n.endswith('.nuspec') and '/' not in n]
    assert len(manifests) == 1, 'Package must contain one root nuspec'
    assert version_from_xml(archive.read(manifests[0])) == current, 'Same-version apply fixture required'
with (root / 'Contents/Info.plist').open('rb') as f:
    assert plistlib.load(f)['CFBundleShortVersionString'] == current
print(current)
PY
)"
cp "$root/Contents/Resources/sq.version" "$record_dir/sq.version.before.xml"
codesign --verify --deep --strict "$root" 2> "$record_dir/codesign-before.log"
codesign -d --verbose=4 "$root" 2> "$record_dir/signature-before.log"
before_inode="$(stat -f '%i' "$root")"
before_exe_inode="$(stat -f '%i' "$root/Contents/MacOS/DiffBeacon")"
before_hash="$(shasum -a 256 "$root/Contents/MacOS/DiffBeacon" | awk '{print $1}')"
stage=apply
# --norestart を省略し、UpdateMac 自身の open による再起動を検証する。
# HOME は updater と子プロセスへ渡し、アプリの設定やキャッシュを実環境から分ける。
env HOME="$home_dir" "$updater" --rootDir "$root" --packageDir "$package_dir" \
  --log "$record_dir/update.log" --silent --verbose apply --package "$package" \
  > "$record_dir/updater-stdout.log" 2> "$record_dir/updater-stderr.log" &
updater_pid=$!
for attempt in {1..180}; do
  if ! kill -0 "$updater_pid" 2>/dev/null; then
    break
  fi
  sleep 1
done
if kill -0 "$updater_pid" 2>/dev/null; then
  echo "更新適用が制限時間内に完了しませんでした。" >&2
  exit 1
fi
wait "$updater_pid"
updater_pid=""
stage=verify-replacement
after_inode="$(stat -f '%i' "$root")"
after_exe_inode="$(stat -f '%i' "$root/Contents/MacOS/DiffBeacon")"
after_hash="$(shasum -a 256 "$root/Contents/MacOS/DiffBeacon" | awk '{print $1}')"
[[ "$before_inode" != "$after_inode" ]]
[[ "$before_exe_inode" != "$after_exe_inode" ]]
[[ "$before_hash" == "$after_hash" ]]
cp "$root/Contents/Resources/sq.version" "$record_dir/sq.version.after.xml"
cmp "$record_dir/sq.version.before.xml" "$record_dir/sq.version.after.xml"
codesign --verify --deep --strict "$root" 2> "$record_dir/codesign-after.log"
codesign -d --verbose=4 "$root" 2> "$record_dir/signature-after.log"
spctl --assess --type execute --verbose=4 "$root" 2> "$record_dir/gatekeeper-after.log"
lipo "$root/Contents/MacOS/DiffBeacon" -verify_arch arm64
grep -q 'applied successfully' "$record_dir/update.log"
grep -q 'Starting application: open' "$record_dir/update.log"
stage=verify-auto-restart
for attempt in {1..30}; do
  native_pid="$(pgrep -x DiffBeacon || true)"
  [[ -n "$native_pid" ]] && break
  sleep 1
done
[[ "$native_pid" =~ ^[0-9]+$ ]]
command_line="$(ps -p "$native_pid" -o command=)"
[[ "$command_line" == "$root/Contents/MacOS/DiffBeacon"* ]]
sleep 5
kill -0 "$native_pid"
ps -p "$native_pid" -o pid=,ppid=,command= > "$record_dir/restarted-process.txt"
stage=stop-restarted
# 再起動したのは今回のコピーのプロセスだと確認済みなので、そのプロセスだけを停止する。
kill "$native_pid"
for attempt in {1..30}; do
  if ! kill -0 "$native_pid" 2>/dev/null; then
    break
  fi
  sleep 1
done
if kill -0 "$native_pid" 2>/dev/null; then
  echo "自動再起動したアプリを停止できませんでした。" >&2
  exit 1
fi
if grep -E '\[(ERROR|FATAL)\]|Unhandled exception|Segmentation fault|dyld\[' \
  "$record_dir/update.log" "$record_dir/updater-stdout.log" "$record_dir/updater-stderr.log"; then
  echo "更新適用・再起動中に実行エラーを検出しました。" >&2
  exit 1
fi
printf '{"success":true,"version":"%s","sameVersionApply":true,"runtime":"osx-arm64","restartedPid":%s}\n' \
  "$version" "$native_pid" > "$record_dir/result.json"
printf '更新適用・自動再起動の検証記録: %s\n' "$record_dir"
