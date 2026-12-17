<#
.SYNOPSIS
    Starts the desktop app for real and checks that it comes up and that every page opens.

.DESCRIPTION
    Two runs, each with its own empty data folder (WRMM_HOME), so nothing on the machine is touched:

      1. No game known: the first-run page must appear.
      2. A stand-in game folder selected beforehand with wrmm: the main window must appear, and
         every page in the navigation must open.

    A run fails when the process exits, no window appears, the app writes crash.log (it does so
    for every unhandled error), or a page cannot be opened. A screenshot is saved after each step.

    Written for Windows PowerShell 5.1 and later; keep this file ASCII.

.EXAMPLE
    eng/smoke-app.ps1 -AppDir artifacts/WrsrModManager-win-x64 -Wrmm artifacts/wrmm-win-x64/wrmm.exe -Output artifacts/smoke
#>
param(
    [Parameter(Mandatory = $true)][string]$AppDir,
    [Parameter(Mandatory = $true)][string]$Wrmm,
    [Parameter(Mandatory = $true)][string]$Output,
    [int]$StartupSeconds = 60,
    [int]$SettleSeconds = 4
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version 2

$exe = Join-Path (Resolve-Path $AppDir) 'WrsrModManager.exe'
$wrmmExe = (Resolve-Path $Wrmm).Path
if (-not (Test-Path $exe)) { throw "The app was not found at $exe." }
New-Item -ItemType Directory -Force -Path $Output | Out-Null
$Output = (Resolve-Path $Output).Path

Add-Type -AssemblyName UIAutomationClient
Add-Type -AssemblyName UIAutomationTypes
Add-Type -AssemblyName System.Drawing
Add-Type -AssemblyName System.Windows.Forms
Add-Type -Namespace Smoke -Name Native -MemberDefinition @'
[DllImport("user32.dll")] public static extern bool MoveWindow(System.IntPtr window, int x, int y, int width, int height, bool repaint);
[DllImport("user32.dll")] public static extern bool SetForegroundWindow(System.IntPtr window);
'@

# The app's own pages are compiled into a .pri file next to the exe; list them, because a build
# that leaves it out starts and dies without a word.
Write-Host ("Resource files next to the app: " + ((Get-ChildItem -Path (Split-Path $exe) -Filter *.pri | ForEach-Object { $_.Name }) -join ', '))

$script:failures = New-Object System.Collections.Generic.List[string]
$script:started = Get-Date

function Write-Step([string]$text) { Write-Host "== $text" }

function Fail([string]$text) {
    Write-Host "FAILED: $text"
    $script:failures.Add($text)
}

function New-ScratchFolder([string]$name) {
    $path = Join-Path ([IO.Path]::GetTempPath()) ("wrmm-smoke-" + $name + "-" + [Guid]::NewGuid().ToString('N').Substring(0, 8))
    New-Item -ItemType Directory -Force -Path $path | Out-Null
    return $path
}

function Save-Screenshot([string]$name) {
    # A picture helps a person judge the result; it never decides it.
    try {
        $bounds = [System.Windows.Forms.SystemInformation]::VirtualScreen
        $bitmap = New-Object System.Drawing.Bitmap $bounds.Width, $bounds.Height
        $graphics = [System.Drawing.Graphics]::FromImage($bitmap)
        $graphics.CopyFromScreen($bounds.Location, [System.Drawing.Point]::Empty, $bounds.Size)
        $bitmap.Save((Join-Path $Output ($name + '.png')), [System.Drawing.Imaging.ImageFormat]::Png)
        $graphics.Dispose()
        $bitmap.Dispose()
    }
    catch {
        Write-Host "  (no screenshot for '$name': $($_.Exception.Message))"
    }
}

function Start-App([string]$dataFolder) {
    $env:WRMM_HOME = $dataFolder
    $script:started = Get-Date
    $process = Start-Process -FilePath $exe -WorkingDirectory (Split-Path $exe) -PassThru
    $deadline = (Get-Date).AddSeconds($StartupSeconds)
    while ((Get-Date) -lt $deadline) {
        if ($process.HasExited) { return $process }
        $process.Refresh()
        if ($process.MainWindowHandle -ne [IntPtr]::Zero) {
            $screen = [System.Windows.Forms.SystemInformation]::WorkingArea
            [void][Smoke.Native]::MoveWindow($process.MainWindowHandle, $screen.X, $screen.Y, $screen.Width, $screen.Height, $true)
            [void][Smoke.Native]::SetForegroundWindow($process.MainWindowHandle)
            # Park the pointer in a corner so that no tooltip covers the screenshots.
            [System.Windows.Forms.Cursor]::Position = New-Object System.Drawing.Point (($screen.Right - 2), ($screen.Bottom - 2))
            return $process
        }
        Start-Sleep -Milliseconds 500
    }
    return $process
}

function Show-CrashLog([string]$dataFolder) {
    $crashLog = Join-Path $dataFolder 'crash.log'
    if (-not (Test-Path $crashLog)) { return $false }
    Write-Host '----- crash.log -----'
    Get-Content $crashLog | Write-Host
    Write-Host '---------------------'
    return $true
}

function Show-EventLog([datetime]$since) {
    # What Windows and .NET recorded about a process that died.
    try {
        $events = Get-WinEvent -FilterHashtable @{ LogName = 'Application'; StartTime = $since } -ErrorAction Stop |
            Where-Object { $_.ProviderName -in @('.NET Runtime', 'Application Error', 'Windows Error Reporting') -and $_.Message -match 'WrsrModManager' } |
            Select-Object -First 4
        foreach ($entry in $events) {
            Write-Host "----- event log: $($entry.ProviderName) $($entry.Id) -----"
            $message = $entry.Message
            if ($message.Length -gt 6000) { $message = $message.Substring(0, 6000) + ' ...' }
            Write-Host $message
        }
    }
    catch {
        Write-Host "  (no event log entries: $($_.Exception.Message))"
    }
}

function Test-Alive($process, [string]$dataFolder, [string]$step) {
    $process.Refresh()
    if ($process.HasExited) {
        Fail ("$step`: the app exited with code {0} (0x{0:X8})." -f $process.ExitCode)
        [void](Show-CrashLog $dataFolder)
        Show-EventLog $script:started
        return $false
    }
    if (Show-CrashLog $dataFolder) {
        Fail "$step`: the app reported an unexpected error (crash.log)."
        return $false
    }
    if ($process.MainWindowHandle -eq [IntPtr]::Zero) {
        Fail "$step`: no window appeared within $StartupSeconds seconds."
        return $false
    }
    return $true
}

function Stop-App($process) {
    if ($null -eq $process -or $process.HasExited) { return }
    [void]$process.CloseMainWindow()
    if (-not $process.WaitForExit(10000)) {
        Write-Host '  (the app did not close by itself; stopping it)'
        Stop-Process -Id $process.Id -Force
    }
}

function Get-Window($process) {
    return [System.Windows.Automation.AutomationElement]::FromHandle($process.MainWindowHandle)
}

function Find-Element($window, $controlType, [string]$name) {
    $byType = New-Object System.Windows.Automation.PropertyCondition ([System.Windows.Automation.AutomationElement]::ControlTypeProperty), $controlType
    $all = $window.FindAll([System.Windows.Automation.TreeScope]::Descendants, $byType)
    foreach ($element in $all) {
        $current = $element.Current.Name
        if ($current -and $current.StartsWith($name)) { return $element }
    }
    return $null
}

function Get-Names($window, $controlType) {
    $byType = New-Object System.Windows.Automation.PropertyCondition ([System.Windows.Automation.AutomationElement]::ControlTypeProperty), $controlType
    $names = @()
    foreach ($element in $window.FindAll([System.Windows.Automation.TreeScope]::Descendants, $byType)) { $names += $element.Current.Name }
    return ($names | Where-Object { $_ } | Select-Object -Unique) -join ' | '
}

function Wait-Element($window, $controlType, [string]$name, [int]$seconds) {
    $deadline = (Get-Date).AddSeconds($seconds)
    while ((Get-Date) -lt $deadline) {
        $found = Find-Element $window $controlType $name
        if ($null -ne $found) { return $found }
        Start-Sleep -Milliseconds 500
    }
    return $null
}

$text = [System.Windows.Automation.ControlType]::Text
$button = [System.Windows.Automation.ControlType]::Button
$listItem = [System.Windows.Automation.ControlType]::ListItem

# ---------------------------------------------------------------- 1. first run

Write-Step 'First run (no game known)'
$data1 = New-ScratchFolder 'first'
$app = Start-App $data1
try {
    Start-Sleep -Seconds $SettleSeconds
    if (Test-Alive $app $data1 'First run') {
        $window = Get-Window $app
        if ($null -eq (Wait-Element $window $button 'Choose a folder' 20)) {
            Fail "First run: the 'Choose a folder' button of the first-run page was not found. Buttons seen: $(Get-Names $window $button)"
        }
        else {
            Write-Host '  first-run page is up'
        }
        Save-Screenshot '1-first-run'
        [void](Test-Alive $app $data1 'First run')
    }
}
finally {
    Stop-App $app
}

# ---------------------------------------------------------------- 2. with a game

Write-Step 'With a game selected'
$data2 = New-ScratchFolder 'game'
$game = New-ScratchFolder 'install'
New-Item -ItemType Directory -Force -Path (Join-Path $game 'media_soviet\workshop_wip') | Out-Null
New-Item -ItemType Directory -Force -Path (Join-Path $game 'media_soviet\save') | Out-Null
Set-Content -Path (Join-Path $game 'SOVIET64.exe') -Value 'stand-in for the game, used by eng/smoke-app.ps1'

$env:WRMM_HOME = $data2
& $wrmmExe game use $game --platform standalone --no-color
if ($LASTEXITCODE -ne 0) { throw "wrmm could not select the stand-in game folder (exit code $LASTEXITCODE)." }

$app = Start-App $data2
try {
    Start-Sleep -Seconds $SettleSeconds
    if (Test-Alive $app $data2 'Start with a game') {
        $window = Get-Window $app
        Save-Screenshot '2-start'

        # Each page with the start of a text that only that page shows. The page's name alone would
        # prove nothing: it is also the label of its navigation item.
        $pages = @(
            @('Library', 'Filters'),
            @('Browse Workshop', 'Search the Steam Workshop'),
            @('Downloads', 'Mods are downloaded one after another'),
            @('Profiles', 'A profile remembers'),
            @('Saves', 'Each saved game records'),
            @('Health', 'Checks for mods installed twice'),
            @('Help', 'How the manager works'),
            @('Settings', 'Steam Workshop access')
        )
        $index = 2
        foreach ($entry in $pages) {
            $page = $entry[0]
            $marker = $entry[1]
            $index++
            $item = Wait-Element $window $listItem $page 20
            if ($null -eq $item) {
                Fail "Page '$page': its navigation item was not found. Items seen: $(Get-Names $window $listItem)"
                continue
            }

            $item.GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Select()
            Start-Sleep -Seconds $SettleSeconds
            if (-not (Test-Alive $app $data2 "Page '$page'")) { break }

            if ($null -eq (Wait-Element $window $text $marker 10)) {
                Fail "Page '$page': its text '$marker...' did not appear after selecting it."
            }
            else {
                Write-Host "  page '$page' opened"
            }
            Save-Screenshot ("{0}-{1}" -f $index, ($page.ToLowerInvariant() -replace ' ', '-'))
        }
    }
}
finally {
    Stop-App $app
}

# ---------------------------------------------------------------- result

Remove-Item -Recurse -Force $data1, $data2, $game -ErrorAction SilentlyContinue
Remove-Item Env:WRMM_HOME -ErrorAction SilentlyContinue

if ($script:failures.Count -gt 0) {
    Write-Host ''
    Write-Host "$($script:failures.Count) problem(s):"
    foreach ($failure in $script:failures) { Write-Host "  - $failure" }
    exit 1
}

Write-Host ''
Write-Host 'The app started, showed the first-run page, and opened every page.'
exit 0
