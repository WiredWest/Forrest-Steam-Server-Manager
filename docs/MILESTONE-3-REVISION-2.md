# Milestone 3 Revision 2

## Windows service identity correction

The Windows service host was configured with the product display name (`Forrest Steam Server Manager`) while the installer registered the internal service name (`ForrestSteamServerManager`). Windows requires these service identities to match.

Revision 2:

- Configures `WindowsServiceLifetimeOptions.ServiceName` with `AppPaths.ServiceName`.
- Keeps `Forrest Steam Server Manager` as the separate display name.
- Adds a `--service-info` executable check.
- Makes the installer verify the compiled service identity before registration.
- Expands diagnostics with compiled identity and Service Control Manager events.
