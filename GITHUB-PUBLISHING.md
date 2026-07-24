# GitHub publishing information

## Automated publishing

This repository is packaged with an automated Windows publisher:

```text
AUTO-PUBLISH-TO-GITHUB.bat
```

Double-click it from an extracted local copy. The publisher verifies the project, ensures GitHub CLI is available, requests GitHub authentication when necessary, creates or updates the repository as **public**, pushes `main` and `v0.5.4`, applies repository metadata, and publishes the release asset.

Publishing defaults can be changed in `PUBLISH-CONFIG.ps1`.

## Repository

Name: `Forrest-Steam-Server-Manager`

Visibility: **Public**

Description:

> Native Windows desktop manager for discovering, installing, updating, configuring, and monitoring SteamCMD dedicated game servers.

Topics:

`windows` `steamcmd` `steam` `game-server` `dedicated-server` `server-management` `wpf` `dotnet` `steamkit2` `windows-service` `sqlite`

Default branch: `main`

## Current release

Tag: `v0.5.4`

Title: `Forrest Steam Server Manager v0.5.4 - Direct Steam Catalog Build Fix`

Release notes: `RELEASE_NOTES_v0.5.4.md`

Release asset:

```text
release-assets\Forrest-Steam-Server-Manager-FULL-REINSTALL-Milestone-5-Revision-4-SteamKit-Build-Fix.zip
```

## Authentication

The publisher uses the official GitHub CLI (`gh`). It does not embed GitHub credentials in the repository. When authentication is required, `gh auth login --web` handles the sign-in flow.
