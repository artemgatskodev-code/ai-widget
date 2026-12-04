#!/bin/bash
# AI Widget setup for macOS (ready-made build, nothing else needed: .NET is bundled).
# Copies AiWidget.app to ~/Applications, registers the Claude Code / Codex hooks
# (other hooks are kept, settings.json is backed up), turns on "open at login" and starts the widget.
#   bash install.sh              install / update
#   bash install.sh --uninstall  remove hooks, login item and the app
set -euo pipefail

HERE="$(cd "$(dirname "$0")" && pwd)"
TARGET="$HOME/Applications/AiWidget.app"
HOOK="$TARGET/Contents/MacOS/aiw-hook"
LABEL="com.aiwidget.widget"
AGENT="$HOME/Library/LaunchAgents/$LABEL.plist"

pkill -x AiWidget 2>/dev/null || true
sleep 0.3

if [ "${1:-}" = "--uninstall" ]; then
    if [ -x "$HOOK" ]; then "$HOOK" uninstall || true; fi
    launchctl bootout "gui/$(id -u)/$LABEL" 2>/dev/null || true
    rm -f "$AGENT"
    rm -rf "$TARGET"
    echo "AI Widget removed."
    exit 0
fi

if [ ! -d "$HERE/AiWidget.app" ]; then
    echo "AiWidget.app not found next to this script ($HERE)." >&2
    exit 1
fi

echo "Copying to $TARGET..."
mkdir -p "$HOME/Applications"
rm -rf "$TARGET"
cp -R "$HERE/AiWidget.app" "$TARGET"

# Downloaded files carry the quarantine mark: without a paid Apple signature Gatekeeper would refuse to open the app.
xattr -dr com.apple.quarantine "$TARGET" 2>/dev/null || true
chmod +x "$TARGET/Contents/MacOS/AiWidget" "$HOOK"
# Apple Silicon only runs signed code: sign it ad hoc for this Mac (also covers packages built on Windows).
codesign --force --deep --sign - "$TARGET" >/dev/null 2>&1 || echo "Note: codesign failed; the app may not start on Apple Silicon."

echo "Registering hooks..."
"$HOOK" install

# Open at login (can be turned off from the widget's right-click menu).
mkdir -p "$(dirname "$AGENT")"
cat > "$AGENT" <<EOF
<?xml version="1.0" encoding="UTF-8"?>
<!DOCTYPE plist PUBLIC "-//Apple//DTD PLIST 1.0//EN" "http://www.apple.com/DTDs/PropertyList-1.0.dtd">
<plist version="1.0">
<dict>
    <key>Label</key><string>$LABEL</string>
    <key>ProgramArguments</key><array><string>/usr/bin/open</string><string>-a</string><string>$TARGET</string></array>
    <key>RunAtLoad</key><true/>
    <key>ProcessType</key><string>Interactive</string>
</dict>
</plist>
EOF

open "$TARGET"
echo "Done. AI Widget is running (right-click it for settings, or use its menu bar icon)."
echo "Restart running Claude Code / Codex sessions so they pick up the hooks."
