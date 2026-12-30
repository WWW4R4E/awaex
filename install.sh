#!/usr/bin/env bash
# Install awaex from a GitHub Release (Linux x64 / macOS arm64).
# Usage: ./install.sh [--tag vX.Y.Z] [--repo OWNER/REPO] [--uninstall]
set -euo pipefail

REPO='WWW4R4E/awaex'
TAG=''
UNINSTALL=0

usage() {
  cat <<'EOF'
Usage: ./install.sh [options]
  --tag TAG       Release tag (default: latest)
  --repo REPO     GitHub owner/repo (default: WWW4R4E/awaex)
  --uninstall     Remove an installation made by this script
  -h, --help      Show this help
EOF
}

while [ $# -gt 0 ]; do
  case "$1" in
    --tag) TAG="${2:?--tag requires a value}"; shift 2 ;;
    --repo) REPO="${2:?--repo requires a value}"; shift 2 ;;
    --uninstall) UNINSTALL=1; shift ;;
    -h|--help) usage; exit 0 ;;
    *) echo "Unknown option: $1" >&2; usage; exit 1 ;;
  esac
done

for cmd in curl; do
  command -v "$cmd" >/dev/null 2>&1 || { echo "Missing required command: $cmd" >&2; exit 1; }
done

BIN_DIR="$HOME/.local/bin"
DATA_DIR="${XDG_DATA_HOME:-$HOME/.local/share}"

linux_paths() {
  LIB_DIR="$HOME/.local/lib/awaex"
  APP_DIR="$DATA_DIR/applications"
  ICON_DIR="$DATA_DIR/icons/hicolor/512x512/apps"
}

macos_app_dir() {
  if [ -w /Applications ]; then
    printf '%s' '/Applications/awaex.app'
  else
    printf '%s' "$HOME/Applications/awaex.app"
  fi
}

uninstall() {
  case "$(uname -s)" in
    Linux)
      linux_paths
      rm -rf "$LIB_DIR" "$BIN_DIR/awaex" "$APP_DIR/awaex.desktop" "$ICON_DIR/awaex.png"
      command -v update-desktop-database >/dev/null 2>&1 && update-desktop-database "$APP_DIR" 2>/dev/null || true
      echo "Removed awaex Linux installation."
      ;;
    Darwin)
      for d in /Applications/awaex.app "$HOME/Applications/awaex.app"; do
        [ -e "$d" ] && rm -rf "$d"
      done
      rm -f "$BIN_DIR/awaex"
      echo "Removed awaex macOS installation."
      ;;
    *) echo "Unsupported OS: $(uname -s)" >&2; exit 1 ;;
  esac
}

if [ "$UNINSTALL" -eq 1 ]; then
  uninstall
  exit 0
fi

case "$(uname -s)" in
  Linux)  OS='linux';  ARCH='x64';   ASSET_SUFFIX='linux-x64.tar.gz' ;;
  Darwin) OS='macos';  ARCH='arm64'; ASSET_SUFFIX='osx-arm64.zip' ;;
  *) echo "Unsupported OS: $(uname -s)" >&2; exit 1 ;;
esac

machine="$(uname -m)"
case "$OS:$machine" in
  linux:x86_64|linux:amd64) ;;
  macos:arm64|macos:aarch64) ;;
  *) echo "Unsupported architecture for $OS: $machine" >&2; exit 1 ;;
esac

case "$OS" in
  linux)  command -v tar   >/dev/null 2>&1 || { echo "Missing required command: tar" >&2; exit 1; } ;;
  macos)  command -v unzip >/dev/null 2>&1 || { echo "Missing required command: unzip" >&2; exit 1; } ;;
esac

API="https://api.github.com/repos/$REPO/releases/$( [ -n "$TAG" ] && echo "tags/$TAG" || echo 'latest' )"
echo "Querying GitHub release: $API"
JSON="$(curl -fsSL -H 'Accept: application/vnd.github+json' -H 'User-Agent: awaex-installer' "$API")"

TAG="$(printf '%s' "$JSON" \
  | grep -o '"tag_name"[[:space:]]*:[[:space:]]*"[^"]*"' \
  | head -n 1 | sed 's/.*"\([^"]*\)"$/\1/')"
[ -n "$TAG" ] || { echo "Failed to resolve release tag" >&2; exit 1; }

ASSET_NAME="awaex-${TAG#v}-$ASSET_SUFFIX"
ASSET_URL="$(printf '%s' "$JSON" \
  | grep -o '"browser_download_url"[[:space:]]*:[[:space:]]*"[^"]*"' \
  | sed 's/.*"\(https[^"]*\)"$/\1/' \
  | grep -F "/$ASSET_NAME" | head -n 1)"
