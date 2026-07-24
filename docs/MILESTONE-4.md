# Milestone 4 — Live SteamCMD catalog, automatic defaults, and installation progress

Version 0.4.0 replaces the retired public app-list refresh path with a direct SteamCMD catalog query.

## Live package discovery

- SteamCMD logs in anonymously.
- The manager reads Steam anonymous dedicated-server package `17906`.
- Every App ID exposed by that package is collected.
- SteamCMD `app_info_print` metadata supplies the package name, application type, supported operating systems, install-directory suggestion, and a likely Windows executable when available.
- Curated game profiles continue to override generic discovered records for the same App ID.
- The catalog is cached under ProgramData so the last successful list remains available offline.
- A custom App ID entry remains available for account-required or otherwise unlisted packages.

## Default-first installation workflow

Selecting a game immediately fills:

- Steam App ID;
- server display name;
- installation folder;
- anonymous or account login mode;
- suggested branch;
- executable path when known;
- launch arguments;
- game, query, and additional profile ports;
- validation, crash-recovery, and safe post-install startup choices.

Curated profiles can start automatically after installation when a known executable is available. Newly discovered generic packages are installed and inspected first, then the user is asked to confirm anything Steam metadata could not establish safely.

## Port behavior

Default ports are no longer changed merely because another registered server uses the same values. Multiple installed server definitions may reuse the same defaults. Two processes cannot bind the same protocol/IP/port combination simultaneously, so users running multiple instances at once must assign distinct active ports.

## Background installation jobs

SteamCMD installations run as background service jobs. The wizard polls job state and displays:

- a determinate 0–100 progress bar;
- actual SteamCMD percentage when Steam emits progress data;
- a clearly labeled estimate when Steam does not expose an exact percentage;
- the current installation phase;
- verbose live SteamCMD output;
- final executable/configuration/map/save detection;
- the persistent installation log path.

Closing the wizard does not stop the background download.
