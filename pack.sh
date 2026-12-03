#!/bin/bash
# Builds the standalone macOS package dist/AiWidget-macos-<arch>.zip:
# AiWidget.app (.NET bundled, aiw-hook inside) plus the setup scripts from setup-mac/.
#   ./pack.sh          for this Mac's architecture
#   ./pack.sh arm64    Apple Silicon
#   ./pack.sh x64      Intel
# Best run on a Mac (codesign, ditto). From Windows it still builds the zip; install.sh then signs the app on the Mac.
set -euo pipefail

ROOT="$(cd "$(dirname "$0")" && pwd)"
ARCH="${1:-$(uname -m)}"
case "$ARCH" in
    arm64|aarch64) RID=osx-arm64; ARCH=arm64 ;;
    x64|x86_64)    RID=osx-x64;   ARCH=x64 ;;
    *) echo "Unknown architecture '$ARCH' (use arm64 or x64)" >&2; exit 1 ;;
esac

VERSION="1.0"
DIST="$ROOT/dist"
STAGE="$DIST/AiWidget"
APP="$STAGE/AiWidget.app"
BIN="$APP/Contents/MacOS"
# Separate bin/obj so the package build never touches the normal build outputs.
BUILD="$DIST/.build-$RID"
ZIP="$DIST/AiWidget-macos-$ARCH.zip"

rm -rf "$STAGE"
mkdir -p "$BIN" "$APP/Contents/Resources"

# AiwPack=true keeps these inner builds from running the Windows pack step.
common=(-c Release -r "$RID" --self-contained true -o "$BIN" --artifacts-path "$BUILD" -p:AiwPack=true --nologo -v q)
echo "Publishing widget ($RID)..."
dotnet publish "$ROOT/AiWidget/AiWidget.csproj" "${common[@]}"
echo "Publishing hook ($RID)..."
dotnet publish "$ROOT/AiWidget.Hook/AiWidget.Hook.csproj" "${common[@]}"

rm -f "$BIN"/*.pdb
sed "s/__VERSION__/$VERSION/g" "$ROOT/macos/Info.plist" > "$APP/Contents/Info.plist"
chmod +x "$BIN/AiWidget" "$BIN/aiw-hook"

# Apple Silicon only runs signed code: an ad-hoc signature is enough for apps you build yourself.
if command -v codesign >/dev/null 2>&1; then
    codesign --force --deep --sign - "$APP"
fi

cp "$ROOT/setup-mac/"* "$STAGE/"
chmod +x "$STAGE/"*.sh

rm -f "$ZIP"
if command -v ditto >/dev/null 2>&1; then
    ditto -c -k --keepParent "$STAGE" "$ZIP"
elif command -v zip >/dev/null 2>&1; then
    (cd "$DIST" && zip -qry "$ZIP" AiWidget)
elif [ -x /c/Windows/System32/tar.exe ]; then
    # Git Bash on Windows: the system bsdtar writes zip files.
    (cd "$DIST" && /c/Windows/System32/tar.exe -a -cf "$(basename "$ZIP")" AiWidget)
else
    echo "No zip tool found (ditto, zip or Windows tar)." >&2
    exit 1
fi
rm -rf "$STAGE"

echo "Package: $ZIP ($(du -h "$ZIP" | cut -f1))"
