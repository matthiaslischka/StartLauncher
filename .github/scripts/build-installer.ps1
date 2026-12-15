<#
.SYNOPSIS
  Compiles installer/startlauncher.iss with Inno Setup (spec §11).

.DESCRIPTION
  Uses the Inno Setup 6 that is preinstalled on GitHub's Windows runners when it is new
  enough (6.3+ is required for "x64compatible"); otherwise installs/upgrades it with
  Chocolatey. Writes the setup exe to -OutputDir.

.EXAMPLE
  ./.github/scripts/build-installer.ps1 -Version 1.2.3
#>
param(
    [Parameter(Mandatory = $true)][string]$Version,
    [string]$PublishDir = 'artifacts/publish',
    [string]$OutputDir = 'artifacts/installer'
)

$ErrorActionPreference = 'Stop'
# The app lives in app/ (the website in website/); paths below are relative to it.
$appRoot = (Resolve-Path (Join-Path $PSScriptRoot '../../app')).Path
Push-Location $appRoot
try {
    $minimumInno = [version]'6.3.0'

    function Find-Iscc {
        $candidates = @(
            (Join-Path ${env:ProgramFiles(x86)} 'Inno Setup 6\ISCC.exe'),
            (Join-Path $env:ProgramFiles 'Inno Setup 6\ISCC.exe'),
            (Join-Path $env:LOCALAPPDATA 'Programs\Inno Setup 6\ISCC.exe')
        )
        foreach ($c in $candidates) { if ($c -and (Test-Path $c)) { return $c } }
        $cmd = Get-Command 'iscc.exe' -ErrorAction SilentlyContinue
        if ($cmd) { return $cmd.Source }
        return $null
    }

    function Get-IsccVersion([string]$path) {
        $raw = (Get-Item $path).VersionInfo.ProductVersion
        if ($raw -match '^\d+(\.\d+){1,3}') { return [version]$Matches[0] }
        return [version]'0.0'
    }

    $iscc = Find-Iscc
    if ($iscc) {
        $found = Get-IsccVersion $iscc
        Write-Host "Found Inno Setup $found at $iscc"
        if ($found -lt $minimumInno) { $iscc = $null }
    }
    if (-not $iscc) {
        Write-Host "Installing/upgrading Inno Setup via Chocolatey..."
        choco upgrade innosetup -y --no-progress
        if ($LASTEXITCODE -ne 0) { throw "choco failed with exit code $LASTEXITCODE" }
        $iscc = Find-Iscc
        if (-not $iscc) { throw 'ISCC.exe not found after installing Inno Setup.' }
        Write-Host "Using Inno Setup $(Get-IsccVersion $iscc) at $iscc"
    }

    # Four-part numeric version for the setup exe's version resource:
    # "1.2.3-beta.1" -> "1.2.3.0".
    $core = ($Version -split '[-+]')[0]
    $parts = @($core.Split('.') | Where-Object { $_ -ne '' })
    while ($parts.Count -lt 4) { $parts += '0' }
    $numeric = ($parts[0..3] -join '.')

    $publishAbs = (Resolve-Path $PublishDir).Path
    if (-not (Test-Path (Join-Path $publishAbs 'STARTLAUNCHER.exe'))) {
        throw "STARTLAUNCHER.exe not found in $publishAbs"
    }
    New-Item -ItemType Directory -Force -Path $OutputDir | Out-Null
    $outputAbs = (Resolve-Path $OutputDir).Path

    & $iscc "/DAppVersion=$Version" "/DAppVersionNumeric=$numeric" "/DSourceDir=$publishAbs" "/DOutputDir=$outputAbs" (Join-Path $appRoot 'installer\startlauncher.iss')
    if ($LASTEXITCODE -ne 0) { throw "ISCC failed with exit code $LASTEXITCODE" }

    Get-ChildItem $outputAbs -Filter '*.exe' | ForEach-Object { Write-Host "Built $($_.FullName)" }
}
finally {
    Pop-Location
}
