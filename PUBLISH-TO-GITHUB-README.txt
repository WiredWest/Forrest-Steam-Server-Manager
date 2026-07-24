FORREST STEAM SERVER MANAGER - AUTOMATED GITHUB PUBLISHER
=========================================================

The repository in this package is already prepared as a Git repository.

TO PUBLISH IT:

1. Extract this entire ZIP to a normal local folder.
2. Double-click AUTO-PUBLISH-TO-GITHUB.bat.
3. If GitHub CLI is not installed, the publisher will try to install it with winget.
4. If you are not signed into GitHub CLI, a GitHub browser login will start.
5. The script validates the .NET solution.
6. It creates or updates:

   Forrest-Steam-Server-Manager

7. It makes the repository PUBLIC.
8. It pushes branch main and tag v0.5.4.
9. It sets the repository description and topics.
10. It creates or updates the v0.5.4 GitHub Release and uploads the full reinstall ZIP.
11. It opens the finished repository in your browser.

DEFAULT TARGET
--------------
Owner:       currently authenticated GitHub user
Repository:  Forrest-Steam-Server-Manager
Visibility:  PUBLIC
Tag:         v0.5.4

To change the repository owner/name before publishing, edit:

PUBLISH-CONFIG.ps1

The script does not store your GitHub password or token in this package.
Authentication is handled by the official GitHub CLI.
