# Security

Forrest Steam Server Manager executes SteamCMD, game-server executables, PowerShell installation scripts, and a privileged Windows service. Security reports should therefore include enough detail to reproduce the issue safely.

## Reporting

Do not publish credentials, Steam account tokens, server passwords, API keys, private configuration files, or personally identifying log data in a public issue.

For private deployments, report security-sensitive findings directly to the repository owner through a private communication channel rather than posting exploit details publicly.

## Development-build warning

Current development builds are unsigned. Windows Smart App Control, WDAC, or App Control for Business may block them. Do not weaken an organizational security policy solely to run an untrusted build. Production releases should be code-signed with a publicly trusted certificate.
