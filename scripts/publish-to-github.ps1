[CmdletBinding()]
param()

$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'

$Root = Split-Path -Parent $PSScriptRoot
$ConfigPath = Join-Path $Root 'PUBLISH-CONFIG.ps1'

if (-not (Test-Path $ConfigPath)) {
    throw "Publishing configuration not found: $ConfigPath"
}

. $ConfigPath

function Write-Step([string]$Message) {
    Write-Host ""
    Write-Host "==> $Message" -ForegroundColor Cyan
}

function Invoke-Native {
    param(
        [Parameter(Mandatory=$true)][string]$FilePath,
        [Parameter(ValueFromRemainingArguments=$true)][string[]]$Arguments
    )

    # Windows PowerShell can turn native stderr into NativeCommandError records when
    # ErrorActionPreference is Stop. Let the native process finish, then trust its
    # actual exit code instead. This keeps normal Git/GitHub diagnostics visible.
    $previousErrorActionPreference = $ErrorActionPreference
    try {
        $ErrorActionPreference = 'Continue'
        & $FilePath @Arguments
        $exitCode = $LASTEXITCODE
    }
    finally {
        $ErrorActionPreference = $previousErrorActionPreference
    }

    if ($exitCode -ne 0) {
        throw "$FilePath $($Arguments -join ' ') failed with exit code $exitCode."
    }
}


