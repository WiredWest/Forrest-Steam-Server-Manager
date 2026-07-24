param(
    [string]$InstallRoot = (Join-Path $env:ProgramFiles "Forrest Steam Server Manager")
)

$ErrorActionPreference = "Stop"
$DesktopExe = Join-Path $InstallRoot "Desktop\ForrestSteamManager.Desktop.exe"
$DiagnosticScript = Join-Path $InstallRoot "scripts\app-control-diagnostics.ps1"

if (-not (Test-Path $DesktopExe)) {
    throw "Desktop executable not found: $DesktopExe"
}

Write-Host "Removing download-zone metadata from the installed application..." -ForegroundColor Cyan
Get-ChildItem -LiteralPath $InstallRoot -Recurse -File -Force -ErrorAction SilentlyContinue |
    ForEach-Object {
        try { Unblock-File -LiteralPath $_.FullName -ErrorAction Stop } catch { }
        try { Remove-Item -LiteralPath $_.FullName -Stream Zone.Identifier -Force -ErrorAction SilentlyContinue } catch { }
    }

try {
    Start-Process -FilePath $DesktopExe -WorkingDirectory (Split-Path -Parent $DesktopExe)
    Write-Host "Forrest Steam Server Manager was launched." -ForegroundColor Green
    exit 0
}
catch {
    Write-Host "Windows still blocked the desktop application." -ForegroundColor Red
    Write-Host $_.Exception.Message -ForegroundColor Red
    if (Test-Path $DiagnosticScript) {
        & $DiagnosticScript -ApplicationPath $DesktopExe
    }
    Write-Host ""
    Write-Host "The manager is installed, and its background service may already be running." -ForegroundColor Yellow
    Write-Host "If app-control enforcement is active, the durable release fix is trusted code signing or an explicit allow policy." -ForegroundColor Yellow
    exit 5
}
