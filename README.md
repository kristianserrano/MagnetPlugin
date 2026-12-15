# MagnetPlugin

Logi Options+ plugin (macOS) that dynamically reads keyboard shortcuts and window layouts from Magnet 3.x and exposes them both as individual command actions grouped by axis and section (`Horizontal` / `Vertical` → `Group 1`, `Group 2`, …) and as a dynamic folder with Magnet blue keys and plain-text axis and group navigation.

## Features

- Reads live Magnet 3.x preferences (`~/Library/Preferences/com.crowdcafe.windowmagnet.plist`) via `/usr/bin/plutil` and falls back to Magnet's bundled default JSON files (`/Applications/Magnet.app/Contents/Resources/`) when no user preferences exist yet.
- Automatically watches Magnet's preferences for changes and refreshes actions and folder pages without restarting Logi Options+ (and provides a manual **Refresh Magnet Shortcuts** command).
- Groups enabled commands symmetrically across Magnet's `Horizontal` and `Vertical` lists by Magnet's own dividers into agnostic numbered groups (`Group 1`, `Group 2`, …), automatically omitting any empty groups or axes and preserving independent Horizontal/Vertical shortcut edits.
- Procedurally renders LCD key icons directly from each Magnet command's `targetArea` grid coordinates (`24x12` horizontal / `12x24` vertical) alongside custom glyphs for special commands (`Next Display`, `Previous Display`, `Center`, `Restore`, `Stay On Top`), with full-bleed Magnet blue (`#0A84FF`) backgrounds and high-contrast white glyphs inside the dynamic folder.
- Dispatches each command's mapped macOS Carbon shortcut through the Logi Actions SDK (`ClientApplication.SendKeyboardShortcut`).

## Development

```bash
# Run full quality gate (Release build with -warnaserror, xUnit tests, jscpd duplicate check, NuGet audit)
./check.sh

# Debug build + deploy .link + reload in LogiPluginService
dotnet build src/MagnetPlugin.csproj -c Debug

# Enable local pre-push hook
git config core.hooksPath .githooks
```

## Debug Logging

Set `MAGNET_DEBUG=1` or create `$(python3 -c 'import tempfile, os; print(os.path.join(tempfile.gettempdir(), "magnet_debug_enable.flag"))')` to write rotating diagnostics to `magnet_debug.log` in the OS temp directory.
