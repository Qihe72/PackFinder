#!/usr/bin/env bash
set -euo pipefail
cd "$(dirname "$0")/.."
flutter build ios --release --no-codesign
cd build/ios
stage="$(mktemp -d)"
mkdir -p "$stage/Payload"
ditto iphoneos/Runner.app "$stage/Payload/Runner.app"
test -x "$stage/Payload/Runner.app/Runner"
plutil -lint "$stage/Payload/Runner.app/Info.plist"
ditto -c -k --keepParent --norsrc "$stage/Payload" PackFinder-unsigned.ipa
unzip -tq PackFinder-unsigned.ipa
