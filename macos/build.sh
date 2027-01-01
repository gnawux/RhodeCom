#!/bin/sh
set -eu

root=$(CDPATH= cd -- "$(dirname -- "$0")" && pwd)
app="$root/build/Rhodeus Companion.app"
contents="$app/Contents"

mkdir -p "$contents/MacOS"
cp "$root/Info.plist" "$contents/Info.plist"
xcrun --sdk macosx swiftc -O -swift-version 5 \
    -target "$(uname -m)-apple-macos13.0" \
    -parse-as-library "$root"/Sources/*.swift \
    -o "$contents/MacOS/RhodeusCompanion"
codesign --force --sign - "$app"
printf '%s\n' "$app"
