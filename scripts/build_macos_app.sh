#!/usr/bin/env bash
set -euo pipefail

repo_root="$(cd "$(dirname "$0")/.." && pwd)"
package_root="$repo_root/mac-app"
if [[ "${1:-}" != --scratch-task ]]; then
    app_root="${1:-$repo_root/artifacts/AIBotBridge.app}"
    [[ ! -e "$app_root" && ! -L "$app_root" ]] || { echo "Use a new app output path: $app_root" >&2; exit 1; }
    exec python3 "$repo_root/scripts/macos_release_scratch.py" "$repo_root" "$repo_root/scripts/build_macos_app.sh" "$app_root"
fi
scratch="$2"
final_app="$3"
app_root="$final_app"
if [[ "$final_app" != "$scratch/"* ]]; then
    app_root="$scratch/app/$(basename "$final_app")"
fi
. "$repo_root/scripts/macos_signing.sh"
# Never silently fall back to ad-hoc signing after a fixed identity is selected.
if [[ -e "$app_root" || -L "$app_root" ]]; then
    echo "Use a new app output path: $app_root" >&2
    exit 1
fi
contents="$app_root/Contents"

swift_args=(--package-path "$package_root" --scratch-path "$scratch/swift" -c release)
swift build "${swift_args[@]}"
bin_path="$(swift build "${swift_args[@]}" --show-bin-path)"
mkdir -p "$contents/MacOS"
install -m 755 "$bin_path/AIBotBridge" "$contents/MacOS/AIBotBridge"
install -m 644 "$package_root/Info.plist" "$contents/Info.plist"
mkdir -p "$contents/Resources"
# Preserve SwiftPM's Bundle.module resources in the installed app.
resource_bundle="$bin_path/AIBotBridge_AIBotBridge.bundle"
test -d "$resource_bundle" || { echo "Missing desktop UI resource bundle" >&2; exit 1; }
cp -R "$resource_bundle" "$contents/Resources/"
# System permission purposes belong to Bundle.main, outside the SwiftPM UI bundle.
python3 "$repo_root/scripts/stage_macos_bundle_localizations.py" "$app_root"
python3 "$repo_root/scripts/build_macos_app_icon.py" "$contents/Resources/AppIcon.icns"
install -m 644 "$repo_root/LICENSE" "$repo_root/THIRD_PARTY_NOTICES.md" "$repo_root/docs/MAC-TAB5-CANDIDATE.md" "$contents/Resources/"
mkdir -p "$contents/Resources/licenses/MMKV" "$contents/Resources/licenses/SwiftTerm"
install -m 644 "$package_root/ThirdParty/MMKV-LICENSE.txt" "$contents/Resources/licenses/MMKV/LICENSE.txt"
install -m 644 "$package_root/ThirdParty/SwiftTerm-LICENSE.txt" "$contents/Resources/licenses/SwiftTerm/LICENSE.txt"
mkdir -p "$contents/Resources/licenses/tft-espi"
install -m 644 "$repo_root/licenses/tft-espi/LICENSE.txt" "$contents/Resources/licenses/tft-espi/LICENSE.txt"
mkdir -p "$contents/Resources/licenses/pmo-calendar"
install -m 644 "$repo_root/licenses/pmo-calendar/NOTICE.md" "$contents/Resources/licenses/pmo-calendar/NOTICE.md"
mkdir -p "$contents/Resources/licenses/companion-art"
install -m 644 "$repo_root/licenses/companion-art/NOTICE.md" "$contents/Resources/licenses/companion-art/NOTICE.md"
git -C "$repo_root" rev-parse HEAD > "$contents/Resources/SOURCE_SHA.txt"
if ! git -C "$repo_root" diff --quiet -- mac-app; then
    printf '%s\n' 'working-tree-changes=yes' >> "$contents/Resources/SOURCE_SHA.txt"
fi
python3 "$repo_root/scripts/bundle_flash_tool.py" macos "$contents/Resources/flash-tools"
mkdir -p "$contents/Helpers"
bash "$repo_root/scripts/build_macos_keychain_helper.sh" "$contents/Helpers/AIBotKeychainHelper" "$sign_identity" "$bin_path/AIBotKeychainHelper"
plutil -lint "$contents/Info.plist"
if [[ "$sign_identity" == "-" ]]; then
    echo "Ad-hoc candidate: changed builds may require fresh macOS authorization." >&2
fi
codesign --force --sign "$sign_identity" ${sign_options[@]+"${sign_options[@]}"} --options runtime \
    --entitlements "$package_root/AIBotBridge.entitlements" "$app_root"
codesign --verify --deep --strict --verbose=2 "$app_root"
if [[ "$sign_mode" == fixed ]]; then
    codesign --verify --strict -R="identifier \"io.github.yaoyouzhong.aibot.bridge\" and certificate leaf = H\"$sign_identity\"" "$app_root"
fi

if [[ "$final_app" != "$app_root" ]]; then
    # Standalone builds also stage the bundle until signing succeeds.
    mkdir -p "$(dirname "$final_app")"
    mkdir "$final_app"
    ditto "$app_root" "$final_app"
    codesign --verify --deep --strict "$final_app"
fi
echo "$final_app"
