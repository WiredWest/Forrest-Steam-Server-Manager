param(
    [string]$ApplicationPath = (Join-Path $env:ProgramFiles "Forrest Steam Server Manager\Desktop\ForrestSteamManager.Desktop.exe"),
    [switch]$TryLaunch
)

$ErrorActionPreference = "Continue"
$DataRoot = Join-Path $env:ProgramData "Forrest Steam Server Manager"
$LogDirectory = Join-Path $DataRoot "Logs"
$ReportPath = Join-Path $LogDirectory "app-control.log"

New-Item -ItemType Directory -Path $LogDirectory -Force | Out-Null

$Lines = [System.Collections.Generic.List[string]]::new()
function Add-Line {
    param([string]$Text = "")
    $Lines.Add($Text)
    Write-Host $Text
}

Add-Line "Forrest Steam Server Manager - application-control diagnostics"
Add-Line "Generated: $(Get-Date -Format o)"
Add-Line "Application: $ApplicationPath"
Add-Line ""

if (-not (Test-Path $ApplicationPath)) {
    Add-Line "ERROR: Desktop executable was not found."
    $Lines | Set-Content -Path $ReportPath -Encoding UTF8
    exit 2
}

Add-Line "Authenticode signature:"
try {
    $Signature = Get-AuthenticodeSignature -FilePath $ApplicationPath
    Add-Line "  Status: $($Signature.Status)"
    Add-Line "  Status message: $($Signature.StatusMessage)"
    Add-Line "  Signer: $($Signature.SignerCertificate.Subject)"
}
catch {
    Add-Line "  Unable to inspect signature: $($_.Exception.Message)"
}

Add-Line ""
Add-Line "Download-zone metadata:"
try {
    $Zone = Get-Item -LiteralPath $ApplicationPath -Stream Zone.Identifier -ErrorAction SilentlyContinue
    if ($Zone) {
        Add-Line "  Zone.Identifier is present."
        try {
            Get-Content -LiteralPath $ApplicationPath -Stream Zone.Identifier -ErrorAction Stop |
                ForEach-Object { Add-Line "  $_" }
        }
        catch {
            Add-Line "  Unable to read Zone.Identifier: $($_.Exception.Message)"
        }
    }
    else {
        Add-Line "  No Zone.Identifier stream is present."
    }
}
catch {
    Add-Line "  Unable to inspect Zone.Identifier: $($_.Exception.Message)"
}

Add-Line ""
Add-Line "Active App Control policies (CiTool):"
$CiTool = Join-Path $env:SystemRoot "System32\CiTool.exe"
if (Test-Path $CiTool) {
    try {
        & $CiTool -lp 2>&1 | ForEach-Object { Add-Line "  $_" }
    }
    catch {
        Add-Line "  CiTool failed: $($_.Exception.Message)"
    }
}
else {
    Add-Line "  CiTool.exe is not available on this version of Windows."
}

Add-Line ""
Add-Line "Recent Code Integrity events for Forrest Steam Server Manager:"
try {
    $Events = Get-WinEvent -FilterHashtable @{
        LogName = 'Microsoft-Windows-CodeIntegrity/Operational'
        StartTime = (Get-Date).AddHours(-2)
        Id = @(3076, 3077, 3089, 3092)
    } -ErrorAction Stop |
        Where-Object {
            $_.Message -match 'ForrestSteamManager|Forrest Steam Server Manager'
        } |
        Select-Object -First 20

    if (-not $Events) {
        Add-Line "  No matching recent events were found."
    }
    else {
        foreach ($Event in $Events) {
            Add-Line "  [$($Event.TimeCreated)] Event $($Event.Id): $(($Event.Message) -replace '[\r\n]+', ' ')"
        }
    }
}
catch {
    Add-Line "  Unable to read Code Integrity events: $($_.Exception.Message)"
}

if ($TryLaunch) {
    Add-Line ""
    Add-Line "Launch test:"
    try {
        Start-Process -FilePath $ApplicationPath -WorkingDirectory (Split-Path -Parent $ApplicationPath)
        Add-Line "  Launch request succeeded."
    }
    catch {
        Add-Line "  Launch request failed: $($_.Exception.Message)"
    }
}

$Lines | Set-Content -Path $ReportPath -Encoding UTF8
Add-Line ""
Add-Line "Report saved to: $ReportPath"
