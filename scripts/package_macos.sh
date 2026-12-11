#!/usr/bin/env bash
set -euo pipefail
repo_root="$(cd "$(dirname "$0")/.." && pwd)"
cd "$repo_root"
if [[ "${1:-}" != --scratch-task ]]; then
    preflight_only=""
    if [[ "${1:-}" == --preflight-only ]]; then
        preflight_only=--preflight-only
        shift
    fi
    output="${1:?Usage: bash scripts/package_macos.sh [--preflight-only] NEW_OUTPUT_DIRECTORY}"
    [[ "$#" -eq 1 ]] || { echo 'Unexpected package argument' >&2; exit 1; }
    [[ ! -e "$output" && ! -L "$output" ]] || { echo 'Use a new output directory' >&2; exit 1; }
    python3 scripts/macos_release_scratch.py "$repo_root" "$repo_root/scripts/package_macos.sh" "$output" ${preflight_only:+"$preflight_only"}
    if [[ -z "$preflight_only" ]]; then
        echo "MAC_PACKAGE_OK output=$output"
    fi
    exit 0
fi
scratch="$2"
output="$3"
phase_start=$SECONDS
release_phase() { echo "MAC_RELEASE_PHASE phase=$1 elapsedSeconds=$((SECONDS-phase_start))"; phase_start=$SECONDS; }
preflight_only="${4:-}"
[[ -z "$preflight_only" || "$preflight_only" == --preflight-only ]] || { echo 'Unexpected worker argument' >&2; exit 1; }
[[ "$(uname -m)" == arm64 ]] || { echo 'This candidate targets Apple Silicon only' >&2; exit 1; }
# Native receipt and signing status precede even Swift tests. CI can still
# create its existing non-fixed candidate; that is not fixed-signing acceptance.
probe_args=()
if [[ "${AIBOT_MAC_SIGN_MODE:-auto}" != fixed ]]; then
    if [[ "$preflight_only" == --preflight-only ]]; then
        echo 'Formal preflight-only requires AIBOT_MAC_SIGN_MODE=fixed; CI/development builds retain their existing mode.' >&2
        exit 1
    fi
    probe_args+=(--allow-nonfixed)
fi
source_commit="${AIBOT_RELEASE_SOURCE:-${GITHUB_SHA:-$(git rev-parse HEAD)}}"
python3 scripts/native_release_preflight.py native-probe --repo "$repo_root" --source "$source_commit" --platform macos ${probe_args[@]+"${probe_args[@]}"}
. "$repo_root/scripts/macos_signing.sh"
python3 scripts/check_version.py --component bridge
python3 scripts/check_public_content.py
python3 scripts/collect_distribution_materials.py verify
# Both modes consume a fresh status in this same lease; no stale pass can
# authorize signing or bypass the normal build and exact signature verification.
echo "MAC_PACKAGE_PREFLIGHT_OK source=$source_commit; fixedSignatureMode=$sign_mode; buildStarted=false; nativeAcceptance=false"
release_phase preflight
if [[ "$preflight_only" == --preflight-only ]]; then exit 0; fi
# Reuse only a recent protected and exact-tree native CI receipt. When the
# receipt is missing, stale, failed, or does not cover this source, test locally.
if python3 scripts/ci_scope.py --native-receipt macos --head "$source_commit"; then
    echo "MAC_SWIFT_TEST_CI_REUSED source=$source_commit"
else
    swift test --package-path mac-app --scratch-path "$scratch/swift"
fi
release_phase swift-test-or-verified-ci
stage="$scratch/stage"
bash scripts/build_macos_app.sh --scratch-task "$scratch" "$stage/AIBotBridge.app"
release_phase signed-release-app
signature="$(codesign --display --verbose=4 "$stage/AIBotBridge.app" 2>&1)"
if [[ "$signature" == *'Signature=adhoc'* ]]; then
    signing=adhoc
else
    signing=certificate
fi
printf '{"mode":"%s","notarized":false}\n' "$signing" > "$stage/MAC_SIGNING.json"
python3 scripts/test_flash_tool_bundle.py
cp LICENSE THIRD_PARTY_NOTICES.md "$stage/"
cp docs/MAC_PACKAGE.md "$stage/README.md"
version="$(tr -d '\r\n' < VERSION)"
archive_name="$(python3 scripts/artifact_names.py macos "$version")"
archive="$scratch/$archive_name"
(cd "$stage" && find . -type f ! -name FILES.sha256 -exec shasum -a 256 {} \; > FILES.sha256)
ditto -c -k "$stage" "$archive"
unpacked="$scratch/unpacked"
mkdir "$unpacked"
ditto -x -k "$archive" "$unpacked"
(cd "$unpacked" && shasum -a 256 -c FILES.sha256)
lipo "$unpacked/AIBotBridge.app/Contents/MacOS/AIBotBridge" -verify_arch arm64
plutil -lint "$unpacked/AIBotBridge.app/Contents/Info.plist"
codesign --verify --deep --strict --verbose=2 "$unpacked/AIBotBridge.app"
"$unpacked/AIBotBridge.app/Contents/MacOS/AIBotBridge" --self-test-flash-tool
(cd "$scratch" && shasum -a 256 "$archive_name" > "$archive_name.sha256")
mkdir -p "$(dirname "$output")"
mkdir "$output"
cp "$archive" "$archive.sha256" "$output/"
(cd "$output" && shasum -a 256 -c "$archive_name.sha256")
release_phase archive-and-strict-verification
echo "MAC_PACKAGE_VERIFIED zip=$output/$archive_name; signing=$signing; not notarized; interactive acceptance pending"
