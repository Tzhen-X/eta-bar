#!/usr/bin/env bash
set -euo pipefail

SCRIPT_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
MACOS_DIR="$(cd "$SCRIPT_DIR/.." && pwd)"
REPO_ROOT="$(cd "$MACOS_DIR/.." && pwd)"
CORE_SRC_DIR="$REPO_ROOT/core"

INSTALL_TO_APPLICATIONS=0
OUTPUT_DIR="$MACOS_DIR/dist"

while [[ $# -gt 0 ]]; do
  case "$1" in
    --install)
      INSTALL_TO_APPLICATIONS=1
      shift
      ;;
    --output-dir)
      OUTPUT_DIR="$2"
      shift 2
      ;;
    *)
      echo "Unknown option: $1" >&2
      exit 1
      ;;
  esac
done

ICON_ICNS="$MACOS_DIR/Resources/AppIcon.icns"
if [[ ! -f "$ICON_ICNS" ]]; then
  echo "Generating AppIcon.icns..."
  python3 "$MACOS_DIR/scripts/generate-icon.py" --output "$ICON_ICNS"
fi

echo "Building EtaBarApp (release)..."
swift build --package-path "$MACOS_DIR" -c release \
  -Xswiftc -file-prefix-map -Xswiftc "$REPO_ROOT=/src/eta-bar"

BIN_DIR="$(swift build --package-path "$MACOS_DIR" -c release --show-bin-path)"
BIN_PATH="$BIN_DIR/EtaBarApp"
if [[ ! -x "$BIN_PATH" ]]; then
  echo "Built binary not found at $BIN_PATH" >&2
  exit 1
fi

APP_BUNDLE="$OUTPUT_DIR/eta-bar.app"
rm -rf "$APP_BUNDLE"
mkdir -p "$APP_BUNDLE/Contents/MacOS"
mkdir -p "$APP_BUNDLE/Contents/Resources/core/src"

cp "$BIN_PATH" "$APP_BUNDLE/Contents/MacOS/EtaBarApp"
chmod +x "$APP_BUNDLE/Contents/MacOS/EtaBarApp"
strip -S "$APP_BUNDLE/Contents/MacOS/EtaBarApp"
cp "$MACOS_DIR/Resources/Info.plist" "$APP_BUNDLE/Contents/Info.plist"
cp "$ICON_ICNS" "$APP_BUNDLE/Contents/Resources/AppIcon.icns"
cp "$REPO_ROOT/LICENSE" "$APP_BUNDLE/Contents/Resources/LICENSE.txt"

# Embed the zero-dependency core/ snapshot & MCP engine using an explicit module allowlist.
REQUIRED_CORE_MODULES=(
  cli.mjs
  eta-engine.mjs
  mcp-server.mjs
  snapshot.mjs
  store.mjs
  t3-adapter.mjs
)

if [[ ! -f "$CORE_SRC_DIR/package.json" || -L "$CORE_SRC_DIR/package.json" ]]; then
  echo "Required core/package.json missing or symlinked: $CORE_SRC_DIR/package.json" >&2
  exit 1
fi
cp "$CORE_SRC_DIR/package.json" "$APP_BUNDLE/Contents/Resources/core/package.json"

for module in "${REQUIRED_CORE_MODULES[@]}"; do
  src_file="$CORE_SRC_DIR/src/$module"
  if [[ ! -f "$src_file" || -L "$src_file" ]]; then
    echo "Required core module missing or symlinked: $src_file" >&2
    exit 1
  fi
  cp "$src_file" "$APP_BUNDLE/Contents/Resources/core/src/$module"
done
chmod +x "$APP_BUNDLE/Contents/Resources/core/src/cli.mjs"

codesign --force --deep --sign - "$APP_BUNDLE"

echo "Built $APP_BUNDLE"

if [[ "$INSTALL_TO_APPLICATIONS" -eq 1 ]]; then
  TARGET_APP="/Applications/eta-bar.app"
  rm -rf "$TARGET_APP"
  ditto "$APP_BUNDLE" "$TARGET_APP"
  echo "Installed $TARGET_APP"
fi
