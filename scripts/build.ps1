$ErrorActionPreference = "Stop"
$Root = Split-Path -Parent $PSScriptRoot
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

Write-Host "Restoring Forrest Steam Server Manager..." -ForegroundColor Cyan
Invoke-DotNet -Arguments @("restore", ".\ForrestSteamManager.sln")

Write-Host "Building Release configuration..." -ForegroundColor Cyan
Invoke-DotNet -Arguments @("build", ".\ForrestSteamManager.sln", "-c", "Release", "--no-restore")

Write-Host "Build completed successfully." -ForegroundColor Green
