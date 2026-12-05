#!/usr/bin/env bash
# Sourced by the existing Mac build/package entries; no credentials or trust changes.
# A local certificate fingerprint is not a credential. Keep this machine's
# choice outside the checkout so CI and other developers remain independent.
identity_file="$HOME/Library/Application Support/AI-bot/local-code-signing-identity.txt"
sign_mode="${AIBOT_MAC_SIGN_MODE:-auto}"
case "$sign_mode" in
    auto|adhoc|fixed) ;;
    *) echo 'AIBOT_MAC_SIGN_MODE must be auto, adhoc, or fixed.' >&2; exit 1 ;;
esac
if [[ "$sign_mode" == adhoc ]]; then
    sign_identity="-"
elif [[ -n "${AIBOT_MAC_SIGN_IDENTITY:-}" ]]; then
    sign_identity="$AIBOT_MAC_SIGN_IDENTITY"
elif [[ -f "$identity_file" ]]; then
    sign_identity="$(cat "$identity_file")"
    if [[ ! "$sign_identity" =~ ^[[:xdigit:]]{40}$ ]]; then
        echo "Invalid local signing fingerprint: $identity_file" >&2
        exit 1
    fi
else
    sign_identity="-"
fi
if [[ "$sign_mode" == fixed && ! "$sign_identity" =~ ^[[:xdigit:]]{40}$ ]]; then
    echo 'Fixed signing requires a pinned 40-character certificate fingerprint (AIBOT_MAC_SIGN_IDENTITY or local identity file).' >&2
    exit 1
fi
sign_options=()
if [[ "$sign_mode" == fixed ]]; then sign_options+=(--timestamp=none); fi
if [[ "$sign_identity" != '-' && -n "${AIBOT_MAC_SIGN_KEYCHAIN:-}" ]]; then
    sign_options+=(--keychain "$AIBOT_MAC_SIGN_KEYCHAIN")
fi
if [[ "$sign_mode" == fixed ]]; then
    python3 "$repo_root/scripts/native_release_preflight.py" macos-signing --fingerprint "$sign_identity"
fi
