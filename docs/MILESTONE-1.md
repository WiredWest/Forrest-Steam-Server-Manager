# Milestone 1 scope

## Goal

Prove that a native WPF application can manage multiple registered SteamCMD server processes through a persistent local Windows service.

## Acceptance checklist

1. Solution restores and builds on Windows with .NET 10.
2. Service starts in console mode during development.
3. Desktop reports the service as online.
4. Desktop loads the two bundled game profiles.
5. A server registration can be added and survives application restarts.
6. A valid registered server executable can be started and stopped.
7. Process output is appended to a per-server log file.
8. Service installation and removal scripts work when run as Administrator.
9. Publish script creates self-contained win-x64 desktop, service, and updater folders.
10. Updater can verify and stage a ZIP package without modifying the active installation.

## Next milestone

Build the graphical SteamCMD bootstrap and server-install wizard with job progress, cancellation, update validation, and per-profile default fields.
