#!/bin/bash
# AI Widget setup for macOS (ready-made build, nothing else needed: .NET is bundled).
# Copies AiWidget.app to ~/Applications, registers the Claude Code / Codex hooks
# (other hooks are kept, settings.json is backed up), turns on "open at login" and starts the widget.
#   bash install.sh              install / update
#   bash install.sh --uninstall  remove hooks, login item and the app
#   bash install.sh --update     run by the widget itself for a downloaded update: leaves "open at login" as it is,
#                                logs to ~/Library/Application Support/AiWidget/update.log and starts the old
#                                version again if it fails
set -euo pipefail

HERE="$(cd "$(dirname "$0")" && pwd)"
TARGET="$HOME/Applications/AiWidget.app"
OLD="$HOME/Applications/AiWidget.old.app"
HOOK="$TARGET/Contents/MacOS/aiw-hook"
LABEL="com.aiwidget.widget"
AGENT="$HOME/Library/LaunchAgents/$LABEL.plist"
MODE="${1:-}"

if [ "$MODE" = "--update" ]; then
    LOG_DIR="$HOME/Library/Application Support/AiWidget"
    mkdir -p "$LOG_DIR"
    exec >"$LOG_DIR/update.log" 2>&1
    date
    # Don't leave the user without a widget: on any failure put the previous version back and start it.
    restore() {
        echo "Update failed."
        if [ ! -d "$TARGET" ] && [ -d "$OLD" ]; then mv "$OLD" "$TARGET"; fi
        if [ -d "$TARGET" ]; then open "$TARGET" || true; fi
    }
    trap restore ERR
    # The widget exits by itself right after starting this script: give it a moment to save its state.
    for _ in $(seq 1 20); do pgrep -x AiWidget >/dev/null || break; sleep 0.5; done
fi

pkill -x AiWidget 2>/dev/null || true
sleep 0.3

if [ "$MODE" = "--uninstall" ]; then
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
rm -rf "$OLD"
if [ -d "$TARGET" ]; then mv "$TARGET" "$OLD"; fi
cp -R "$HERE/AiWidget.app" "$TARGET"
rm -rf "$OLD"

# Downloaded files carry the quarantine mark: without a paid Apple signature Gatekeeper would refuse to open the app.
xattr -dr com.apple.quarantine "$TARGET" 2>/dev/null || true
chmod +x "$TARGET/Contents/MacOS/AiWidget" "$HOOK"
# Apple Silicon only runs signed code: sign it ad hoc for this Mac (also covers packages built on Windows).
codesign --force --deep --sign - "$TARGET" >/dev/null 2>&1 || echo "Note: codesign failed; the app may not start on Apple Silicon."

echo "Registering hooks..."
"$HOOK" install

# Open at login (can be turned off from the widget's right-click menu). An update keeps the user's choice.
if [ "$MODE" != "--update" ]; then
    mkdir -p "$(dirname "$AGENT")"
    cat > "$AGENT" <<PLIST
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
PLIST
fi

open "$TARGET"
echo "Done. AI Widget is running (right-click it for settings, or use its menu bar icon)."
if [ "$MODE" != "--update" ]; then echo "Restart running Claude Code / Codex sessions so they pick up the hooks."; fi
