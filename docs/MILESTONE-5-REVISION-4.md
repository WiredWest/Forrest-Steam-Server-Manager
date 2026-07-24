# Milestone 5 Revision 4 — SteamKit ResultSet Build Fix

Version 0.5.4 corrects the SteamKit2 PICS product-information result handling introduced in Revision 3.

## Correction

`SteamApps.PICSGetProductInfo` returns an async multiple-job result set. The catalog client now returns `resultSet.Results` directly instead of calling `ToArray()` on the result-set wrapper. This resolves compiler error CS0411 in `SteamPicsCatalogClient.cs`.

No catalog behavior was intentionally changed in this revision.
