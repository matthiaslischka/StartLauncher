<#
.SYNOPSIS
  Optional Authenticode signing (spec §11: "Sign the code when feasible").

.DESCRIPTION
  Only called by release.yml when the SIGNING_CERT_BASE64 secret is set. Reads:
    SIGNING_CERT_BASE64    base64 of a .pfx code-signing certificate
    SIGNING_CERT_PASSWORD  its password
  The decoded .pfx lives in RUNNER_TEMP and is deleted afterwards.
#>
param(
    [Parameter(Mandatory = $true)][string[]]$Files,
    [string]$TimestampUrl = 'http://timestamp.digicert.com'
)

$ErrorActionPreference = 'Stop'
if (-not $env:SIGNING_CERT_BASE64) { Write-Host 'No signing certificate configured; skipping.'; return }

# Latest x64 signtool.exe from the Windows SDK on the runner.
$signtool = Get-ChildItem "${env:ProgramFiles(x86)}\Windows Kits\10\bin" -Recurse -Filter 'signtool.exe' -ErrorAction SilentlyContinue |
    Where-Object { $_.FullName -match '\\x64\\' } |
    Sort-Object FullName -Descending |
    Select-Object -First 1
if (-not $signtool) { throw 'signtool.exe not found (Windows SDK missing on runner).' }

$tempDir = if ($env:RUNNER_TEMP) { $env:RUNNER_TEMP } else { [System.IO.Path]::GetTempPath() }
$pfx = Join-Path $tempDir 'signing-cert.pfx'
try {
    [System.IO.File]::WriteAllBytes($pfx, [Convert]::FromBase64String($env:SIGNING_CERT_BASE64))
    foreach ($file in $Files) {
        $resolved = (Resolve-Path $file).Path
        foreach ($f in $resolved) {
            & $signtool.FullName sign /f $pfx /p $env:SIGNING_CERT_PASSWORD /fd sha256 /tr $TimestampUrl /td sha256 /d 'STARTLAUNCHER' $f
            if ($LASTEXITCODE -ne 0) { throw "signtool failed for $f" }
        }
    }
}
finally {
    if (Test-Path $pfx) { Remove-Item $pfx -Force }
}
