# Milestone 2 — SteamCMD package catalog and installer

## User experience

### Empty manager

After the desktop app connects to the local service and finds zero registered servers, it opens the package-selection wizard automatically. Package selection is therefore the first setup question.

### Existing manager

When one or more servers are registered, the dashboard remains visible and offers **Install New Server** in both the sidebar and header. The same installation catalog is used for each additional instance.

## Installation stages

1. Search or filter the bundled and discovered package catalog.
2. Choose the install folder, App ID, SteamCMD login, branch, startup file, ports, and launch arguments.
3. Review, validate, download, detect the startup file, register the instance, and optionally start it.

## Service behavior

The service downloads SteamCMD only when `steamcmd.exe` is not already present under ProgramData. Each installation is serialized through an installation lock, written to an individual log, and committed to SQLite only after SteamCMD exits successfully.

## Catalog sources

- Bundled curated JSON profiles
- Cached packages discovered from Steam's public app-name list
- Generic custom App ID entry

Curated definitions override discovered entries with the same App ID.

## Revision 0.2.1 — Icon and shortcuts

- Added a custom multi-resolution Forrest Steam Server Manager icon.
- Embedded the icon in the WPF executable and all application windows.
- The service installer now creates an all-users desktop shortcut and Start menu shortcut.
- Added `CREATE-DESKTOP-SHORTCUT.bat` for recreating shortcuts without reinstalling the service.
- Added `INSTALL-FORREST-MANAGER.bat` to launch the service installer with elevation.
- The uninstaller now removes the desktop and Start menu shortcuts.
