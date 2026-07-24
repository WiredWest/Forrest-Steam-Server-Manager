# Milestone 5 — Responsive Catalog Refresh and Installer Feedback

This revision keeps the service, IPC, installation-progress, discovery, and default-setting work from prior milestones and changes Steam package discovery into a non-blocking background job.

## Catalog refresh behavior

- The current curated and cached package list remains available throughout refresh.
- SteamCMD first reads package 17906 to discover eligible App IDs.
- Discovered App IDs are published immediately as installable generic entries.
- Previously cached names are reused rather than queried again.
- Only new or incomplete entries are resolved through SteamCMD.
- Name resolution asks only for Steam's smaller `common` metadata block; executable discovery happens after installation.
- Metadata is processed in large batches while per-App progress updates keep the UI moving.
- The desktop and install wizard poll a lightweight job snapshot instead of holding one IPC request open.
- The refresh continues if the install wizard closes.

## User experience

- The user can navigate anywhere while refresh runs.
- A moving progress bar is shown during the initial App-ID discovery phase.
- A determinate percentage, elapsed time, resolved count, and available-package count are shown after discovery.
- The user can install from every package currently listed while additional entries are populated.
- The app apologizes for the wait and explains that Steam exposes IDs first and package names separately.
- A completion or failure notification appears when the refresh finishes.

## Install New Server feedback

- Install buttons now have a distinctive amber hover state.
- Pressing the button visibly depresses it.
- Immediately after clicking, all install buttons display `Opening installer…` and disable until the wizard is ready.
