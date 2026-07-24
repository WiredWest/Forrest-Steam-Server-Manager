$ErrorActionPreference = "Continue"
$PackageRoot = Split-Path -Parent $PSScriptRoot
$ServiceExe = Join-Path $PackageRoot "Service\ForrestSteamManager.Service.exe"
$ServiceName = "ForrestSteamServerManager"
$ServiceLog = Join-Path $env:ProgramData "Forrest Steam Server Manager\Logs\service.log"

Write-Host "Forrest Steam Server Manager diagnostics" -ForegroundColor Cyan
Write-Host "Service executable: $ServiceExe"
Write-Host "Service log: $ServiceLog"
Write-Host ""

if (Test-Path $ServiceExe) {
    Write-Host "Compiled service identity:" -ForegroundColor Cyan
    & $ServiceExe --service-info
    Write-Host "Service identity exit code: $LASTEXITCODE"
    Write-Host ""

    Write-Host "Running package self-test..." -ForegroundColor Cyan
    & $ServiceExe --self-test
    Write-Host "Self-test exit code: $LASTEXITCODE"
} else {
    Write-Host "Service executable was not found." -ForegroundColor Red
}

Write-Host ""
Write-Host "Windows service registration:" -ForegroundColor Cyan
Get-CimInstance Win32_Service -Filter "Name='$ServiceName'" |
    Select-Object Name, State, StartMode, StartName, PathName |
    Format-List

Write-Host ""
Write-Host "Recent service log:" -ForegroundColor Cyan
if (Test-Path $ServiceLog) {
    Get-Content $ServiceLog -Tail 80
} else {
    Write-Host "No service log exists."
}


Write-Host ""
Write-Host "Recent Service Control Manager events:" -ForegroundColor Cyan
try {
    Get-WinEvent -FilterHashtable @{
        LogName = 'System'
        ProviderName = 'Service Control Manager'
        StartTime = (Get-Date).AddMinutes(-30)
    } -ErrorAction Stop |
        Where-Object { $_.Message -match 'Forrest Steam Server Manager|ForrestSteamServerManager' } |
        Select-Object -First 10 TimeCreated, Id, LevelDisplayName, Message |
        Format-List
}
catch {
    Write-Host "Unable to read Service Control Manager events: $($_.Exception.Message)"
}
