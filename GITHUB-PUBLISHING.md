# GitHub publishing information

## Recommended repository name

`Forrest-Steam-Server-Manager`

## Recommended visibility

Private while the application is still in active development. Change to public when licensing, signing, distribution, and support expectations are finalized.

## Repository description

Native Windows desktop manager for discovering, installing, updating, configuring, and monitoring SteamCMD dedicated game servers.

## Suggested topics

`windows` `steamcmd` `steam` `game-server` `dedicated-server` `server-management` `wpf` `dotnet` `steamkit2` `windows-service` `sqlite`

## Default branch

`main`

## Current release

Tag: `v0.5.4`

Title: `Forrest Steam Server Manager v0.5.4 — Direct Steam Catalog Build Fix`

Release notes: see `RELEASE_NOTES_v0.5.4.md`.

## Push after creating the empty GitHub repository

```powershell
git remote add origin https://github.com/YOUR-GITHUB-USER/Forrest-Steam-Server-Manager.git
git push -u origin main
```

## Optional GitHub CLI release

```powershell
gh release create v0.5.4 `
  "Forrest-Steam-Server-Manager-FULL-REINSTALL-Milestone-5-Revision-4-SteamKit-Build-Fix.zip" `
  --title "Forrest Steam Server Manager v0.5.4 — Direct Steam Catalog Build Fix" `
  --notes-file ".\RELEASE_NOTES_v0.5.4.md"
```
