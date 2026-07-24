$ErrorActionPreference = "Stop"
$ServiceName = "ForrestSteamServerManager"
$DisplayName = "Forrest Steam Server Manager"
$PackageRoot = Split-Path -Parent $PSScriptRoot
$ServiceExe = Join-Path $PackageRoot "Service\ForrestSteamManager.Service.exe"
$DataRoot = Join-Path $env:ProgramData "Forrest Steam Server Manager"
$LogDirectory = Join-Path $DataRoot "Logs"
$ServiceLog = Join-Path $LogDirectory "service.log"
$PreviousServiceLog = Join-Path $LogDirectory "service.previous.log"

$Identity = [Security.Principal.WindowsIdentity]::GetCurrent()
$Principal = New-Object Security.Principal.WindowsPrincipal($Identity)
if (-not $Principal.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)) {
    throw "Run this script from PowerShell as Administrator."
}

if (-not (Test-Path $ServiceExe)) {
    throw "Service executable not found: $ServiceExe"
}

# Files extracted from a downloaded ZIP can retain Mark-of-the-Web metadata.
# Remove it before the self-test and before Windows Service Control Manager
# evaluates the service executable and its adjacent native dependencies.
Get-ChildItem -LiteralPath $PackageRoot -Recurse -File -Force -ErrorAction SilentlyContinue |
    ForEach-Object {
        try { Unblock-File -LiteralPath $_.FullName -ErrorAction Stop } catch { }
        try { Remove-Item -LiteralPath $_.FullName -Stream Zone.Identifier -Force -ErrorAction SilentlyContinue } catch { }
    }

# Verify that the internal service name compiled into the executable matches
# the name this installer registers with Windows. A mismatch causes the SCM
# start request to fail even though the executable passes its console self-test.
$ServiceInfo = @(& $ServiceExe --service-info 2>&1)
if ($LASTEXITCODE -ne 0) {
    throw "Unable to read the service identity from the executable. Exit code: $LASTEXITCODE`n$($ServiceInfo -join [Environment]::NewLine)"
}

$DeclaredServiceNameLine = $ServiceInfo |
    Where-Object { $_.ToString().StartsWith('SERVICE_NAME=', [StringComparison]::OrdinalIgnoreCase) } |
    Select-Object -First 1

if (-not $DeclaredServiceNameLine) {
    throw "The service executable did not report its internal Windows service name. Rebuild the complete package before installing."
}

$DeclaredServiceName = $DeclaredServiceNameLine.ToString().Substring('SERVICE_NAME='.Length).Trim()
if (-not [string]::Equals($DeclaredServiceName, $ServiceName, [StringComparison]::OrdinalIgnoreCase)) {
    throw "Service identity mismatch. The executable declares '$DeclaredServiceName' but the installer is registering '$ServiceName'."
}

Write-Host "Service identity verified: $DeclaredServiceName" -ForegroundColor Green

New-Item -ItemType Directory -Path $LogDirectory -Force | Out-Null

# Give the installing administrator access to the shared application data while
# LocalSystem retains inherited full control for the Windows service.
$Acl = Get-Acl $DataRoot
$Rule = [System.Security.AccessControl.FileSystemAccessRule]::new(
    $Identity.User,
    [System.Security.AccessControl.FileSystemRights]::Modify,
    ([System.Security.AccessControl.InheritanceFlags]::ContainerInherit -bor [System.Security.AccessControl.InheritanceFlags]::ObjectInherit),
    [System.Security.AccessControl.PropagationFlags]::None,
    [System.Security.AccessControl.AccessControlType]::Allow)
$Acl.SetAccessRule($Rule)
Set-Acl -Path $DataRoot -AclObject $Acl

$Existing = Get-Service -Name $ServiceName -ErrorAction SilentlyContinue
if ($Existing) {
    if ($Existing.Status -ne "Stopped") {
        Stop-Service -Name $ServiceName -Force -ErrorAction SilentlyContinue
        try { (Get-Service -Name $ServiceName).WaitForStatus('Stopped', [TimeSpan]::FromSeconds(20)) } catch { }
    }

    sc.exe delete $ServiceName | Out-Null
    for ($Attempt = 0; $Attempt -lt 40; $Attempt++) {
        if (-not (Get-Service -Name $ServiceName -ErrorAction SilentlyContinue)) { break }
        Start-Sleep -Milliseconds 300
    }
}

