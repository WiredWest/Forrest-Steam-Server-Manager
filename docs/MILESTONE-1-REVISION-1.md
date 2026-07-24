# Milestone 1 Revision 1

Fixes included:

- Added missing `System.IO` imports required by the WPF project.
- Corrected build and publish scripts so a failed `dotnet` command returns a failed batch result.
- Removed the redundant `System.IO.Pipes.AccessControl` package reference.
- Replaced the vulnerable default SQLite native dependency with `Microsoft.Data.Sqlite.Core` and `SQLitePCLRaw.bundle_e_sqlite3` 3.0.4.
- Added explicit SQLite bundle initialization.
- Bumped the source version to 0.1.1.
