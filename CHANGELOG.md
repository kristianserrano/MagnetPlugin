# Changelog

All notable changes to this project are documented in this file.

## [Unreleased]

## [0.1.0] - 2026-12-15

### Added

- Initial macOS release of the Magnet plugin for Logi Options+ (Logi Plugin Service 6.4+).
- Live shortcut discovery from Magnet 3.x preferences (`~/Library/Preferences/com.crowdcafe.windowmagnet.plist`) with automatic fallback to Magnet's bundled default JSON definitions when no user preferences exist yet.
- Automatic preference watching so edits made in Magnet refresh Options+ actions and dynamic folder pages without restarting Logi Options+, alongside a manual **Refresh Magnet Shortcuts** command action.
- Individual command actions grouped symmetrically across Magnet's `Horizontal` and `Vertical` lists into agnostic numbered groups (`Group 1`, `Group 2`, …) based on Magnet's dividers, automatically omitting empty groups and axes while preserving independent Horizontal/Vertical shortcuts.
- **Magnet** dynamic folder with full-bleed Magnet blue (`#0A84FF`) keys, plain-text axis and group navigation, and procedurally rendered icons matching each command's `targetArea` grid plus custom glyphs for special commands (`Next Display`, `Previous Display`, `Center`, `Restore`, `Stay On Top`).
- macOS Carbon keyboard shortcut dispatch through the Logi Actions SDK (`ClientApplication.SendKeyboardShortcut`).
- Packaging (`package.sh`) and local GitHub release (`release-local-gh.sh`) scripts with `logiplugintool verify` and release artifact checks.

### Notes

- Requires macOS, Magnet 3.x, and Logi Options+ with Logi Plugin Service 6.4 or later.
- See `THIRD_PARTY_NOTICES.md` regarding the Magnet app icon before publishing to a public marketplace or public repository.
