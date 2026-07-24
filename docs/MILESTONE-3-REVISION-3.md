# Milestone 3 Revision 3

This revision hardens installation and launch behavior on Windows systems that attach download-zone metadata or enforce application-control policies.

## Changes

- Desktop and updater use folder-based self-contained publishing rather than single-file publishing.
- Installer removes `Zone.Identifier` metadata from the source package and the Program Files copy.
- Service installer removes download-zone metadata before service self-test and registration.
- Automatic desktop launch failure no longer incorrectly marks the completed service installation as failed.
- Added `UNBLOCK-AND-LAUNCH-FORREST-MANAGER.bat`.
- Added App Control diagnostics that report:
  - Authenticode signature state
  - Mark-of-the-Web state
  - Active policies from `CiTool.exe -lp`
  - Code Integrity events 3076, 3077, 3089, and 3092
- Diagnostics are saved to:

  `C:\ProgramData\Forrest Steam Server Manager\Logs\app-control.log`

## Important

Removing download-zone metadata resolves Attachment Manager and Mark-of-the-Web restrictions. It does not override a deliberately enforced App Control for Business, AppLocker, Windows S mode, or Smart App Control policy. A strict signed-and-reputable policy requires a trusted code-signing certificate, an administrator-managed allow rule, or a development machine where that enforcement is not active.