if (Test-Path $PreviousServiceLog) {
    Remove-Item $PreviousServiceLog -Force -ErrorAction SilentlyContinue
}
if (Test-Path $ServiceLog) {
    Move-Item $ServiceLog $PreviousServiceLog -Force
}

Write-Host "Validating the service package before installation..." -ForegroundColor Cyan
$SelfTest = Start-Process `
    -FilePath $ServiceExe `
    -ArgumentList "--self-test" `
    -WorkingDirectory (Split-Path -Parent $ServiceExe) `
    -Wait `
    -PassThru `
    -NoNewWindow

if ($SelfTest.ExitCode -ne 0) {
    $LogTail = if (Test-Path $ServiceLog) {
        (Get-Content $ServiceLog -Tail 40 -ErrorAction SilentlyContinue) -join [Environment]::NewLine
    } else {
        "No service log was created."
    }
    throw "The service package failed its pre-install self-test with exit code $($SelfTest.ExitCode).`n`n$LogTail"
}

New-Service `
    -Name $ServiceName `
    -BinaryPathName ('"' + $ServiceExe + '"') `
    -DisplayName $DisplayName `
    -Description "Controls, discovers, installs, and monitors SteamCMD dedicated game servers for the Forrest desktop application." `
    -StartupType Automatic | Out-Null

sc.exe config $ServiceName start= delayed-auto | Out-Null
sc.exe failure $ServiceName reset= 86400 actions= restart/5000/restart/15000/restart/60000 | Out-Null
sc.exe failureflag $ServiceName 1 | Out-Null

Start-Service -Name $ServiceName
try {
    (Get-Service -Name $ServiceName).WaitForStatus('Running', [TimeSpan]::FromSeconds(25))
}
catch {
    # The detailed readiness check below supplies the useful error.
}

$Ready = $false
for ($Attempt = 0; $Attempt -lt 60; $Attempt++) {
    $Current = Get-Service -Name $ServiceName -ErrorAction SilentlyContinue
    if (-not $Current -or $Current.Status -eq 'Stopped') {
        break
    }

    if (Test-Path $ServiceLog) {
        $Ready = [bool](Select-String -Path $ServiceLog -Pattern "READY: Named pipe" -Quiet -ErrorAction SilentlyContinue)
        if ($Ready) { break }
    }

    Start-Sleep -Milliseconds 500
}

$Current = Get-Service -Name $ServiceName -ErrorAction SilentlyContinue
if (-not $Ready -or -not $Current -or $Current.Status -ne 'Running') {
    $LogTail = if (Test-Path $ServiceLog) {
        (Get-Content $ServiceLog -Tail 60 -ErrorAction SilentlyContinue) -join [Environment]::NewLine
    } else {
        "No service log was created."
    }

    $EventTail = try {
        (Get-WinEvent -FilterHashtable @{
            LogName = 'Application'
            StartTime = (Get-Date).AddMinutes(-10)
        } -ErrorAction SilentlyContinue |
            Where-Object {
                $_.ProviderName -in @('.NET Runtime', 'Application Error', 'Windows Error Reporting') -and
                $_.Message -match 'ForrestSteamManager.Service'
            } |
            Select-Object -First 5 |
            ForEach-Object { "[$($_.TimeCreated)] $($_.ProviderName): $($_.Message)" }) -join [Environment]::NewLine
    } catch {
        "Unable to read the Windows Application event log: $($_.Exception.Message)"
    }

    throw @"
The service did not become ready.
Current Windows service status: $($Current.Status)
Executable: $ServiceExe

Service log:
$LogTail

Recent Windows application events:
$EventTail
"@
}

$ShortcutScript = Join-Path $PSScriptRoot "create-shortcuts.ps1"
if (Test-Path $ShortcutScript) {
    & $ShortcutScript -PackageRoot $PackageRoot -AllUsers
}
else {
    Write-Warning "Shortcut helper was not found: $ShortcutScript"
}

Write-Host "$DisplayName service installed, tested, and connected." -ForegroundColor Green
Write-Host "A desktop shortcut and Start menu shortcut were created for all users." -ForegroundColor Green
