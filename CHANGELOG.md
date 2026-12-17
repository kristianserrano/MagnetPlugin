# Changelog

All notable changes to this project are documented in this file.

## [Unreleased]

## [0.2.0] - 2026-12-17

### Added

- **Magnet Group Manager** localhost web UI for organizing Magnet shortcuts into custom groups under `Horizontal` and `Vertical`, reordering groups and shortcuts for the dynamic folder, and moving unused shortcuts into a pinned right-sidebar `Hidden` or `Ungrouped` tray, with every change applied live.
- Three ways to open the Group Manager: the **Open Group Manager** button and status link on the Magnet plugin page in Logi Options+, the **Open Group Manager** command action in the Actions picker, and the **Manage Groups** action on the dynamic folder root page.
- Persistent plugin-owned layout storage (`magnet-layout.json`) with atomic writes, `.bak` preservation for corrupt files, initial seeding from Magnet's divider sections, stable group IDs so renaming an open folder group keeps the device on that page, and **Ungrouped** sibling placement for unassigned or newly enabled Magnet shortcuts.

### Changed

- Placed the **Magnet** dynamic folder, **Open Group Manager**, and **Refresh Magnet Shortcuts** directly at the root of Magnet's section in the Actions picker instead of nesting them under a `Magnet` subgroup.
- Expanded `./check.sh` duplicate-code detection (`jscpd`) to scan JavaScript and CSS alongside C#.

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
