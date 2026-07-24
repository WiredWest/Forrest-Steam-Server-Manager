# Forrest Steam Server Manager v0.5.4

This development release continues the transition from slow SteamCMD-based package discovery to a responsive direct Steam catalog pipeline.

## What changed

- Fixed the SteamKit2 PICS product-information result handling that prevented v0.5.3 from compiling.
- Uses SteamKit2 for anonymous Steam catalog metadata.
- Keeps SteamCMD focused on installing, validating, and updating dedicated servers.
- Catalog refresh runs in the background while the existing package list and installation workflow remain usable.
- Retains the 22 curated game profiles and their automatic App IDs, ports, executables, and launch defaults.
- Retains background server installation jobs, verbose SteamCMD output, progress estimation, activity heartbeat, and stall detection.
- Retains existing-server scanning/import, Windows service management, diagnostics, SQLite persistence, and shortcut installation.

## Important development note

This is an active-development build. The direct Steam catalog path should be validated on real Windows/Steam connectivity before treating the release as production-ready.

## Windows Smart App Control / WDAC

Current binaries are unsigned development builds. Strict Windows application-control policies can block them. A production release should be code-signed with a publicly trusted certificate.
