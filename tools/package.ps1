<#
.SYNOPSIS
    Builds the release download: Timeboard-<version>.zip.

.DESCRIPTION
    Puts Timeboard.scr, the install and uninstall scripts, the license and the font licenses in one zip.
    Run it after building: dotnet build src\Timeboard\Timeboard.csproj -c Release

.PARAMETER Scr
    The built Timeboard.scr. Defaults to the Release build output.

.PARAMETER OutDir
    Where to write the zip. Defaults to dist.
#>
[CmdletBinding()]
param(
    [string]$Scr,
    [string]$OutDir
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

$root = Split-Path -Parent $PSScriptRoot
if (-not $Scr) { $Scr = Join-Path $root 'src\Timeboard\bin\Release\net48\Timeboard.scr' }
if (-not $OutDir) { $OutDir = Join-Path $root 'dist' }
if (-not (Test-Path -LiteralPath $Scr -PathType Leaf)) {
    throw "Timeboard.scr not found at '$Scr'. Build it first, or pass -Scr <path>."
}

# The version the build stamped into the file, as major.minor.patch.
$version = [Version](Get-Item -LiteralPath $Scr).VersionInfo.FileVersion
$name = 'Timeboard-{0}.{1}.{2}' -f $version.Major, $version.Minor, $version.Build

$stage = Join-Path ([IO.Path]::GetTempPath()) ("timeboard-package-" + [Guid]::NewGuid().ToString('N'))
$licenses = Join-Path $stage 'licenses'
New-Item -ItemType Directory -Path $licenses -Force | Out-Null
try {
    Copy-Item -LiteralPath $Scr -Destination (Join-Path $stage 'Timeboard.scr')
    foreach ($file in 'Install.cmd', 'Uninstall.cmd', 'install.ps1', 'THIRD-PARTY-NOTICES.md') {
        Copy-Item -LiteralPath (Join-Path $root $file) -Destination $stage
    }
    Copy-Item -LiteralPath (Join-Path $root 'LICENSE') -Destination (Join-Path $stage 'LICENSE.txt')
    Copy-Item -Path (Join-Path $root 'src\Timeboard\Assets\Fonts\licenses\*.txt') -Destination $licenses

    New-Item -ItemType Directory -Path $OutDir -Force | Out-Null
    $zip = Join-Path $OutDir "$name.zip"
    if (Test-Path -LiteralPath $zip) { Remove-Item -LiteralPath $zip }
    Compress-Archive -Path (Join-Path $stage '*') -DestinationPath $zip
    Write-Host "Wrote $zip"
}
finally {
    Remove-Item -LiteralPath $stage -Recurse -Force
}
