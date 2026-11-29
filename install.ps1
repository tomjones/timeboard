<#
.SYNOPSIS
    Installs or removes the Timeboard screensaver for the current user.

.DESCRIPTION
    Install (default): copies Timeboard.scr to %LOCALAPPDATA%\Programs\Timeboard, makes it the active
    screensaver and opens Screen Saver Settings so you can adjust the timeout or press Settings... to
    configure it. No administrator rights are needed.

    -Uninstall: deletes the installed files, then, if Timeboard was the active screensaver, switches
    the screensaver to (None). Settings are kept unless -Purge is also given.

    Both stop a running Timeboard first (for example the preview in Screen Saver Settings), which
    would otherwise keep the installed file locked.

.PARAMETER Uninstall
    Remove Timeboard instead of installing it.

.PARAMETER Purge
    With -Uninstall: also delete your Timeboard settings (%APPDATA%\Timeboard) and log
    (%LOCALAPPDATA%\Timeboard).

.PARAMETER Source
    The Timeboard.scr to install. Defaults to the one next to this script (as in a release download), then
    to dist\Timeboard.scr (as built from source).

.EXAMPLE
    powershell -ExecutionPolicy Bypass -File .\install.ps1

.EXAMPLE
    powershell -ExecutionPolicy Bypass -File .\install.ps1 -Uninstall -Purge
#>
[CmdletBinding()]
param(
    [switch]$Uninstall,
    [switch]$Purge,
    [string]$Source
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

$InstallDir  = Join-Path $env:LOCALAPPDATA 'Programs\Timeboard'
$InstallPath = Join-Path $InstallDir 'Timeboard.scr'
$SettingsDir = Join-Path $env:APPDATA 'Timeboard'
$LogDir      = Join-Path $env:LOCALAPPDATA 'Timeboard'
$DesktopKey  = 'HKCU:\Control Panel\Desktop'
$ActiveValue = 'SCRNSAVE.EXE'

$CloseSettingsHint = 'Close Screen Saver Settings (and any running Timeboard) and run this again.'

function Get-OurPaths {
    # Screen Saver Settings stores and launches the 8.3 short form of the path (C:\Users\...\TIMEBO~1.SCR), so
    # the installed file goes by both names. The short name can only be looked up while the file exists.
    $paths = @($InstallPath)
    if (Test-Path -LiteralPath $InstallPath) {
        $paths += (New-Object -ComObject Scripting.FileSystemObject).GetFile($InstallPath).ShortPath
    }
    return $paths
}

function Stop-RunningTimeboard {
    # A running preview or screensaver keeps the installed file locked. Best effort: if WMI is unavailable,
    # a locked file will surface as a clear copy/delete error instead. Matched on the full path in either form
    # (a copy started through the short path reports Name = TIMEBO~1.SCR); -contains ignores case.
    $ourPaths = Get-OurPaths
    $processes = @(Get-CimInstance -ClassName Win32_Process -ErrorAction SilentlyContinue |
        Where-Object { $_.ExecutablePath -and ($ourPaths -contains $_.ExecutablePath) })
    foreach ($process in $processes) {
        Write-Host "  Stopping running Timeboard (pid $($process.ProcessId))"
        Stop-Process -Id $process.ProcessId -Force -ErrorAction SilentlyContinue
    }
    if ($processes.Count -gt 0) {
        Wait-Process -Id ($processes | ForEach-Object { $_.ProcessId }) -Timeout 5 -ErrorAction SilentlyContinue
        # The file stays locked for a moment (typically under 100 ms) after the process has exited.
        Start-Sleep -Milliseconds 500
    }
}

function Get-ActiveScreenSaver {
    $key = Get-Item -LiteralPath $DesktopKey
    return [string]$key.GetValue($ActiveValue, '')
}

function Test-IsTimeboardActive {
    $active = (Get-ActiveScreenSaver).Trim().Trim('"')
    if (-not $active) {
        return $false
    }
    $active = [Environment]::ExpandEnvironmentVariables($active)
    return (Get-OurPaths) -contains $active
}

function Install-Timeboard {
    $sourcePath = $Source
    if (-not $sourcePath) {
        # A release download has the file next to this script; a source checkout builds it into dist\.
        $sourcePath = Join-Path $PSScriptRoot 'Timeboard.scr'
        if (-not (Test-Path -LiteralPath $sourcePath -PathType Leaf)) {
            $sourcePath = Join-Path $PSScriptRoot 'dist\Timeboard.scr'
        }
    }
    if (-not (Test-Path -LiteralPath $sourcePath -PathType Leaf)) {
        throw "Timeboard.scr not found at '$sourcePath'. Download a release, build from source, or pass -Source <path>."
    }
    $sourcePath = (Resolve-Path -LiteralPath $sourcePath).ProviderPath

    Write-Host 'Installing Timeboard screensaver'
    Write-Host "  From: $sourcePath"
    Write-Host "  To:   $InstallPath"

    Stop-RunningTimeboard
    New-Item -ItemType Directory -Path $InstallDir -Force | Out-Null
    try {
        Copy-Item -LiteralPath $sourcePath -Destination $InstallPath -Force
    }
    catch {
        throw "Could not copy Timeboard.scr to $InstallPath ($($_.Exception.Message)). $CloseSettingsHint"
    }
    Unblock-File -LiteralPath $InstallPath

    # The same command Explorer runs for right-click > Install on a .scr: it makes the screensaver active and
    # opens Screen Saver Settings with it selected. The path is passed unquoted, exactly as Explorer does.
    Write-Host '  Opening Screen Saver Settings...'
    Start-Process -FilePath (Join-Path $env:SystemRoot 'System32\rundll32.exe') `
        -ArgumentList "desk.cpl,InstallScreenSaver $InstallPath"

    Write-Host ''
    Write-Host 'Done. Timeboard is now your screensaver. Use the Settings... button to choose cities, fonts'
    Write-Host 'and the theme; use Preview to try it full screen.'
}

function Uninstall-Timeboard {
    Write-Host 'Removing Timeboard screensaver'

    Stop-RunningTimeboard

    # Decide before deleting (the short path needs the file), but only switch the screensaver off once the files
    # are really gone, so a failed delete leaves a working install rather than a half-removed one.
    $wasActive = Test-IsTimeboardActive
    if (Test-Path -LiteralPath $InstallDir) {
        try {
            Remove-Item -LiteralPath $InstallDir -Recurse -Force
        }
        catch {
            throw "Could not delete $InstallDir ($($_.Exception.Message)). $CloseSettingsHint"
        }
        Write-Host "  Deleted $InstallDir"
    }
    else {
        Write-Host "  Nothing installed at $InstallDir"
    }

    if ($wasActive) {
        Remove-ItemProperty -LiteralPath $DesktopKey -Name $ActiveValue
        Write-Host '  Screensaver set to (None)'
    }
    else {
        Write-Host '  Timeboard is not the active screensaver; screensaver setting left unchanged'
    }

    if ($Purge) {
        foreach ($dir in @($SettingsDir, $LogDir)) {
            if (Test-Path -LiteralPath $dir) {
                Remove-Item -LiteralPath $dir -Recurse -Force
                Write-Host "  Deleted $dir"
            }
        }
    }
    else {
        Write-Host "  Settings kept in $SettingsDir (use -Purge to delete them)"
    }

    Write-Host ''
    Write-Host 'Done.'
}

if ($Purge -and -not $Uninstall) {
    throw '-Purge only applies when uninstalling: use -Uninstall -Purge.'
}

if ($Uninstall) {
    Uninstall-Timeboard
}
else {
    Install-Timeboard
}
