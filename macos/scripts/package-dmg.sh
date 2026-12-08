#!/usr/bin/env bash
set -euo pipefail

SCRIPT_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
MACOS_DIR="$(cd "$SCRIPT_DIR/.." && pwd)"
REPO_ROOT="$(cd "$MACOS_DIR/.." && pwd)"
INFO_PLIST="$MACOS_DIR/Resources/Info.plist"

OUTPUT_DIR="$MACOS_DIR/dist"
VERSION=""
ARCH="$(uname -m)"
SKIP_BUILD=0

while [[ $# -gt 0 ]]; do
  case "$1" in
    --output-dir)
      [[ $# -ge 2 ]] || { echo "Missing value for --output-dir" >&2; exit 1; }
      OUTPUT_DIR="$2"
      shift 2
      ;;
    --version)
      [[ $# -ge 2 ]] || { echo "Missing value for --version" >&2; exit 1; }
      VERSION="$2"
      shift 2
      ;;
    --arch)
      [[ $# -ge 2 ]] || { echo "Missing value for --arch" >&2; exit 1; }
      ARCH="$2"
      shift 2
      ;;
    --skip-build)
      SKIP_BUILD=1
      shift
      ;;
    -h|--help)
      cat <<'EOF'
Usage: package-dmg.sh [options]

Options:
  --output-dir <dir>  Output directory for .dmg and .sha256 (default: macos/dist)
  --version <ver>     Version label (default: CFBundleShortVersionString from Info.plist)
  --arch <arch>       Architecture label in filename (default: uname -m)
  --skip-build        Package existing <output-dir>/eta-bar.app without rebuilding
EOF
      exit 0
      ;;
    *)
      echo "Unknown option: $1" >&2
      exit 1
      ;;
  esac
done

if [[ -z "$VERSION" ]]; then
  VERSION="$(/usr/libexec/PlistBuddy -c 'Print :CFBundleShortVersionString' "$INFO_PLIST" 2>/dev/null || echo '0.2.0')"
fi

mkdir -p "$OUTPUT_DIR"
OUTPUT_DIR="$(cd "$OUTPUT_DIR" && pwd)"

STAGING_DIR="$(mktemp -d "${TMPDIR:-/tmp}/eta-bar-dmg.XXXXXX")"
SCAN_TMP="$(mktemp -d "${TMPDIR:-/tmp}/eta-bar-scan.XXXXXX")"
cleanup() {
  rm -rf "$STAGING_DIR" "$SCAN_TMP"
}
trap cleanup EXIT

if [[ "$SKIP_BUILD" -eq 1 ]]; then
  SOURCE_APP="$OUTPUT_DIR/eta-bar.app"
  if [[ ! -d "$SOURCE_APP" ]]; then
    echo "Expected existing bundle at $SOURCE_APP when using --skip-build" >&2
    exit 1
  fi
  ditto "$SOURCE_APP" "$STAGING_DIR/eta-bar.app"
else
  bash "$SCRIPT_DIR/build-app.sh" --output-dir "$STAGING_DIR"
fi

STAGED_APP="$STAGING_DIR/eta-bar.app"
if [[ ! -d "$STAGED_APP" || -L "$STAGED_APP" ]]; then
  echo "Staged bundle not found or is a symlink at $STAGED_APP" >&2
  exit 1
fi

codesign --verify --deep --strict "$STAGED_APP"

# Reject any symlink inside $STAGED_APP before checking bundle contents.
APP_SYMLINK_LIST="$SCAN_TMP/app-symlinks.nul"
if ! find -P "$STAGED_APP" -type l -print0 > "$APP_SYMLINK_LIST"; then
  echo "Failed to scan symlinks inside $STAGED_APP" >&2
  exit 1
fi
if [[ -s "$APP_SYMLINK_LIST" ]]; then
  echo "Unexpected symlink(s) inside $STAGED_APP:" >&2
  tr '\0' '\n' < "$APP_SYMLINK_LIST" >&2
  exit 1
fi

REQUIRED_CORE_MODULES=(
  cli.mjs
  eta-engine.mjs
  mcp-server.mjs
  snapshot.mjs
  store.mjs
  t3-adapter.mjs
)

for rel_path in \
  "Contents/Resources/LICENSE.txt" \
  "Contents/Resources/core/package.json"; do
  target="$STAGED_APP/$rel_path"
  if [[ ! -f "$target" || -L "$target" ]]; then
    echo "Required bundle file missing or symlinked: $target" >&2
    exit 1
  fi
done

for module in "${REQUIRED_CORE_MODULES[@]}"; do
  target="$STAGED_APP/Contents/Resources/core/src/$module"
  if [[ ! -f "$target" || -L "$target" ]]; then
    echo "Required bundled core module missing or symlinked: $target" >&2
    exit 1
  fi
done

# Enforce strict allowlists in Contents/Resources/core and core/src including hidden dotfiles.
CORE_ROOT_LIST="$SCAN_TMP/core-root-entries.nul"
if ! find -P "$STAGED_APP/Contents/Resources/core" -mindepth 1 -maxdepth 1 -print0 > "$CORE_ROOT_LIST"; then
  echo "Failed to enumerate bundled core root directory" >&2
  exit 1
fi
while IFS= read -r -d '' core_entry; do
  core_base="$(basename "$core_entry")"
  case "$core_base" in
    package.json)
      if [[ ! -f "$core_entry" || -L "$core_entry" ]]; then
        echo "Invalid core/package.json entry: $core_entry" >&2
        exit 1
      fi
      ;;
    src)
      if [[ ! -d "$core_entry" || -L "$core_entry" ]]; then
        echo "Invalid core/src entry: $core_entry" >&2
        exit 1
      fi
      ;;
    *)
      echo "Unexpected entry in bundled core/: $core_entry" >&2
      exit 1
      ;;
  esac
