# Pilot BCF Exchange 1.3.0: build and package on Windows. Never changes Pilot installation.
[CmdletBinding()]
param()
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $MyInvocation.MyCommand.Path
& (Join-Path $root 'build.ps1') -Configuration Release -Platform x64
if ($LASTEXITCODE -ne 0) { throw "Build failed with exit code $LASTEXITCODE" }
$dll = Join-Path $root 'bin\x64\Release\PilotBcfExchange.ext2.dll'
if (-not (Test-Path $dll)) { throw "Missing built DLL: $dll" }
# Regression guard: do not package UI without the three essential management commands.
$xaml = [IO.File]::ReadAllText((Join-Path $root 'UI\ExportWindow.xaml'))
foreach ($handler in @('OnDeleteSelected', 'OnCleanupInvalidImports', 'OnDiagnostics', 'OnExport', 'OnImport')) {
    if (-not $xaml.Contains(('Click="' + $handler + '"'))) {
        throw "Release UI regression: missing $handler in ExportWindow.xaml"
    }
}
$dist = Join-Path $root 'dist'
$stage = Join-Path $dist 'PilotBcfExchange_1.3.0_Win64'
if (Test-Path $stage) { Remove-Item -LiteralPath $stage -Recurse -Force }
New-Item -ItemType Directory -Path $stage -Force | Out-Null
Copy-Item -LiteralPath $dll -Destination (Join-Path $stage 'PilotBcfExchange.ext2.dll') -Force
$installText = @'
Pilot BCF Exchange 1.3.0
Pilot-BIM 26.19 / Windows x64 / .NET Framework 4.7.2.

BCF XML 2.1 tested. BCF XML 3.0 EXPERIMENTAL (no full cross-client test).
Backup your working plugin DLL. Close Pilot-BIM, replace only
PilotBcfExchange.ext2.dll in the location where the previous plugin ran.
Do not copy/overwrite SDK DLLs in the Pilot-BIM installation.
After restarting Pilot-BIM perform the release smoke tests.
Rollback: close Pilot-BIM and restore the backed-up plugin DLL.
If the database itself was damaged, restore database AND archives from backup.
'@
[IO.File]::WriteAllText((Join-Path $stage 'INSTALL.txt'), $installText, [System.Text.UTF8Encoding]::new($false))
$releaseNotesPath = Join-Path $root 'docs\RELEASE_NOTES_1.3.0_RU.md'
Copy-Item -LiteralPath $releaseNotesPath -Destination (Join-Path $stage 'RELEASE_NOTES.md') -Force
$sha256 = (Get-FileHash -LiteralPath $dll -Algorithm SHA256).Hash
[IO.File]::WriteAllText((Join-Path $stage 'SHA256.txt'), "PilotBcfExchange.ext2.dll  SHA256: $sha256`r`n", [System.Text.UTF8Encoding]::new($false))
$zip = Join-Path $dist 'PilotBcfExchange_1.3.0_Win64.zip'
if (Test-Path $zip) { Remove-Item $zip -Force }
Compress-Archive -Path (Join-Path $stage '*') -DestinationPath $zip -CompressionLevel Optimal
Write-Host "Release ZIP: $zip" -ForegroundColor Green
Write-Host 'BCF XML 3.0 remains experimental; complete QA before publishing.' -ForegroundColor Yellow
