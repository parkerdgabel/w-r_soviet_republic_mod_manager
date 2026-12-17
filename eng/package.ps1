<#
.SYNOPSIS
    Builds the Windows release files: the desktop app zip, the wrmm zip and the installer.

.DESCRIPTION
    Writes into the output folder (default artifacts/release):

        WrsrModManager-<version>-<runtime>.zip          the desktop app with wrmm.exe
        WrsrModManager-<version>-<runtime>-setup.exe    the per-user installer (Inno Setup)
        wrmm-<version>-<runtime>.zip                    wrmm.exe on its own

    The unpacked app is left in artifacts/stage/WrsrModManager-<version>-<runtime> for testing.
    Runs on Windows only. Keep this file ASCII (Windows PowerShell 5.1 reads it too).

.EXAMPLE
    eng/package.ps1 -Version 0.1.0 -Runtime win-x64
#>
param(
    [Parameter(Mandatory = $true)][string]$Version,
    [ValidateSet('win-x64', 'win-arm64')][string]$Runtime = 'win-x64',
    [string]$Output = '',
    [switch]$SkipInstaller
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version 2

$root = Split-Path $PSScriptRoot -Parent
if (-not $Output) { $Output = Join-Path $root 'artifacts/release' }
$stage = Join-Path $root 'artifacts/stage'
$appName = "WrsrModManager-$Version-$Runtime"
$cliName = "wrmm-$Version-$Runtime"
$appPublish = Join-Path $stage "publish-app-$Runtime"
$cliPublish = Join-Path $stage "publish-cli-$Runtime"
$appFolder = Join-Path $stage $appName
$cliFolder = Join-Path $stage $cliName

function Reset-Folder([string]$path) {
    if (Test-Path $path) { Remove-Item -Recurse -Force $path }
    New-Item -ItemType Directory -Force -Path $path | Out-Null
}

function Invoke-Checked([string]$what, [scriptblock]$command) {
    & $command
    if ($LASTEXITCODE -ne 0) { throw "$what failed with exit code $LASTEXITCODE." }
}

function Find-InnoSetup {
    $onPath = Get-Command iscc.exe -ErrorAction SilentlyContinue
    if ($onPath) { return $onPath.Source }
    $candidates = @()
    foreach ($base in @(${env:ProgramFiles(x86)}, $env:ProgramFiles, (Join-Path $env:LOCALAPPDATA 'Programs'))) {
        if ($base) { $candidates += (Join-Path $base 'Inno Setup 6\ISCC.exe') }
    }
    foreach ($candidate in $candidates) {
        if (Test-Path $candidate) { return $candidate }
    }
    return $null
}

foreach ($folder in @($appPublish, $cliPublish, $appFolder, $cliFolder)) { Reset-Folder $folder }
New-Item -ItemType Directory -Force -Path $Output | Out-Null
$Output = (Resolve-Path $Output).Path

Write-Host "== Publishing the desktop app ($Runtime, $Version)"
Invoke-Checked 'Publishing the desktop app' {
    dotnet publish (Join-Path $root 'src/Wrsr.ModManager.App') --configuration Release --runtime $Runtime "-p:Version=$Version" --output $appPublish
}

Write-Host "== Publishing wrmm ($Runtime, $Version)"
Invoke-Checked 'Publishing wrmm' {
    dotnet publish (Join-Path $root 'src/Wrsr.ModManager.Cli') --configuration Release --runtime $Runtime --self-contained -p:PublishSingleFile=true "-p:Version=$Version" --output $cliPublish
}

# The app folder: everything the publish produced except the API documentation files, plus wrmm.
Copy-Item -Path (Join-Path $appPublish '*') -Destination $appFolder -Recurse
Get-ChildItem -Path $appFolder -Filter 'Wrsr.ModManager.*.xml' | Remove-Item -Force
Copy-Item (Join-Path $cliPublish 'wrmm.exe') $appFolder
Copy-Item (Join-Path $cliPublish 'wrmm.exe') $cliFolder
foreach ($folder in @($appFolder, $cliFolder)) {
    Copy-Item (Join-Path $root 'LICENSE') (Join-Path $folder 'LICENSE.txt')
    Copy-Item (Join-Path $root 'LICENSE-EXCEPTION.md') $folder
    Copy-Item (Join-Path $root 'THIRD-PARTY-NOTICES.md') $folder
}

foreach ($required in @('WrsrModManager.exe', 'wrmm.exe')) {
    if (-not (Test-Path (Join-Path $appFolder $required))) { throw "The app folder is missing $required." }
}
if (-not (Get-ChildItem -Path $appFolder -Filter 'WrsrModManager*.pri') -and -not (Test-Path (Join-Path $appFolder 'resources.pri'))) {
    throw "The app folder has no .pri file with the app's compiled pages; the app would not start. Check EnableMsixTooling in the app project."
}

Write-Host '== Writing the zips'
foreach ($pair in @(@($appFolder, $appName), @($cliFolder, $cliName))) {
    $zip = Join-Path $Output ($pair[1] + '.zip')
    if (Test-Path $zip) { Remove-Item -Force $zip }
    Compress-Archive -Path (Join-Path $pair[0] '*') -DestinationPath $zip -CompressionLevel Optimal
    Write-Host "Wrote $zip"
}

if ($SkipInstaller) {
    Write-Host 'Skipping the installer as asked.'
    exit 0
}

Write-Host '== Building the installer'
$iscc = Find-InnoSetup
if (-not $iscc -and $env:CI) {
    Write-Host 'Inno Setup is not on this machine; installing it with Chocolatey.'
    Invoke-Checked 'Installing Inno Setup' { choco install innosetup --yes --no-progress }
    $iscc = Find-InnoSetup
}
if (-not $iscc) {
    throw 'Inno Setup 6 was not found. Install it from https://jrsoftware.org/isdl.php, or pass -SkipInstaller.'
}

$arch = if ($Runtime -eq 'win-arm64') { 'arm64' } else { 'x64' }
$numeric = ($Version -split '[-+]')[0]
Invoke-Checked 'Compiling the installer' {
    & $iscc "/DAppVersion=$Version" "/DNumericVersion=$numeric" "/DArch=$arch" "/DSourceDir=$appFolder" "/DOutputDir=$Output" "/DOutputName=$appName-setup" (Join-Path $root 'packaging/installer/WrsrModManager.iss')
}
Write-Host "Wrote $(Join-Path $Output ($appName + '-setup.exe'))"
