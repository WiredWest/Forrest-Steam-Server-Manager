$ErrorActionPreference = "Stop"
$Root = Split-Path -Parent $PSScriptRoot
$ReleaseRoot = Join-Path $Root "release"
$PackageRoot = Join-Path $ReleaseRoot "Forrest-Steam-Server-Manager-win-x64"
$ZipPath = Join-Path $ReleaseRoot "Forrest-Steam-Server-Manager-win-x64.zip"

Set-Location $Root

function Invoke-DotNet {
    param(
        [Parameter(Mandatory = $true)]
        [string[]]$Arguments
    )

    & dotnet @Arguments
    if ($LASTEXITCODE -ne 0) {
        throw "dotnet $($Arguments -join ' ') failed with exit code $LASTEXITCODE."
    }
}

if (Test-Path $PackageRoot) {
    Remove-Item $PackageRoot -Recurse -Force
}
if (Test-Path $ZipPath) {
    Remove-Item $ZipPath -Force
}

New-Item -ItemType Directory -Path $PackageRoot -Force | Out-Null

Write-Host "Publishing desktop application..." -ForegroundColor Cyan
Invoke-DotNet -Arguments @(
    "publish", ".\src\ForrestSteamManager.Desktop\ForrestSteamManager.Desktop.csproj",
    "-c", "Release", "-r", "win-x64", "--self-contained", "true",
    "-p:PublishSingleFile=false",
    "-o", (Join-Path $PackageRoot "Desktop")
)

Write-Host "Publishing Windows service..." -ForegroundColor Cyan
Invoke-DotNet -Arguments @(
    "publish", ".\src\ForrestSteamManager.Service\ForrestSteamManager.Service.csproj",
    "-c", "Release", "-r", "win-x64", "--self-contained", "true",
    "-p:PublishSingleFile=false",
    "-o", (Join-Path $PackageRoot "Service")
)

Write-Host "Publishing updater..." -ForegroundColor Cyan
Invoke-DotNet -Arguments @(
    "publish", ".\src\ForrestSteamManager.Updater\ForrestSteamManager.Updater.csproj",
    "-c", "Release", "-r", "win-x64", "--self-contained", "true",
    "-p:PublishSingleFile=false",
    "-o", (Join-Path $PackageRoot "Updater")
)

New-Item -ItemType Directory -Path (Join-Path $PackageRoot "scripts") -Force | Out-Null
Copy-Item ".\scripts\install-service.ps1" (Join-Path $PackageRoot "scripts")
Copy-Item ".\scripts\uninstall-service.ps1" (Join-Path $PackageRoot "scripts")
Copy-Item ".\scripts\create-shortcuts.ps1" (Join-Path $PackageRoot "scripts")
Copy-Item ".\scripts\install-manager.ps1" (Join-Path $PackageRoot "scripts")
Copy-Item ".\scripts\START-FORREST-MANAGER.bat" $PackageRoot
Copy-Item ".\scripts\CREATE-DESKTOP-SHORTCUT.bat" $PackageRoot
Copy-Item ".\scripts\INSTALL-FORREST-MANAGER.bat" $PackageRoot
Copy-Item ".\scripts\diagnose-service.ps1" (Join-Path $PackageRoot "scripts")
Copy-Item ".\scripts\DIAGNOSE-FORREST-SERVICE.bat" $PackageRoot
Copy-Item ".\scripts\app-control-diagnostics.ps1" (Join-Path $PackageRoot "scripts")
Copy-Item ".\scripts\unblock-and-launch.ps1" (Join-Path $PackageRoot "scripts")
Copy-Item ".\scripts\UNBLOCK-AND-LAUNCH-FORREST-MANAGER.bat" $PackageRoot
Copy-Item ".\scripts\DIAGNOSE-FORREST-APP-CONTROL.bat" $PackageRoot
Copy-Item ".\README.md" $PackageRoot
Copy-Item ".\THIRD-PARTY-NOTICES.md" $PackageRoot

Compress-Archive -Path "$PackageRoot\*" -DestinationPath $ZipPath -CompressionLevel Optimal

Write-Host "Standalone package created:" -ForegroundColor Green
Write-Host $ZipPath
