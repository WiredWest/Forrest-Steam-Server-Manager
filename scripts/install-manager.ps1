param(
    [switch]$NoLaunch
)

$ErrorActionPreference = "Stop"

$Identity = [Security.Principal.WindowsIdentity]::GetCurrent()
$Principal = New-Object Security.Principal.WindowsPrincipal($Identity)
$IsAdministrator = $Principal.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)

if (-not $IsAdministrator) {
    $Arguments = @(
        "-NoProfile",
        "-ExecutionPolicy", "Bypass",
        "-File", ('"' + $PSCommandPath + '"')
    )
    if ($NoLaunch) { $Arguments += "-NoLaunch" }

    $Process = Start-Process powershell.exe -Verb RunAs -Wait -PassThru -ArgumentList $Arguments
    exit $Process.ExitCode
}

$SourceRoot = Split-Path -Parent $PSScriptRoot
$InstallRoot = Join-Path $env:ProgramFiles "Forrest Steam Server Manager"
$ServiceName = "ForrestSteamServerManager"

function Remove-DownloadZone {
    param([Parameter(Mandatory = $true)][string]$Path)

    if (-not (Test-Path $Path)) { return }

    Get-ChildItem -LiteralPath $Path -Recurse -File -Force -ErrorAction SilentlyContinue |
        ForEach-Object {
            try { Unblock-File -LiteralPath $_.FullName -ErrorAction Stop } catch { }
            try { Remove-Item -LiteralPath $_.FullName -Stream Zone.Identifier -Force -ErrorAction SilentlyContinue } catch { }
        }
}


# Stop the old service before replacing its files.
$Existing = Get-Service -Name $ServiceName -ErrorAction SilentlyContinue
if ($Existing -and $Existing.Status -ne 'Stopped') {
    Stop-Service -Name $ServiceName -Force -ErrorAction SilentlyContinue
    try { (Get-Service -Name $ServiceName).WaitForStatus('Stopped', [TimeSpan]::FromSeconds(20)) } catch { }
}

# A previous stalled install or catalog refresh can leave the service-owned
# SteamCMD child process behind after the service is stopped. Terminate only
# the Forrest-managed copy, never an unrelated SteamCMD session.
$ManagedSteamCmdRoot = Join-Path $env:ProgramData "Forrest Steam Server Manager\SteamCMD"
Get-CimInstance Win32_Process -Filter "Name='steamcmd.exe'" -ErrorAction SilentlyContinue |
    Where-Object {
        $_.ExecutablePath -and
        $_.ExecutablePath.StartsWith($ManagedSteamCmdRoot, [StringComparison]::OrdinalIgnoreCase)
    } |
    ForEach-Object {
        Write-Host "Stopping previous Forrest SteamCMD job (PID $($_.ProcessId))..." -ForegroundColor Yellow
        Invoke-CimMethod -InputObject $_ -MethodName Terminate -ErrorAction SilentlyContinue | Out-Null
    }

if (-not [string]::Equals(
    [IO.Path]::GetFullPath($SourceRoot).TrimEnd('\'),
    [IO.Path]::GetFullPath($InstallRoot).TrimEnd('\'),
    [StringComparison]::OrdinalIgnoreCase)) {

    Write-Host "Preparing downloaded package files..." -ForegroundColor Cyan
    Remove-DownloadZone -Path $SourceRoot

    Write-Host "Installing application files to $InstallRoot ..." -ForegroundColor Cyan
    New-Item -ItemType Directory -Path $InstallRoot -Force | Out-Null

    # Mirror the package into Program Files. Robocopy exit codes 0-7 are success.
    & robocopy.exe $SourceRoot $InstallRoot /MIR /R:2 /W:1 /NFL /NDL /NJH /NJS /NP
    $RoboCode = $LASTEXITCODE
    if ($RoboCode -gt 7) {
        throw "Unable to copy the application into Program Files. Robocopy exit code: $RoboCode"
    }
}

# Robocopy can preserve alternate data streams. Remove Internet-zone metadata
# again from the final Program Files copy before Windows evaluates the binaries.
Remove-DownloadZone -Path $InstallRoot

$InstalledServiceScript = Join-Path $InstallRoot "scripts\install-service.ps1"
if (-not (Test-Path $InstalledServiceScript)) {
    throw "Installed service script not found: $InstalledServiceScript"
}

& $InstalledServiceScript

$DesktopExe = Join-Path $InstallRoot "Desktop\ForrestSteamManager.Desktop.exe"
if (-not $NoLaunch -and (Test-Path $DesktopExe)) {
    try {
        Start-Process -FilePath $DesktopExe -WorkingDirectory (Split-Path -Parent $DesktopExe)
        Write-Host "Forrest Steam Server Manager launched." -ForegroundColor Green
    }
    catch {
        $DiagnosticScript = Join-Path $InstallRoot "scripts\app-control-diagnostics.ps1"
        Write-Warning "The application and service were installed, but Windows blocked the automatic desktop launch: $($_.Exception.Message)"

        if (Test-Path $DiagnosticScript) {
            & $DiagnosticScript -ApplicationPath $DesktopExe
        }

        Write-Host "Installation completed. Use UNBLOCK-AND-LAUNCH-FORREST-MANAGER.bat or review the app-control report." -ForegroundColor Yellow
        Write-Host "Report: $env:ProgramData\Forrest Steam Server Manager\Logs\app-control.log" -ForegroundColor Yellow
        # A launch-policy block must not incorrectly report that service installation failed.
        exit 0
    }
}
