# Milestone 5 Revision 2 — SteamCMD Activity and Stall Fix

Version 0.5.2 fixes progress displays that appeared frozen during catalog discovery and server installation.

## SteamCMD process reader

- Reads raw standard output and standard error instead of waiting only for newline-terminated records.
- Treats both carriage returns and newlines as progress boundaries. SteamCMD frequently redraws one console line with carriage returns while downloading.
- Emits a heartbeat every two seconds while SteamCMD is alive.
- Detects an actually silent/stalled SteamCMD process and terminates it with a useful timeout message instead of waiting forever.

## Server installation

- Parses `progress: 00.00`, percentage-symbol, and byte-count progress formats.
- Shows elapsed time, time since the last Steam console update, current install-folder size, and time since folder growth.
- Uses a conservative time-based estimated percentage only until Steam exposes an actual percentage.
- Writes a heartbeat to the verbose installation log every 15 seconds.
- Stops an install after eight minutes of absolutely no SteamCMD console activity and reports that it was stalled.

## Catalog refresh

- Streams package-ID counts while package 17906 is being read instead of holding the UI at 3% with no explanation.
- Shows elapsed and idle time during discovery.
- Stops package discovery after 45 seconds without console activity or 75 seconds total, and keeps any partial or cached catalog.
- Resolves names in batches of 40 instead of 500.
- Resolves at most 160 previously unknown names per refresh so one refresh cannot monopolize SteamCMD for an excessive period.
- Leaves remaining placeholder names for later incremental refreshes.
- Avoids reloading the entire desktop profile list for heartbeat-only status changes.

## Concurrent installs and refreshes

- Catalog discovery uses its own SteamCMD engine folder instead of sharing the server-install engine.
- A server installation and a catalog refresh can therefore run at the same time without competing for SteamCMD's local files and update locks.
- Optional name hydration timeouts finish as a partial success rather than leaving the refresh in a failed or running state.

## Reinstall behavior

The full reinstall stops any orphaned `steamcmd.exe` process whose executable is inside Forrest's ProgramData SteamCMD directory. It does not terminate unrelated SteamCMD processes.
