[CmdletBinding()]
param(
    [ValidateSet('Debug','Release')][string]$Configuration = 'Release',
    [string]$OutputDirectory = 'dist'
)
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$bin = Join-Path $root ("bin\x64\{0}" -f $Configuration)
$dll = Join-Path $bin 'PilotBcfExchange.ext2.dll'
if (-not (Test-Path $dll)) { throw "Plugin not found: $dll. Build on Windows first." }
$dist = Join-Path $root $OutputDirectory
New-Item -ItemType Directory -Path $dist -Force | Out-Null
$stage = Join-Path $dist 'PilotBcfExchange_1.2.9.6_FIX3_UI_TEST'
if (Test-Path $stage) { Remove-Item $stage -Recurse -Force }
New-Item -ItemType Directory -Path $stage | Out-Null
Copy-Item $dll -Destination $stage
@'
Pilot BCF Exchange 1.2.9.6 FIX3 UI — TEST
Pilot-BIM Desktop 26.11 user-tested; Pilot-BIM 26.19 not verified.
Back up server databases and file archives before installing or importing.
Copy PilotBcfExchange.ext2.dll to your configured Pilot-BIM client extension folder and restart Pilot-BIM.
Do not include/repackage vendor Pilot SDK DLLs.
Read docs/INSTALL_RU.md and docs/USER_GUIDE_RU.md in the source repository.
'@ | Set-Content -Path (Join-Path $stage 'INSTALL_README.txt') -Encoding UTF8
$zip = Join-Path $dist 'PilotBcfExchange_1.2.9.6_FIX3_UI_TEST_bin.zip'
if (Test-Path $zip) { Remove-Item $zip -Force }
Compress-Archive -Path (Join-Path $stage '*') -DestinationPath $zip
Write-Host "Release artifact created: $zip" -ForegroundColor Green
