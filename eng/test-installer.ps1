<#
.SYNOPSIS
    Installs, checks and uninstalls the per-user installer, for real, on this machine.

.DESCRIPTION
    Meant for CI runners and throwaway machines. It installs WRSR Mod Manager for the current
    user and removes it again, twice:

      1. With the "add wrmm to PATH" task: files, Start menu shortcut, uninstall entry, version
         and the user's PATH are checked, the installed app is started (eng/smoke-app.ps1),
         then it is uninstalled and everything must be gone - except the data folder, which an
         uninstall must never touch.
      2. Without the task: the user's PATH must be left alone.

    Keep this file ASCII (Windows PowerShell 5.1 reads it too).

.EXAMPLE
    eng/test-installer.ps1 -Installer artifacts/release/WrsrModManager-0.1.0-win-x64-setup.exe -Version 0.1.0 -Output artifacts/smoke-installed
#>
param(
    [Parameter(Mandatory = $true)][string]$Installer,
    [Parameter(Mandatory = $true)][string]$Version,
    [Parameter(Mandatory = $true)][string]$Output
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version 2

$installerPath = (Resolve-Path $Installer).Path
New-Item -ItemType Directory -Force -Path $Output | Out-Null
$Output = (Resolve-Path $Output).Path

$appDir = Join-Path $env:LOCALAPPDATA 'Programs\WRSR Mod Manager'
$shortcut = Join-Path $env:APPDATA 'Microsoft\Windows\Start Menu\Programs\WRSR Mod Manager.lnk'
$uninstallKey = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Uninstall\{6F0D6C0E-3B1D-4F5E-9A6C-7C2B6D0B8E41}_is1'
$dataFolder = Join-Path $env:LOCALAPPDATA 'WrsrModManager'
$marker = Join-Path $dataFolder 'installer-test-marker.txt'

$script:problems = New-Object System.Collections.Generic.List[string]

function Check([bool]$condition, [string]$what) {
    if ($condition) {
        Write-Host "  ok: $what"
    }
    else {
        Write-Host "  FAILED: $what"
        $script:problems.Add($what)
    }
}

function Get-UserPath {
    $value = (Get-Item 'HKCU:\Environment').GetValue('Path', '', 'DoNotExpandEnvironmentNames')
    return [string]$value
}

function Test-OnUserPath([string]$folder) {
    return ((';' + (Get-UserPath) + ';').ToUpperInvariant().Contains(';' + $folder.ToUpperInvariant() + ';'))
}

function Install([string]$tasks, [string]$log) {
    $arguments = @('/VERYSILENT', '/SUPPRESSMSGBOXES', '/NORESTART', '/CURRENTUSER', "/TASKS=$tasks", "/LOG=$log")
    $process = Start-Process -FilePath $installerPath -ArgumentList $arguments -Wait -PassThru
    if ($process.ExitCode -ne 0) {
        if (Test-Path $log) { Get-Content $log -Tail 40 | Write-Host }
        throw "The installer ended with exit code $($process.ExitCode)."
    }
}

function Uninstall {
    $uninstaller = Join-Path $appDir 'unins000.exe'
    if (-not (Test-Path $uninstaller)) { throw "The uninstaller was not found at $uninstaller." }
    Start-Process -FilePath $uninstaller -ArgumentList @('/VERYSILENT', '/SUPPRESSMSGBOXES', '/NORESTART') -Wait | Out-Null

    # The uninstaller hands over to a copy of itself, so "finished" is when the folder is gone.
    $deadline = (Get-Date).AddSeconds(90)
    while ((Test-Path $appDir) -and (Get-Date) -lt $deadline) { Start-Sleep -Milliseconds 500 }
}

if (Test-Path $appDir) { throw "WRSR Mod Manager is already installed in $appDir. This test installs and removes it, so run it on a machine without it." }
$pathBefore = Get-UserPath
$dataExisted = Test-Path $dataFolder
if (Test-Path $marker) { Remove-Item -Force $marker }

# ---------------------------------------------------------------- 1. with the PATH task

Write-Host '== Install with "add wrmm to PATH"'
Install 'addtopath' (Join-Path $Output 'install-1.log')

Check (Test-Path (Join-Path $appDir 'WrsrModManager.exe')) 'the app is installed'
Check (Test-Path (Join-Path $appDir 'wrmm.exe')) 'wrmm is installed'
Check (Test-Path (Join-Path $appDir 'LICENSE.txt')) 'the licence is installed'
Check (Test-Path (Join-Path $appDir 'LICENSE-EXCEPTION.md')) 'the additional permission is installed'
Check (Test-Path $shortcut) 'the Start menu shortcut exists'
Check (Test-Path $uninstallKey) 'the uninstall entry exists'
if (Test-Path $uninstallKey) {
    Check ((Get-ItemProperty $uninstallKey).DisplayVersion -eq $Version) "the uninstall entry shows version $Version"
}
Check (Test-OnUserPath $appDir) 'the install folder is on the user PATH'

$wrmm = Join-Path $appDir 'wrmm.exe'
if (Test-Path $wrmm) {
    $reported = (& $wrmm --version | Out-String).Trim()
    Check ($reported -eq $Version -or $reported.StartsWith($Version + '+')) "wrmm reports version $Version (it says '$reported')"
}

Write-Host '== Start the installed app'
& (Join-Path $PSScriptRoot 'smoke-app.ps1') -AppDir $appDir -Wrmm $wrmm -Output $Output
Check ($LASTEXITCODE -eq 0) 'the installed app starts and opens every page'

# An uninstall must leave the user's data alone.
New-Item -ItemType Directory -Force -Path $dataFolder | Out-Null
Set-Content -Path $marker -Value 'left by eng/test-installer.ps1'

Write-Host '== Uninstall'
Uninstall
Check (-not (Test-Path $appDir)) 'the program folder is gone'
Check (-not (Test-Path $shortcut)) 'the Start menu shortcut is gone'
Check (-not (Test-Path $uninstallKey)) 'the uninstall entry is gone'
Check (-not (Test-OnUserPath $appDir)) 'the install folder is off the user PATH again'
Check ((Get-UserPath) -eq $pathBefore) 'the user PATH is exactly what it was before'
Check (Test-Path $marker) 'the data folder was left alone'

# ---------------------------------------------------------------- 2. without the PATH task

Write-Host '== Install without "add wrmm to PATH"'
Install '' (Join-Path $Output 'install-2.log')
Check (Test-Path (Join-Path $appDir 'WrsrModManager.exe')) 'the app is installed again'
Check (-not (Test-OnUserPath $appDir)) 'the user PATH was not changed'

Write-Host '== Uninstall'
Uninstall
Check (-not (Test-Path $appDir)) 'the program folder is gone'
Check ((Get-UserPath) -eq $pathBefore) 'the user PATH is exactly what it was before'

# ---------------------------------------------------------------- tidy up

if (Test-Path $marker) { Remove-Item -Force $marker }
if (-not $dataExisted -and (Test-Path $dataFolder) -and -not (Get-ChildItem -Force $dataFolder)) { Remove-Item -Force $dataFolder }

if ($script:problems.Count -gt 0) {
    Write-Host ''
    Write-Host "$($script:problems.Count) problem(s):"
    foreach ($problem in $script:problems) { Write-Host "  - $problem" }
    exit 1
}

Write-Host ''
Write-Host 'The installer installs, the installed app runs, and the uninstaller removes it cleanly.'
exit 0
