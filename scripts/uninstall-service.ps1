$ErrorActionPreference = "Stop"
$ServiceName = "ForrestSteamServerManager"

$Identity = [Security.Principal.WindowsIdentity]::GetCurrent()
$Principal = New-Object Security.Principal.WindowsPrincipal($Identity)
if (-not $Principal.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)) {
    throw "Run this script from PowerShell as Administrator."
}

$Existing = Get-Service -Name $ServiceName -ErrorAction SilentlyContinue
if ($Existing) {
    if ($Existing.Status -ne "Stopped") {
        Stop-Service -Name $ServiceName -Force
    }

    sc.exe delete $ServiceName | Out-Null
    Write-Host "Forrest Steam Server Manager service removed." -ForegroundColor Green
}
else {
    Write-Host "The service is not installed."
}

$ShortcutPaths = @(
    (Join-Path ([Environment]::GetFolderPath([Environment+SpecialFolder]::CommonDesktopDirectory)) "Forrest Steam Server Manager.lnk"),
    (Join-Path ([Environment]::GetFolderPath([Environment+SpecialFolder]::CommonPrograms)) "Forrest Steam Server Manager.lnk"),
    (Join-Path ([Environment]::GetFolderPath([Environment+SpecialFolder]::DesktopDirectory)) "Forrest Steam Server Manager.lnk"),
    (Join-Path ([Environment]::GetFolderPath([Environment+SpecialFolder]::Programs)) "Forrest Steam Server Manager.lnk")
)

foreach ($ShortcutPath in $ShortcutPaths | Select-Object -Unique) {
    if (Test-Path $ShortcutPath) {
        Remove-Item $ShortcutPath -Force
        Write-Host "Removed shortcut: $ShortcutPath"
    }
}