[ -n "$ASSET_URL" ] || { echo "Release $TAG does not contain $ASSET_NAME" >&2; exit 1; }

TMP="$(mktemp -d)"
trap 'rm -rf "$TMP"' EXIT
PKG="$TMP/$ASSET_NAME"

verify_sha256() {
  local file="$1" name="$2" expected actual
  local sums="$TMP/SHA256SUMS.txt"
  if ! curl -fsSL -H 'User-Agent: awaex-installer' \
      "https://github.com/$REPO/releases/download/$TAG/SHA256SUMS.txt" -o "$sums" 2>/dev/null; then
    echo 'Warning: SHA256SUMS.txt unavailable, skipping checksum verification.' >&2
    return 0
  fi
  expected="$(awk -v n="$name" '{f=$2; sub(/^\*/, "", f); if (f==n) {print $1; exit}}' "$sums")"
  [ -n "$expected" ] || { echo "Warning: no SHA256 entry for $name" >&2; return 0; }
  if command -v sha256sum >/dev/null 2>&1; then
    actual="$(sha256sum "$file" | awk '{print $1}')"
  else
    actual="$(shasum -a 256 "$file" | awk '{print $1}')"
  fi
  [ "$expected" = "$actual" ] || { echo "SHA256 mismatch for $name" >&2; exit 1; }
  echo 'SHA256 verified.'
}

echo "Downloading $ASSET_NAME ..."
curl -fsSL -H 'User-Agent: awaex-installer' "$ASSET_URL" -o "$PKG"
verify_sha256 "$PKG" "$ASSET_NAME"

mkdir -p "$BIN_DIR"

case "$OS" in
  linux)
    linux_paths
    mkdir -p "$TMP/extract"
    tar -xzf "$PKG" -C "$TMP/extract"
    rm -rf "$LIB_DIR"
    mkdir -p "$LIB_DIR" "$APP_DIR" "$ICON_DIR"
    cp -a "$TMP/extract/." "$LIB_DIR/"

    cat > "$BIN_DIR/awaex" <<EOF
#!/bin/sh
export LD_LIBRARY_PATH="\$LD_LIBRARY_PATH:$LIB_DIR"
exec "$LIB_DIR/awaex.Desktop" "\$@"
EOF
    chmod +x "$BIN_DIR/awaex"

    cat > "$APP_DIR/awaex.desktop" <<EOF
[Desktop Entry]
Type=Application
Name=awaex
Comment=Rex cross-platform terminal client
Exec="$BIN_DIR/awaex"
Icon=awaex
Categories=System;TerminalEmulator;
Terminal=false
EOF

    if curl -fsSL "https://raw.githubusercontent.com/$REPO/$TAG/icon.png" -o "$ICON_DIR/awaex.png" 2>/dev/null; then
      :
    else
      echo 'Warning: could not download icon.png, desktop entry will use a fallback icon.' >&2
    fi
    command -v update-desktop-database >/dev/null 2>&1 && update-desktop-database "$APP_DIR" 2>/dev/null || true
    command -v gtk-update-icon-cache >/dev/null 2>&1 && gtk-update-icon-cache -f -t "$DATA_DIR/icons/hicolor" 2>/dev/null || true
    echo "Installed awaex $TAG to $LIB_DIR"
    echo "Desktop entry: $APP_DIR/awaex.desktop"
    ;;

  macos)
    unzip -q "$PKG" -d "$TMP/extract"
    APP_DEST="$(macos_app_dir)"
    rm -rf "$APP_DEST"
    mkdir -p "$(dirname "$APP_DEST")"
    if [ ! -d "$TMP/extract/awaex.app" ]; then
      echo "Expected awaex.app in archive but not found" >&2
      exit 1
    fi
    mv "$TMP/extract/awaex.app" "$APP_DEST"
    # Release .app is ad-hoc signed; drop quarantine so Gatekeeper does not block it.
    xattr -dr com.apple.quarantine "$APP_DEST" 2>/dev/null || true

    # Launch through the .app bundle (Launch Services), not the raw Mach-O binary,
    # so macOS associates the process with the app's Dock icon and bundle identity.
    cat > "$BIN_DIR/awaex" <<EOF
#!/bin/sh
exec /usr/bin/open -a "$APP_DEST" --args "\$@"
EOF
    chmod +x "$BIN_DIR/awaex"
    echo "Installed awaex $TAG to $APP_DEST"
    ;;
esac

case ":$PATH:" in
  *":$BIN_DIR:"*) ;;
  *) echo "Note: add $BIN_DIR to PATH to launch awaex from a terminal." ;;
esac
echo 'Run "awaex" to start.'
