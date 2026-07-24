<p align="center">
  <img src="docs/images/forrest-steam-server-manager-320.png" alt="Forrest Steam Server Manager logo" width="180" />
</p>

# Forrest Steam Server Manager

**Forrest Steam Server Manager** is a native Windows desktop application for discovering, installing, configuring, updating, and monitoring dedicated game servers distributed through Steam and SteamCMD.

Current development version: **0.5.4**
Status: **Development preview / active development**

The application is designed to make dedicated-server setup approachable: choose a supported game, accept sensible defaults, install it in the background, and manage it from one Windows interface.

## Highlights

- Native **WPF / .NET 10** Windows desktop interface.
- Local Windows background service using **named-pipe IPC**.
- **SQLite** storage for server definitions and manager state.
- Built-in SteamCMD bootstrap, installation, validation, and update support.
- Detects existing Steam and SteamCMD server installations without requiring them to be running.
- Imports detected servers without moving or reinstalling their files.
- Includes **22 curated game profiles** with known App IDs, default ports, executables, and launch defaults.
- Supports generic/custom Steam App IDs when a package is not curated.
- Background server installations with verbose SteamCMD output and actual-or-estimated progress.
- Automatic post-install discovery of executables, configuration files, maps, saves, worlds, and Workshop content.
- Catalog refresh runs in the background so the current package list and the rest of the application remain usable.
- Uses **SteamKit2** for anonymous Steam catalog metadata while SteamCMD remains the installation/update engine.
- Desktop and Start menu shortcuts, service repair tools, diagnostics, and a standalone updater foundation.

## Current Steam catalog design

Version 0.5.4 uses a staged catalog pipeline:

1. Connect anonymously to the Steam network through SteamKit2.
2. Read Steam's dedicated-server package metadata.
3. Publish discovered App IDs to the usable package list as soon as possible.
4. Resolve names and metadata progressively in batches.
5. Cache completed metadata locally so later refreshes can reuse it.

The existing curated/cached package list remains usable during refresh. SteamCMD is reserved for server installation, validation, and update operations.

## Supported curated profiles

The repository currently includes 22 built-in profiles, including:

- Team Fortress 2
- Counter-Strike 2
- Rust
- 7 Days to Die
- Project Zomboid
- Valheim
- Palworld
- Garry's Mod
- Left 4 Dead 2
- Unturned
- Arma 3
- DayZ
- Conan Exiles
- Don't Starve Together
- Empyrion
- Squad
- Satisfactory
- V Rising
- Enshrouded
- Core Keeper
- Assetto Corsa
- Generic SteamCMD server

Additional packages can be discovered from Steam or entered by App ID.

## Default-first installation workflow

Selecting a curated game can automatically populate:

- Steam App ID
- server display name
- recommended installation directory
- anonymous/account login mode
- branch
- executable
- launch arguments
- game/query/additional ports
- validation and post-install behavior

Port defaults may be reused by multiple saved server definitions. Servers that run simultaneously still need unique active IP/protocol/port combinations where the game requires exclusive binds.

## Existing-server discovery

Forrest can scan:

- Windows Steam registry locations
- Steam library folders and `libraryfolders.vdf`
- `appmanifest_*.acf` files
- common `SteamServers`, `GameServers`, `Servers`, `DedicatedServers`, and `SteamCMD` folders
- likely game-specific top-level folders
- a user-selected custom folder

It can record the likely game profile, App ID, executable, launch arguments, configuration files, maps, saves, and ports before importing the server.

## Requirements

- Windows 10 or Windows 11 x64
- .NET 10 SDK to build from source
- Administrator approval to install the permanent Windows service
- Internet access for Steam/SteamCMD operations

## Build from source

From the repository root:

```bat
1-BUILD-FIRST.bat
```

Or directly:

```powershell
dotnet restore .\ForrestSteamManager.sln
dotnet build .\ForrestSteamManager.sln -c Release --no-restore
```

## Publish a standalone Windows build

```bat
2-PUBLISH-STANDALONE.bat
```

Output is written to:

```text
release\Forrest-Steam-Server-Manager-win-x64
```

## Full local reinstall

For development/test machines:

```bat
FULL-REINSTALL.bat
```

This rebuilds/publishes the project, installs it under Program Files, registers the background service, creates shortcuts, and launches the desktop application.

## Installed locations

Application:

```text
C:\Program Files\Forrest Steam Server Manager\
```

Manager data:

```text
C:\ProgramData\Forrest Steam Server Manager\manager.db
C:\ProgramData\Forrest Steam Server Manager\Profiles\
C:\ProgramData\Forrest Steam Server Manager\Logs\
C:\ProgramData\Forrest Steam Server Manager\SteamCMD\
C:\ProgramData\Forrest Steam Server Manager\Updates\
```

## Windows application-control warning

Development builds are currently unsigned. Windows Smart App Control or an App Control for Business/WDAC policy may block unsigned executables even when installation scripts are run as administrator.

Production distribution should use a publicly trusted code-signing certificate and timestamp the desktop executable, Windows service, updater, installer, and relevant binaries.

Diagnostic scripts are included under `scripts\`.

## Architecture

```text
ForrestSteamManager.Desktop   WPF desktop UI
          │
          │ named-pipe JSON IPC
          ▼
ForrestSteamManager.Service   Windows background service
          │
          ├── SteamCMD installation/update jobs
          ├── SteamKit2 catalog metadata
          ├── existing-server discovery
          └── SQLite persistence
```

Solution projects:

- `ForrestSteamManager.Core`
- `ForrestSteamManager.Profiles`
- `ForrestSteamManager.SteamCmd`
- `ForrestSteamManager.Ipc`
- `ForrestSteamManager.Storage`
- `ForrestSteamManager.Service`
- `ForrestSteamManager.Desktop`
- `ForrestSteamManager.Updater`

## Key dependencies

- Microsoft.Data.Sqlite.Core 10.0.10
- SQLitePCLRaw.bundle_e_sqlite3 3.0.4
- Microsoft.Extensions.Hosting.WindowsServices 10.0.10
- SteamKit2 3.4.0

See [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md).

## Development roadmap

Planned areas include deeper game-specific settings, live console/RCON tools, player information, Workshop/mod/plugin management, maps, backup execution, scheduling, update automation, and continued installer/catalog refinement.

## Version history

Detailed milestone notes are retained under [`docs/`](docs/). The current build is **v0.5.4**, which corrects SteamKit2 PICS result-set handling introduced by the direct Steam catalog implementation.

See [CHANGELOG.md](CHANGELOG.md) for a concise release history.

## Publish this prepared repository to GitHub

The distributable publishing package includes:

```text
AUTO-PUBLISH-TO-GITHUB.bat
```

On Windows, double-click the BAT file from an extracted copy to validate the solution, authenticate through the official GitHub CLI when needed, create/update the public repository, push `main` and `v0.5.4`, and publish the release asset. Publishing defaults are stored in [`PUBLISH-CONFIG.ps1`](PUBLISH-CONFIG.ps1).

## License

No open-source license has been granted for this project at this time. Unless a license is added later, normal copyright restrictions apply.

## Steam notice

Forrest Steam Server Manager is an independent project. It is not affiliated with, endorsed by, or sponsored by Valve Corporation. Steam, SteamCMD, and related marks are property of their respective owners.
