# ZedCopy Portable - build script (Windows, PowerShell)
# Usage:
#   .\build.ps1              # restore + build + publish single-file + zip portable
#   .\build.ps1 -BuildOnly   # restore + build only, no publish/zip
# If PowerShell refuses with "not digitally signed" (execution
# policy), do NOT change the system policy. Run one of these instead:
#   powershell -ExecutionPolicy Bypass -File .\build.ps1
#   .\build.bat              # double-click, already uses Bypass
# Requires: .NET 10 SDK (dotnet --version should show 10.x)
# Output: dist\ZedCopy.exe and dist\ZedCopy-v1.0.0-windows-x64-portable.zip

param(
    [switch]$BuildOnly
)

$ErrorActionPreference = "Stop"

$Version = "1.0.0"
$Project = "ZedCopy.csproj"
$DistDir = "dist"
$ZipName = "ZedCopy-v$Version-windows-x64-portable.zip"

Write-Host "== ZedCopy Portable v$Version ==" -ForegroundColor Cyan

if (-not (Get-Command dotnet -ErrorAction SilentlyContinue)) {
    Write-Error ".NET SDK not found. Install the .NET 10 SDK first: https://dotnet.microsoft.com/download"
    exit 1
}

$dotnetVersion = (dotnet --version).Trim()
Write-Host "dotnet: $dotnetVersion"
if (-not $dotnetVersion.StartsWith("10.")) {
    Write-Warning "dotnet $dotnetVersion detected - this project targets .NET 10. The build may fail; install the .NET 10 SDK."
}

Write-Host "`n[0/3] Preparing the application icon..." -ForegroundColor Green
$assetsDir = "Assets"
$iconIco = Join-Path $assetsDir "icon.ico"
$iconPng = Join-Path $assetsDir "icon.png"
$iconB64 = Join-Path $assetsDir "icon.ico.b64"

if (-not (Test-Path $assetsDir)) {
    New-Item -ItemType Directory -Path $assetsDir | Out-Null
}

if (Test-Path $iconB64) {
    $b64 = ((Get-Content $iconB64) | Where-Object { $_ -notmatch '^\s*#' -and $_ -match '\S' }) -join ''
    [System.IO.File]::WriteAllBytes($iconIco, [Convert]::FromBase64String($b64))
    Write-Host "Icon: Assets\icon.ico regenerated from Assets\icon.ico.b64"
} elseif (-not (Test-Path $iconIco)) {
    try {
        Invoke-WebRequest -Uri "https://raw.githubusercontent.com/aozora-kenzu/zedcopy/main/src-tauri/icons/icon.ico" -OutFile $iconIco -UseBasicParsing
        if (-not (Test-Path $iconPng)) {
            Invoke-WebRequest -Uri "https://raw.githubusercontent.com/aozora-kenzu/zedcopy/main/src-tauri/icons/icon.png" -OutFile $iconPng -UseBasicParsing
        }
        Write-Host "Icon: downloaded Assets\icon.ico from aozora-kenzu/zedcopy"
    } catch {
        Write-Warning "Could not download Assets\icon.ico automatically - the exe will build without an icon."
    }
} else {
    Write-Host "Icon: using existing Assets\icon.ico"
}

Write-Host "`n[1/3] dotnet restore..." -ForegroundColor Green
dotnet restore $Project
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }

Write-Host "`n[2/3] dotnet build -c Release..." -ForegroundColor Green
dotnet build $Project -c Release --no-restore
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }

if ($BuildOnly) {
    Write-Host "`nBuild finished (-BuildOnly, publish skipped)." -ForegroundColor Green
    exit 0
}

Write-Host "`n[3/3] dotnet publish single-file win-x64..." -ForegroundColor Green
if (Test-Path $DistDir) { Remove-Item $DistDir -Recurse -Force }
dotnet publish $Project -c Release -r win-x64 --self-contained true `
    -p:PublishSingleFile=true `
    -p:IncludeNativeLibrariesForSelfExtract=true `
    -o $DistDir
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }

Get-ChildItem -Path $DistDir -Filter *.pdb -ErrorAction SilentlyContinue | Remove-Item -Force

$exe = Join-Path $DistDir "ZedCopy.exe"
if (-not (Test-Path $exe)) {
    Write-Error "ZedCopy.exe not found in $DistDir after publish."
    exit 1
}
$sizeMb = [math]::Round((Get-Item $exe).Length / 1MB, 1)
Write-Host "Exe: $exe ($sizeMb MB)"

$zipPath = Join-Path $DistDir $ZipName
if (Test-Path $zipPath) { Remove-Item $zipPath -Force }
# Zip the exe (+ docs) from a temp copy so the zip never includes itself.
$tempDir = Join-Path ([System.IO.Path]::GetTempPath()) ("ZedCopy-zip-" + [Guid]::NewGuid().ToString("N"))
New-Item -ItemType Directory -Path $tempDir | Out-Null
Copy-Item $exe (Join-Path $tempDir "ZedCopy.exe")
foreach ($doc in @("README.md", "CHANGELOG.md", "LICENSE")) {
    if (Test-Path $doc) {
        Copy-Item $doc (Join-Path $tempDir $doc)
    }
}
Compress-Archive -Path (Join-Path $tempDir "*") -DestinationPath $zipPath
Remove-Item $tempDir -Recurse -Force

Write-Host "`nDone." -ForegroundColor Green
Write-Host "  Run      : $exe"
Write-Host "  Portable : $zipPath"
