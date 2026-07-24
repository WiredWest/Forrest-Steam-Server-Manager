# Milestone 3 — Existing Server Discovery, Path Inspection, and Working Navigation

Version 0.3.0 adds disk-based discovery for dedicated servers that were installed manually, by Steam, by SteamCMD, or by another manager. The server does not need to be running.

## Discovery sources

- Steam installation locations from the Windows registry
- Every configured Steam library in `libraryfolders.vdf`
- Steam `appmanifest_*.acf` records
- Common fixed-drive server roots such as `SteamServers`, `GameServers`, `Servers`, and `SteamCMD`
- Likely top-level folders whose names match curated game profiles
- A user-selected folder for installations stored elsewhere
- Known executable names and lower-confidence generic `server` or `dedicated` executables

## Automatic path inspection

Each detected, manually registered, or newly installed server is inspected for:

- startup executable or script;
- profile-defined configuration files;
- common `cfg`, `config`, and configuration directories;
- map and Workshop directories;
- world, save, and SaveGames directories;
- default launch arguments and ports from the matched profile.

High-confidence results are selected for import by default. Ambiguous results require review before they can be saved or started.

## Interface corrections

- Every left-side navigation button now opens a real page.
- Servers includes machine scan, specific-folder scan, manual registration, and installation actions.
- SteamCMD shows engine state and the available package catalog.
- Backups shows detected configuration and save locations.
- Schedules shows startup and crash-recovery rules.
- Game Profiles lists the currently loaded profile definitions.
- Updates and Settings now have functional destination pages.

## Service recovery

- The desktop app attempts to start the packaged background manager in portable mode if the Windows service is unavailable.
- Repair controls appear in the header, sidebar, and Settings page.
- Repair uses the packaged elevated service installer.
- Service startup failures are written to `C:\ProgramData\Forrest Steam Server Manager\Logs\service.log`.
- The installer verifies that the service reaches Running status.
