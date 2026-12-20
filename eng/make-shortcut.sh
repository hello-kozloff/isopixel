#!/usr/bin/env bash
# Puts Isopixel.app on the desktop (macOS): a double click builds the Release sample and opens its start menu (--menu).
# The app points at this checkout, so run the script again after moving the repository.
set -euo pipefail
cd "$(dirname "$0")/.."
repo="$(pwd)"
app="${1:-$HOME/Desktop}/Isopixel.app"
id="com.isopixel.launcher"

if [[ -e "$app" ]] && ! grep -q "<string>$id</string>" "$app/Contents/Info.plist" 2>/dev/null; then
  echo "error: $app exists and was not made by this script" >&2
  exit 1
fi
rm -rf "$app"
mkdir -p "$app/Contents/MacOS" "$app/Contents/Resources"

cat >"$app/Contents/Info.plist" <<PLIST
<?xml version="1.0" encoding="UTF-8"?>
<!DOCTYPE plist PUBLIC "-//Apple//DTD PLIST 1.0//EN" "http://www.apple.com/DTDs/PropertyList-1.0.dtd">
<plist version="1.0">
<dict>
  <key>CFBundleName</key><string>Isopixel</string>
  <key>CFBundleIdentifier</key><string>$id</string>
  <key>CFBundleExecutable</key><string>Isopixel</string>
  <key>CFBundleIconFile</key><string>icon</string>
  <key>CFBundlePackageType</key><string>APPL</string>
</dict>
</plist>
PLIST

{
  echo '#!/usr/bin/env bash'
  printf 'repo=%q\n' "$repo"
  cat <<'LAUNCHER'
# Apps started from Finder get a short PATH: the build needs glslangValidator from Homebrew.
export PATH="/opt/homebrew/bin:/usr/local/bin:$PATH"
log="$HOME/Library/Logs/Isopixel.log"
if ! CONFIG=Release "$repo/eng/run.sh" --menu --no-validation >"$log" 2>&1; then
  osascript -e "display alert \"Isopixel did not start\" message \"Log: $log\""
  exit 1
fi
LAUNCHER
} >"$app/Contents/MacOS/Isopixel"
chmod +x "$app/Contents/MacOS/Isopixel"

# Icon: one of the sample's placeholder tiles, drawn by eng/gen-test-sprites.py.
tmp="$(mktemp -d)"
trap 'rm -rf "$tmp"' EXIT
mkdir "$tmp/icon.iconset"
tile="samples/Sample.Character/assets/test/block_brick.png"
for size in 16 32 128 256 512; do
  sips -z $size $size "$tile" --out "$tmp/icon.iconset/icon_${size}x${size}.png" >/dev/null
  sips -z $((size * 2)) $((size * 2)) "$tile" --out "$tmp/icon.iconset/icon_${size}x${size}@2x.png" >/dev/null
done
iconutil -c icns "$tmp/icon.iconset" -o "$app/Contents/Resources/icon.icns"

echo "created $app"
