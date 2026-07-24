# Milestone 3 Revision 1

This revision repairs Windows service startup and installation.

## Changes

- Publishes the service as a self-contained folder application instead of a single-file bundle.
- Avoids .NET 10 native SQLite probing failures in Windows service mode.
- Runs a service self-test before service registration.
- Validates SQLite and bundled game profiles during the self-test.
- Writes startup, initialization, ready, and fatal details to the service log.
- Waits for the named-pipe control channel, not merely the Windows Running status.
- Includes recent Windows Application events in installation failures.
- Installs the application under Program Files.
- Creates shortcuts targeting the Program Files installation.
- Allows the Repair button to invoke the complete installer without launching a duplicate window.
- Polls for service readiness after repair.
