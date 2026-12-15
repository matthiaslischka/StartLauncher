<#
.SYNOPSIS
  Writes SHA256SUMS.txt (sha256sum format: "<lowercase hash>  <file name>") for every
  setup exe in -Directory (spec §4 / §11: SHA-256 checksums are a release artifact).

  Verify on Windows:  (Get-FileHash .\STARTLAUNCHER-1.2.3-setup.exe).Hash
  Verify on Linux:    sha256sum -c SHA256SUMS.txt
#>
param(
    [string]$Directory = 'artifacts/installer'
)

$ErrorActionPreference = 'Stop'
$dir = (Resolve-Path $Directory).Path
$files = @(Get-ChildItem $dir -File -Filter '*.exe' | Sort-Object Name)
if ($files.Count -eq 0) { throw "No .exe files found in $dir" }

$lines = foreach ($f in $files) {
    $hash = (Get-FileHash -Algorithm SHA256 -LiteralPath $f.FullName).Hash.ToLowerInvariant()
    "$hash  $($f.Name)"
}
$out = Join-Path $dir 'SHA256SUMS.txt'
# UTF-8 without BOM, LF line endings, so `sha256sum -c` works everywhere.
[System.IO.File]::WriteAllText($out, (($lines -join "`n") + "`n"), (New-Object System.Text.UTF8Encoding($false)))
Get-Content $out | Write-Host
