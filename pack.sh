#!/bin/bash
# Builds the standalone macOS package dist/AiWidget-macos-<arch>.zip:
# AiWidget.app (.NET bundled, aiw-hook inside) plus the setup scripts from setup-mac/.
#   ./pack.sh          for this Mac's architecture
#   ./pack.sh arm64    Apple Silicon
#   ./pack.sh x64      Intel
# Best run on a Mac (codesign, ditto, Native AOT for aiw-hook). From Windows it still builds the zip, with a slower
# ReadyToRun hook; install.sh then signs the app on the Mac.
set -euo pipefail

ROOT="$(cd "$(dirname "$0")" && pwd)"
ARCH="${1:-$(uname -m)}"
case "$ARCH" in
    arm64|aarch64) RID=osx-arm64; ARCH=arm64 ;;
    x64|x86_64)    RID=osx-x64;   ARCH=x64 ;;
    *) echo "Unknown architecture '$ARCH' (use arm64 or x64)" >&2; exit 1 ;;
esac

# Version: $AIW_VERSION (CI sets it from the release tag), else the v* tag on the checked-out commit,
# else the dev version from Directory.Build.props. A leading "v" is dropped: v1.2.3 -> 1.2.3.
VERSION="${AIW_VERSION:-$(git -C "$ROOT" describe --tags --exact-match --match 'v*' 2>/dev/null || true)}"
VERSION="${VERSION#v}"
version_args=()
if [ -n "$VERSION" ]; then
    if ! [[ "$VERSION" =~ ^[0-9]+(\.[0-9]+){1,3}(-[0-9A-Za-z.-]+)?$ ]]; then
        echo "Bad version '$VERSION' (expected e.g. 1.2.3 or 1.2.3-beta)" >&2
        exit 1
    fi
    version_args=(-p:Version="$VERSION")
fi
# macOS bundle versions are numbers only: 1.2.3-beta -> 1.2.3.
BUNDLE_VERSION="${VERSION%%-*}"
BUNDLE_VERSION="${BUNDLE_VERSION:-0.0.0}"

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
common=(-c Release -r "$RID" --self-contained true --artifacts-path "$BUILD" -p:AiwPack=true --nologo -v q ${version_args[@]+"${version_args[@]}"})
echo "Publishing widget ($RID)..."
dotnet publish "$ROOT/AiWidget/AiWidget.csproj" "${common[@]}" -o "$BIN"

# The hook goes to its own folder first and is then copied in. Publishing it straight into the app would let its
# incremental clean delete files its previous publish left there: after a ReadyToRun build that is the whole .NET
# runtime, which the widget needs.
HOOK_OUT="$BUILD/hook-publish"
rm -rf "$HOOK_OUT"
common+=(-o "$HOOK_OUT")
echo "Publishing hook ($RID)..."
# The hook is published as Native AOT (fast startup on every tool call). That only builds on a Mac with the Xcode
# command line tools; elsewhere, or if it fails, fall back to ReadyToRun (works, but starts several times slower).
# AIW_REQUIRE_AOT=1 (CI) turns the fallback off, so a broken AOT build fails instead of shipping the slow hook.
if [ "$(uname -s)" = "Darwin" ] && dotnet publish "$ROOT/AiWidget.Hook/AiWidget.Hook.csproj" "${common[@]}"; then
    :
elif [ "${AIW_REQUIRE_AOT:-}" = "1" ]; then
    echo "Native AOT publish of aiw-hook failed (AIW_REQUIRE_AOT=1: no fallback)." >&2
    exit 1
else
    echo "Warning: Native AOT publish of aiw-hook not possible here, falling back to ReadyToRun." >&2
    dotnet publish "$ROOT/AiWidget.Hook/AiWidget.Hook.csproj" "${common[@]}" -p:PublishAot=false
fi
cp -R "$HOOK_OUT/." "$BIN/"

rm -f "$BIN"/*.pdb
sed "s/__VERSION__/$BUNDLE_VERSION/g" "$ROOT/macos/Info.plist" > "$APP/Contents/Info.plist"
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

echo "Package: $ZIP ($(du -h "$ZIP" | cut -f1), ${VERSION:-dev build})"
