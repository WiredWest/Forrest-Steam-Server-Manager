# Milestone 5 Revision 3 — Direct Steam PICS Catalog

Version 0.5.3 replaces SteamCMD console-based catalog discovery with a direct anonymous Steam network catalog client powered by SteamKit2.

## Why this changed

`package_info_print 17906` can remain quiet for a long time while SteamCMD updates and formats a large package response. That made the refresh look frozen and could trigger a safe timeout before any App IDs were returned. SteamCMD remains the correct installation engine, but it is not a responsive catalog-index API.

## New refresh pipeline

1. Open a lightweight anonymous Steam connection.
2. Request dedicated-server package 17906 through PICS.
3. Publish every discovered App ID to the usable catalog immediately.
4. Resolve uncached names, supported operating systems, install folder names, and Windows launch executables in batches of 50.
5. Save each completed batch to the local cache and update the native UI percentage.
6. Retry slow batches as groups of 10 and preserve placeholders for entries Steam does not answer quickly.

The refresh remains a background job. Navigation, server management, and new installations from the currently populated list remain available throughout refresh.

## User feedback

The interface apologizes for the wait, explains each phase, displays a meaningful percentage after App IDs are received, and reports completion or partial metadata completion. A failed direct request keeps the previous populated catalog instead of shrinking or clearing it.

## Dependency

SteamKit2 3.4.0 is used only for anonymous Steam network catalog metadata. SteamCMD continues to perform all server installation and update operations.
