#!/bin/bash
# Run on a Mac with a Developer ID Application identity and a notarytool keychain profile.
# Usage: bash scripts/sign_macos.sh path/to/ci.zip path/to/new-release.zip
set -euo pipefail
: "${MACOS_SIGNING_IDENTITY:?Set the Developer ID Application identity}"
: "${NOTARY_PROFILE:?Set the notarytool keychain profile name}"
[[ $# == 2 && -f "$1" && ! -e "$2" && "$2" == *.zip ]] || exit 2
stage=$(mktemp -d)
trap 'rm -rf -- "$stage"' EXIT
ditto -x -k "$1" "$stage"
app="$stage/LunifierMac.app"
[[ -d "$app" && ! -L "$app" ]]
lipo "$app/Contents/MacOS/LunifierMac" -verify_arch arm64 x86_64
codesign --force --options runtime --timestamp --sign "$MACOS_SIGNING_IDENTITY" "$app"
codesign --verify --deep --strict --verbose=2 "$app"
ditto -c -k --keepParent "$app" "$stage/submission.zip"
xcrun notarytool submit "$stage/submission.zip" --keychain-profile "$NOTARY_PROFILE" --wait
xcrun stapler staple "$app"
xcrun stapler validate "$app"
spctl --assess --type execute --verbose=2 "$app"
ditto -c -k --keepParent "$app" "$2"