function Test-NativeSuccess {
    param(
        [Parameter(Mandatory=$true)][string]$FilePath,
        [Parameter(ValueFromRemainingArguments=$true)][string[]]$Arguments
    )

    $stdout = [System.IO.Path]::GetTempFileName()
    $stderr = [System.IO.Path]::GetTempFileName()
    try {
        $process = Start-Process -FilePath $FilePath -ArgumentList $Arguments -Wait -PassThru -NoNewWindow `
            -RedirectStandardOutput $stdout -RedirectStandardError $stderr
        return ($process.ExitCode -eq 0)
    }
    finally {
        Remove-Item $stdout,$stderr -Force -ErrorAction SilentlyContinue
    }
}

function Refresh-Path {
    $machine = [Environment]::GetEnvironmentVariable('Path', 'Machine')
    $user = [Environment]::GetEnvironmentVariable('Path', 'User')
    $env:Path = "$machine;$user"
}

function Ensure-Command {
    param(
        [Parameter(Mandatory=$true)][string]$Command,
        [Parameter(Mandatory=$true)][string]$WingetId,
        [Parameter(Mandatory=$true)][string]$FriendlyName
    )

    if (Get-Command $Command -ErrorAction SilentlyContinue) {
        return
    }

    Write-Step "$FriendlyName is not installed"

    if (-not (Get-Command winget.exe -ErrorAction SilentlyContinue)) {
        throw "$FriendlyName is required, and winget.exe is not available to install it automatically."
    }

    Write-Host "Installing $FriendlyName with winget..." -ForegroundColor Yellow
    Invoke-Native winget.exe install --id $WingetId --exact --accept-package-agreements --accept-source-agreements --silent
    Refresh-Path

    if (-not (Get-Command $Command -ErrorAction SilentlyContinue)) {
        throw "$FriendlyName was installed but '$Command' is still unavailable. Close this window and run AUTO-PUBLISH-TO-GITHUB.bat again."
    }
}

Set-Location $Root

Write-Step "Checking publishing package"
if (-not (Test-Path (Join-Path $Root '.git'))) {
    throw 'This package does not contain its prepared Git repository (.git).'
}
if (-not (Test-Path (Join-Path $Root $ReleaseNotesFile))) {
    throw "Release notes are missing: $ReleaseNotesFile"
}
if (-not (Test-Path (Join-Path $Root $ReleaseAsset))) {
    throw "Release asset is missing: $ReleaseAsset"
}
if ($RepositoryVisibility -ne 'public') {
    throw "This publisher was prepared for a public repository, but RepositoryVisibility is '$RepositoryVisibility'."
}

Ensure-Command -Command 'git.exe' -WingetId 'Git.Git' -FriendlyName 'Git for Windows'
Ensure-Command -Command 'gh.exe' -WingetId 'GitHub.cli' -FriendlyName 'GitHub CLI'

Write-Step "Checking GitHub authentication"
if (-not (Test-NativeSuccess gh.exe auth status)) {
    Write-Host "GitHub authentication is required." -ForegroundColor Yellow
    Write-Host "A browser sign-in may open. Complete the GitHub login, then return here." -ForegroundColor Yellow
    Invoke-Native gh.exe auth login --web --git-protocol https
}

$AuthenticatedUser = (& gh.exe api user --jq '.login').Trim()
if ([string]::IsNullOrWhiteSpace($AuthenticatedUser)) {
    throw 'Could not determine the authenticated GitHub account.'
}

$Owner = if ([string]::IsNullOrWhiteSpace($RepositoryOwner)) { $AuthenticatedUser } else { $RepositoryOwner.Trim() }
$FullRepository = "$Owner/$RepositoryName"

Write-Host "Authenticated GitHub account: $AuthenticatedUser" -ForegroundColor Green
Write-Host "Target repository:             $FullRepository" -ForegroundColor Green
Write-Host "Visibility:                    PUBLIC" -ForegroundColor Green

if ($RunBuildValidation) {
    Write-Step "Validating the .NET solution before publishing"
    Ensure-Command -Command 'dotnet.exe' -WingetId 'Microsoft.DotNet.SDK.10' -FriendlyName '.NET 10 SDK'
    Invoke-Native dotnet.exe restore '.\ForrestSteamManager.sln'
    Invoke-Native dotnet.exe build '.\ForrestSteamManager.sln' -c Release --no-restore
}

Write-Step "Checking Git repository"
$currentBranch = (& git.exe branch --show-current).Trim()
if ($currentBranch -ne 'main') {
    Invoke-Native git.exe checkout main
}

$status = (& git.exe status --porcelain)
if ($status) {
    throw "The repository has uncommitted changes. Publishing was stopped to avoid uploading an unintended working tree.`n$status"
}

if (-not (Test-NativeSuccess git.exe rev-parse --verify $ReleaseTag)) {
    throw "Required release tag '$ReleaseTag' is missing from the prepared repository."
}

Write-Step "Creating or connecting the GitHub repository"
$RepoExists = Test-NativeSuccess gh.exe repo view $FullRepository --json nameWithOwner

if (-not $RepoExists) {
    Write-Host "Repository does not exist yet. Creating PUBLIC repository $FullRepository..." -ForegroundColor Yellow
    try {
        Invoke-Native gh.exe repo create $FullRepository --public --source . --remote origin --description $RepositoryDescription
    }
    catch {
        throw "GitHub could not create '$FullRepository'. Verify that '$AuthenticatedUser' is allowed to create repositories under '$Owner'. If you want the repository under the signed-in account instead, leave RepositoryOwner blank in PUBLISH-CONFIG.ps1. Details: $($_.Exception.Message)"
    }

    if (-not (Test-NativeSuccess gh.exe repo view $FullRepository --json nameWithOwner)) {
        throw "GitHub reported that '$FullRepository' was created, but it could not be verified afterward."
    }
} else {
    Write-Host "Repository already exists; it will be updated." -ForegroundColor Yellow

    $originExists = Test-NativeSuccess git.exe remote get-url origin

    $TargetUrl = "https://github.com/$FullRepository.git"
    if ($originExists) {
        Invoke-Native git.exe remote set-url origin $TargetUrl
    } else {
        Invoke-Native git.exe remote add origin $TargetUrl
    }

    $visibility = (& gh.exe repo view $FullRepository --json visibility --jq '.visibility').Trim()
    if ($visibility -ne 'PUBLIC') {
        Write-Host "Changing repository visibility to PUBLIC..." -ForegroundColor Yellow
        Invoke-Native gh.exe repo edit $FullRepository --visibility public --accept-visibility-change-consequences
    }
}

Write-Step "Applying repository description and topics"
Invoke-Native gh.exe repo edit $FullRepository --description $RepositoryDescription --enable-issues --delete-branch-on-merge
foreach ($topic in $RepositoryTopics) {
    if (-not (Test-NativeSuccess gh.exe repo edit $FullRepository --add-topic $topic)) {
        Write-Warning "Could not add GitHub topic '$topic'. Publishing will continue."
    }
}

Write-Step "Pushing main branch and release tag"
Invoke-Native git.exe push -u origin main
Invoke-Native git.exe push origin --tags

$AssetPath = Join-Path $Root $ReleaseAsset
$NotesPath = Join-Path $Root $ReleaseNotesFile

Write-Step "Publishing GitHub release $ReleaseTag"
$ReleaseExists = Test-NativeSuccess gh.exe release view $ReleaseTag --repo $FullRepository

if ($ReleaseExists) {
    Write-Host "Release already exists; updating its title, notes, and asset." -ForegroundColor Yellow
    Invoke-Native gh.exe release edit $ReleaseTag --repo $FullRepository --title $ReleaseTitle --notes-file $NotesPath
    Invoke-Native gh.exe release upload $ReleaseTag $AssetPath --repo $FullRepository --clobber
} else {
    Invoke-Native gh.exe release create $ReleaseTag $AssetPath --repo $FullRepository --verify-tag --title $ReleaseTitle --notes-file $NotesPath
}

$RepoUrl = "https://github.com/$FullRepository"
$ReleaseUrl = "$RepoUrl/releases/tag/$ReleaseTag"
$ResultPath = Join-Path $Root 'PUBLISHED-REPOSITORY.txt'
@"
Forrest Steam Server Manager GitHub publication completed successfully.

Repository: $RepoUrl
Release:    $ReleaseUrl
Published:  $(Get-Date -Format 'yyyy-MM-dd HH:mm:ss')
Account:    $AuthenticatedUser
Visibility: Public
"@ | Set-Content -Path $ResultPath -Encoding UTF8

Write-Host ""
Write-Host "PUBLICATION COMPLETE" -ForegroundColor Green
Write-Host "Repository: $RepoUrl" -ForegroundColor Green
Write-Host "Release:    $ReleaseUrl" -ForegroundColor Green
Write-Host ""
Write-Host "A record was written to: $ResultPath"

if ($OpenRepositoryWhenFinished) {
    try {
        Start-Process $RepoUrl
    } catch {
        Write-Warning "The repository was published, but the browser could not be opened automatically."
    }
}
