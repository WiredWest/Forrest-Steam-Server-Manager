# Contributing

This project is under active development.

## Before submitting a change

1. Build on Windows with the .NET 10 SDK.
2. Run `dotnet restore .\ForrestSteamManager.sln`.
3. Run `dotnet build .\ForrestSteamManager.sln -c Release --no-restore`.
4. Avoid committing `bin`, `obj`, `release`, databases, logs, SteamCMD downloads, or local server files.
5. Keep game-specific defaults in profile JSON when possible rather than hard-coding them into UI code.
6. Preserve background-job behavior so catalog refreshes and installations do not freeze the WPF UI.

## Bug reports

Include:

- Forrest version
- Windows version
- game/App ID involved
- exact step that failed
- relevant manager/service log excerpts
- whether Windows application-control software is enabled

Never include passwords or authentication tokens.
