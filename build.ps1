[CmdletBinding()]
param(
    [ValidateSet('Debug', 'Release')]
    [string]$Configuration = 'Release',

    [ValidateSet('x64')]
    [string]$Platform = 'x64',

    [switch]$Install,

    [string]$InstallPath = "$env:LOCALAPPDATA\ASCON\Pilot-BIM\Development\PilotBcfExchange"
)

$ErrorActionPreference = 'Stop'
$projectRoot = Split-Path -Parent $MyInvocation.MyCommand.Path
$solutionPath = Join-Path $projectRoot 'PilotBcfExchange.sln'

function Find-MSBuild {
    $commands = @('msbuild.exe', 'msbuild')
    foreach ($command in $commands) {
        $resolved = Get-Command $command -ErrorAction SilentlyContinue
        if ($resolved) {
            return $resolved.Source
        }
    }

    $vswhere = Join-Path ${env:ProgramFiles(x86)} 'Microsoft Visual Studio\Installer\vswhere.exe'
    if (Test-Path $vswhere) {
        $path = & $vswhere -latest -products * -requires Microsoft.Component.MSBuild -find 'MSBuild\**\Bin\MSBuild.exe' | Select-Object -First 1
        if ($path) {
            return $path
        }
    }

    throw 'MSBuild was not found. Install Visual Studio 2019/2022 with the .NET desktop development workload.'
}

if (-not (Test-Path $solutionPath)) {
    throw "Solution file was not found: $solutionPath"
}

$msbuild = Find-MSBuild
Write-Host "MSBuild: $msbuild"
Write-Host "Build: $Configuration | $Platform"

& $msbuild $solutionPath `
    /t:Rebuild `
    /m `
    /p:Configuration=$Configuration `
    /p:Platform=$Platform `
    /verbosity:minimal

if ($LASTEXITCODE -ne 0) {
    throw "Build failed with exit code $LASTEXITCODE."
}

$outputDirectory = Join-Path $projectRoot "bin\$Platform\$Configuration"
$pluginPath = Join-Path $outputDirectory 'PilotBcfExchange.ext2.dll'
if (-not (Test-Path $pluginPath)) {
    throw "Build completed, but the plugin file was not found: $pluginPath"
}

Write-Host "Built: $pluginPath" -ForegroundColor Green

if ($Install) {
    New-Item -ItemType Directory -Path $InstallPath -Force | Out-Null
    Copy-Item $pluginPath -Destination $InstallPath -Force

    $pdbPath = [IO.Path]::ChangeExtension($pluginPath, '.pdb')
    if (Test-Path $pdbPath) {
        Copy-Item $pdbPath -Destination $InstallPath -Force
    }

    Write-Host "Installed to: $InstallPath" -ForegroundColor Green
    Write-Host 'Restart Pilot-BIM.'
}
