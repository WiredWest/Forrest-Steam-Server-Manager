# Changelog

## 0.5.4 — SteamKit build correction

- Corrected SteamKit2 `PICSGetProductInfo` result-set handling.
- Direct Steam catalog client now returns the typed result collection exposed by SteamKit2.
- No intentional catalog-behavior change from 0.5.3.

## 0.5.3 — Direct Steam catalog

- Replaced slow SteamCMD package-index discovery with anonymous SteamKit2/PICS catalog metadata.
- Catalog refresh remains a background job.
- Existing packages stay available while new App IDs and metadata are populated.
- SteamCMD remains responsible for install/update operations.

## 0.5.2 — SteamCMD activity and stall handling

- Improved parsing of carriage-return-based SteamCMD progress.
- Added heartbeat, elapsed-time, idle-time, directory-growth, and stall detection.
- Separated catalog and installation SteamCMD working directories.

## 0.5.1 — Responsive catalog UI

- Background package refresh.
- Install wizard remains usable during refresh.
- Better progress and completion messaging.
- Added stronger hover, pressed, and busy feedback for Install New Server actions.

## 0.4.0 — Default-first installer

- Automatic curated-game App IDs, paths, ports, executables, branch, and arguments.
- Background install jobs with verbose SteamCMD output and estimated/actual percentage.
- Post-install metadata detection.

## 0.3.x — Service and discovery foundation

- Existing-server discovery and import.
- Windows service repair/diagnostics.
- Service identity, SQLite deployment, IPC framing, and application-control fixes.

## 0.2.x — Installer/catalog foundation

- Install wizard, curated package list, SteamCMD bootstrap, shortcuts, and application icon.

## 0.1.x — Native application foundation

- WPF desktop application, Windows service, named-pipe IPC, SQLite persistence, profiles, and updater scaffolding.
