# Backward-compatible wrapper delegating to scripts\publish.ps1
param(
    [string]$Configuration = 'Release',
    [string]$Runtime = 'win-x64',
    [switch]$BuildOnly,
    [switch]$SkipTests,
    [switch]$NoPause
)

$ErrorActionPreference = 'Stop'
$publishScript = Join-Path $PSScriptRoot 'scripts\publish.ps1'
& $publishScript -Configuration $Configuration -Runtime $Runtime -BuildOnly:$BuildOnly -SkipTests:$SkipTests -NoPause:$NoPause
exit $LASTEXITCODE
