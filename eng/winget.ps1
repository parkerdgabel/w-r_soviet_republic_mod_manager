<#
.SYNOPSIS
    Writes the winget manifests for a release from the templates in packaging/winget.

.DESCRIPTION
    Reads the release files from -Assets to compute their SHA-256, fills in the templates and
    writes them under -Output in the layout of the microsoft/winget-pkgs repository:

        manifests/<p>/<Publisher>/WrsrModManager/<version>/...
        manifests/<p>/<Publisher>/wrmm/<version>/...

    With -Validate, runs "winget validate" on each manifest folder when winget is installed.
    Works in Windows PowerShell 5.1 and in PowerShell 7 on any system. Keep this file ASCII.

.EXAMPLE
    eng/winget.ps1 -Version 0.1.0 -Assets artifacts/release -Output artifacts/winget -Validate
#>
param(
    [Parameter(Mandatory = $true)][string]$Version,
    [Parameter(Mandatory = $true)][string]$Assets,
    [Parameter(Mandatory = $true)][string]$Output,
    # First half of the package identifiers. Decide before the first submission; it cannot be renamed later.
    [string]$Publisher = 'WrsrModManager',
    [string]$Repository = 'parkerdgabel/w-r_soviet_republic_mod_manager',
    [string]$ReleaseDate = '',
    [switch]$Validate
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version 2

$root = Split-Path $PSScriptRoot -Parent
$templates = Join-Path $root 'packaging/winget'
$assetsPath = (Resolve-Path $Assets).Path
if (-not $ReleaseDate) { $ReleaseDate = (Get-Date).ToUniversalTime().ToString('yyyy-MM-dd') }
$repositoryUrl = "https://github.com/$Repository"
$downloadUrl = "$repositoryUrl/releases/download/v$Version"

function Expand-Template([string]$text) {
    $text = $text.Replace('{{Version}}', $Version).Replace('{{Publisher}}', $Publisher).Replace('{{RepositoryUrl}}', $repositoryUrl)
    $text = $text.Replace('{{DownloadUrl}}', $downloadUrl).Replace('{{ReleaseDate}}', $ReleaseDate)
    return [regex]::Replace($text, '\{\{Sha256:([^}]+)\}\}', {
            param($match)
            $file = Join-Path $assetsPath $match.Groups[1].Value
            if (-not (Test-Path $file)) { throw "The release file $($match.Groups[1].Value) is not in $assetsPath." }
            return (Get-FileHash -Algorithm SHA256 -Path $file).Hash.ToUpperInvariant()
        })
}

$folders = @()
foreach ($package in @(@('app', 'WrsrModManager'), @('wrmm', 'wrmm'))) {
    $prefix = $package[0]
    $name = $package[1]
    $identifier = "$Publisher.$name"
    $folder = Join-Path $Output (Join-Path 'manifests' (Join-Path $Publisher.Substring(0, 1).ToLowerInvariant() (Join-Path $Publisher (Join-Path $name $Version))))
    New-Item -ItemType Directory -Force -Path $folder | Out-Null

    $files = @(
        @("$prefix.yaml", "$identifier.yaml"),
        @("$prefix.installer.yaml", "$identifier.installer.yaml"),
        @("$prefix.locale.en-US.yaml", "$identifier.locale.en-US.yaml")
    )
    foreach ($file in $files) {
        $text = Expand-Template ([IO.File]::ReadAllText((Join-Path $templates $file[0])))
        if ($text -match '\{\{') { throw "A placeholder was left unfilled in $($file[0])." }
        # winget wants UTF-8 without a byte-order mark.
        [IO.File]::WriteAllText((Join-Path $folder $file[1]), $text, (New-Object System.Text.UTF8Encoding $false))
    }
    Write-Host "Wrote $folder"
    $folders += $folder
}

if ($Validate) {
    $winget = Get-Command winget -ErrorAction SilentlyContinue
    if (-not $winget) {
        Write-Host 'winget is not installed here, so the manifests were NOT validated.'
        if ($env:GITHUB_ACTIONS) { Write-Host '::warning::winget is not available on this runner; the winget manifests were not validated.' }
    }
    else {
        foreach ($folder in $folders) {
            & winget validate --manifest $folder --disable-interactivity
            if ($LASTEXITCODE -ne 0) { throw "winget rejected the manifest in $folder (exit code $LASTEXITCODE)." }
        }
        Write-Host 'winget accepted both manifests.'
    }
}