done < "$CORE_ROOT_LIST"

CORE_SRC_LIST="$SCAN_TMP/core-src-entries.nul"
if ! find -P "$STAGED_APP/Contents/Resources/core/src" -mindepth 1 -maxdepth 1 -print0 > "$CORE_SRC_LIST"; then
  echo "Failed to enumerate bundled core/src directory" >&2
  exit 1
fi
while IFS= read -r -d '' existing; do
  if [[ ! -f "$existing" || -L "$existing" ]]; then
    echo "Unexpected non-file entry in bundled core/src: $existing" >&2
    exit 1
  fi
  base_name="$(basename "$existing")"
  allowed=0
  for module in "${REQUIRED_CORE_MODULES[@]}"; do
    if [[ "$base_name" == "$module" ]]; then
      allowed=1
      break
    fi
  done
  if [[ "$allowed" -ne 1 ]]; then
    echo "Unexpected file in bundled core/src: $existing" >&2
    exit 1
  fi
done < "$CORE_SRC_LIST"

# Scan all regular files inside $STAGED_APP (without following symlinks) for personal paths.
APP_FILE_LIST="$SCAN_TMP/app-files.nul"
if ! find -P "$STAGED_APP" -type f -print0 > "$APP_FILE_LIST"; then
  echo "Failed to enumerate regular files inside $STAGED_APP" >&2
  exit 1
fi
while IFS= read -r -d '' staged_file; do
  grep_rc=0
  LC_ALL=C grep -a -E '/Users/[^/]+/|/home/[^/]+/' "$staged_file" >/dev/null || grep_rc=$?
  if [[ "$grep_rc" -eq 0 ]]; then
    echo "Personal build path leaked into $staged_file" >&2
    exit 1
  elif [[ "$grep_rc" -ne 1 ]]; then
    echo "Path leak scan failed (exit $grep_rc) on $staged_file" >&2
    exit 1
  fi
done < "$APP_FILE_LIST"

cp "$REPO_ROOT/LICENSE" "$STAGING_DIR/LICENSE.txt"
ln -s /Applications "$STAGING_DIR/Applications"

# Allow ONLY $STAGING_DIR/Applications -> /Applications inside $STAGING_DIR.
STAGING_SYMLINK_LIST="$SCAN_TMP/staging-symlinks.nul"
if ! find -P "$STAGING_DIR" -type l -print0 > "$STAGING_SYMLINK_LIST"; then
  echo "Failed to scan symlinks inside $STAGING_DIR" >&2
  exit 1
fi
while IFS= read -r -d '' symlink_path; do
  if [[ "$symlink_path" != "$STAGING_DIR/Applications" ]]; then
    echo "Unexpected symlink inside $STAGING_DIR: $symlink_path" >&2
    exit 1
  fi
  link_target="$(readlink "$symlink_path")"
  if [[ "$link_target" != "/Applications" ]]; then
    echo "Unexpected Applications symlink target ($link_target) inside $STAGING_DIR" >&2
    exit 1
  fi
done < "$STAGING_SYMLINK_LIST"

DMG_NAME="eta-bar-${VERSION}-macos-${ARCH}.dmg"
DMG_PATH="$OUTPUT_DIR/$DMG_NAME"
rm -f "$DMG_PATH" "${DMG_PATH}.sha256"

attempt=1
max_attempts=3
until /usr/bin/hdiutil create \
  -volname "eta-bar ${VERSION}" \
  -srcfolder "$STAGING_DIR" \
  -ov \
  -format UDZO \
  "$DMG_PATH"; do
  if [[ "$attempt" -ge "$max_attempts" ]]; then
    echo "hdiutil create failed after $attempt attempts" >&2
    exit 1
  fi
  attempt=$((attempt + 1))
  sleep 2
done

(
  cd "$OUTPUT_DIR"
  shasum -a 256 "$DMG_NAME" > "${DMG_NAME}.sha256"
)

echo "Packaged DMG: $DMG_PATH"
echo "Checksum:     ${DMG_PATH}.sha256"
