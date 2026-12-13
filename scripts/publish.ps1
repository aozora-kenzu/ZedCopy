<#
.SYNOPSIS
    Builds, tests, and publishes ZedCopy as a portable single-file self-contained win-x64 executable
    along with its portable ZIP archive and SHA-256 checksum files.
#>
param(
    [string]$Configuration = 'Release',
    [string]$Runtime = 'win-x64',
    [switch]$BuildOnly,
    [switch]$SkipTests,
    [switch]$NoPause
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

$rootDir = (Resolve-Path (Join-Path $PSScriptRoot '..')).Path
$slnPath = Join-Path $rootDir 'ZedCopy.slnx'
$appProj = Join-Path $rootDir 'ZedCopy.csproj'
$distDir = Join-Path $rootDir "dist\$Runtime"

if (-not (Test-Path $appProj)) {
    throw "Project file not found: $appProj"
}

[xml]$csprojXml = Get-Content -Path $appProj
$version = ($csprojXml.Project.PropertyGroup.Version | Where-Object { $_ -and $_.Trim().Length -gt 0 } | Select-Object -First 1).Trim()
if ([string]::IsNullOrWhiteSpace($version)) {
    $version = '1.0.0'
}

$exePath = Join-Path $distDir 'ZedCopy.exe'
$zipName = "ZedCopy-v$version-$Runtime-portable.zip"
$zipPath = Join-Path $distDir $zipName

function Write-Sha256File {
    param(
        [Parameter(Mandatory = $true)][string]$FilePath
    )
    $hash = (Get-FileHash -Path $FilePath -Algorithm SHA256).Hash.ToLowerInvariant()
    $fileName = Split-Path -Leaf $FilePath
    $shaPath = "$FilePath.sha256"
    [System.IO.File]::WriteAllText($shaPath, "$hash  $fileName`r`n", [System.Text.Encoding]::ASCII)
    return $shaPath
}

Write-Host '============================================================' -ForegroundColor Cyan
Write-Host " ZedCopy Portable v$version ($Runtime / $Configuration)" -ForegroundColor Cyan
Write-Host '============================================================' -ForegroundColor Cyan

if (-not (Get-Command dotnet -ErrorAction SilentlyContinue)) {
    throw '.NET SDK not found. Install the .NET 10 SDK first: https://dotnet.microsoft.com/download'
}

$dotnetVersion = (dotnet --version).Trim()
Write-Host "dotnet: $dotnetVersion"
if (-not $dotnetVersion.StartsWith('10.')) {
    Write-Warning "dotnet $dotnetVersion detected - this project targets .NET 10."
}

Write-Host "`n[1/4] Restoring and building solution..." -ForegroundColor Green
& dotnet restore $slnPath --nologo
if ($LASTEXITCODE -ne 0) {
    throw "dotnet restore failed with exit code $LASTEXITCODE."
}
& dotnet build $slnPath -c $Configuration --no-restore --nologo
if ($LASTEXITCODE -ne 0) {
    throw "dotnet build failed with exit code $LASTEXITCODE."
}

if (-not $SkipTests) {
    Write-Host "`n[2/4] Running unit tests..." -ForegroundColor Green
    & dotnet test $slnPath -c $Configuration --no-build --nologo
    if ($LASTEXITCODE -ne 0) {
        throw "Unit tests failed with exit code $LASTEXITCODE."
    }
} else {
    Write-Host "`n[2/4] Skipping unit tests (-SkipTests)." -ForegroundColor Yellow
}

if ($BuildOnly) {
    Write-Host "`nBuild finished (-BuildOnly, publish skipped)." -ForegroundColor Green
    exit 0
}

Write-Host "`n[3/4] Publishing single-file self-contained $Runtime executable..." -ForegroundColor Green
New-Item -ItemType Directory -Force -Path $distDir | Out-Null
# Pertahankan folder portable ./data bila ada, bersihkan hanya file artefak lama
Get-ChildItem -Path $distDir -File | Remove-Item -Force

& dotnet publish $appProj `
    -c $Configuration `
    -r $Runtime `
    --self-contained true `
    -p:PublishSingleFile=true `
    -p:IncludeNativeLibrariesForSelfExtract=true `
    -p:EnableCompressionInSingleFile=true `
    -p:DebugType=none `
    -p:DebugSymbols=false `
    -o $distDir `
    --nologo

if ($LASTEXITCODE -ne 0) {
    throw "dotnet publish failed with exit code $LASTEXITCODE."
}

if (-not (Test-Path $exePath)) {
    throw "Expected output binary not found: $exePath"
}

Get-ChildItem -Path $distDir -Filter '*.pdb' -File -ErrorAction SilentlyContinue | Remove-Item -Force

Write-Host "`n[4/4] Packaging portable ZIP and generating SHA-256 checksums..." -ForegroundColor Green
$exeSha = Write-Sha256File -FilePath $exePath

if (Test-Path $zipPath) {
    Remove-Item -Path $zipPath -Force
}

$tempDir = Join-Path ([System.IO.Path]::GetTempPath()) ('ZedCopy-zip-' + [Guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $tempDir | Out-Null
try {
    Copy-Item $exePath (Join-Path $tempDir 'ZedCopy.exe')
    foreach ($doc in @('README.md', 'CHANGELOG.md', 'LICENSE')) {
        $docPath = Join-Path $rootDir $doc
        if (Test-Path $docPath) {
            Copy-Item $docPath (Join-Path $tempDir $doc)
        }
    }
    Compress-Archive -Path (Join-Path $tempDir '*') -DestinationPath $zipPath -Force
} finally {
    if (Test-Path $tempDir) {
        Remove-Item -Path $tempDir -Recurse -Force
    }
}

$zipSha = Write-Sha256File -FilePath $zipPath
$sizeMb = [Math]::Round(((Get-Item $exePath).Length / 1MB), 2)

Write-Host ''
Write-Host 'Build & Publish Summary:' -ForegroundColor Green
Write-Host "  Executable : $exePath ($sizeMb MB)"
Write-Host "  Exe SHA256 : $exeSha"
Write-Host "  Portable   : $zipPath"
Write-Host "  Zip SHA256 : $zipSha"
Write-Host '============================================================' -ForegroundColor Cyan
