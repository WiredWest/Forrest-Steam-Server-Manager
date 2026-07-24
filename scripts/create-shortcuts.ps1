param(
    [string]$PackageRoot = (Split-Path -Parent $PSScriptRoot),
    [switch]$AllUsers
)

$ErrorActionPreference = "Stop"
$DesktopExe = Join-Path $PackageRoot "Desktop\ForrestSteamManager.Desktop.exe"

if (-not (Test-Path $DesktopExe)) {
    throw "Desktop executable not found: $DesktopExe"
}

function New-ManagerShortcut {
    param(
        [Parameter(Mandatory = $true)]
        [string]$ShortcutPath
    )

    $Parent = Split-Path -Parent $ShortcutPath
    New-Item -ItemType Directory -Path $Parent -Force | Out-Null

    $Shell = New-Object -ComObject WScript.Shell
    $Shortcut = $Shell.CreateShortcut($ShortcutPath)
    $Shortcut.TargetPath = $DesktopExe
    $Shortcut.WorkingDirectory = Split-Path -Parent $DesktopExe
    $Shortcut.Description = "Install, configure, update, and monitor SteamCMD dedicated game servers."
    $Shortcut.IconLocation = "$DesktopExe,0"
    $Shortcut.Save()

    Write-Host "Created shortcut: $ShortcutPath" -ForegroundColor Green
}

if ($AllUsers) {
    $Identity = [Security.Principal.WindowsIdentity]::GetCurrent()
    $Principal = New-Object Security.Principal.WindowsPrincipal($Identity)
    if (-not $Principal.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)) {
        throw "Creating shortcuts for all users requires PowerShell to be run as Administrator."
    }

    $DesktopDirectory = [Environment]::GetFolderPath([Environment+SpecialFolder]::CommonDesktopDirectory)
    $ProgramsDirectory = [Environment]::GetFolderPath([Environment+SpecialFolder]::CommonPrograms)
}
else {
    $DesktopDirectory = [Environment]::GetFolderPath([Environment+SpecialFolder]::DesktopDirectory)
    $ProgramsDirectory = [Environment]::GetFolderPath([Environment+SpecialFolder]::Programs)
}

New-ManagerShortcut -ShortcutPath (Join-Path $DesktopDirectory "Forrest Steam Server Manager.lnk")
New-ManagerShortcut -ShortcutPath (Join-Path $ProgramsDirectory "Forrest Steam Server Manager.lnk")
