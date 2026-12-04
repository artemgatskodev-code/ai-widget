AI Widget for macOS
===================

A small always-on-top widget that shows what Claude Code and Codex are doing:
working / waiting for you / done, plus usage limits.

Requirements: macOS 13 or later. Nothing else: .NET is bundled.
Use the package that matches your Mac: arm64 (Apple Silicon, M1 and later) or x64 (Intel).

Install:   unzip, open Terminal in this folder and run:   bash install.sh
           Then restart running Claude Code / Codex sessions.
Uninstall: bash uninstall.sh

The app is copied to ~/Applications/AiWidget.app and opens at login (can be turned off
from its right-click menu). It lives in the menu bar, not in the Dock.
Hooks are added to ~/.claude/settings.json and ~/.codex/hooks.json; your other hooks are kept.
Status files go to ~/Library/Application Support/AiWidget.

The app is not signed by Apple (that needs a paid developer account). install.sh removes the
"downloaded from the internet" mark and signs it for this Mac only, so Gatekeeper lets it run.

Permissions macOS may ask for:
- Keychain: "AiWidget wants to use ... Claude Code-credentials". Claude Code keeps its login
  in the Keychain; the widget reads it to show your usage limits. Choose "Always Allow".
  (It never changes or stores the token.)
- Automation / Accessibility (optional): when several windows of one app are open (e.g. VS Code
  with several projects), clicking a session raises the right window through System Events.
  Without the permission the app still comes to the front, just with its last active window.
  System Settings > Privacy & Security > Accessibility > enable AiWidget.
