AI Widget
=========

A small always-on-top widget that shows what Claude Code and Codex are doing:
working / waiting for you / done, plus usage limits.

Requirements: Windows 10 or 11 (64-bit). Nothing else: .NET is bundled.

Install:   unzip anywhere, double-click Install.cmd
           (if Windows SmartScreen asks: More info -> Run anyway).
           Then restart running Claude Code / Codex sessions.
Uninstall: double-click Uninstall.cmd.

The widget is copied to %LOCALAPPDATA%\Programs\AiWidget and starts with Windows
(can be turned off from its right-click menu). Hooks are added to
~/.claude/settings.json and ~/.codex/hooks.json; your other hooks are kept.
