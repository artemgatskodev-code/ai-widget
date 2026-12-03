#!/bin/bash
# Removes AI Widget: hooks, login item and the app (your other hooks are kept).
exec bash "$(cd "$(dirname "$0")" && pwd)/install.sh" --uninstall
