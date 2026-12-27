$ErrorActionPreference = "Stop"

$Version = "1.1.1"
$Project = Join-Path $PSScriptRoot "UpsDeck.csproj"
$ReleaseDir = Join-Path $PSScriptRoot "release"
$StandaloneTmp = Join-Path $ReleaseDir "_standalone_tmp"
$SlimTmp = Join-Path $ReleaseDir "_slim_tmp"

if (Test-Path $ReleaseDir) { Remove-Item $ReleaseDir -Recurse -Force }
New-Item -ItemType Directory -Path $ReleaseDir | Out-Null

Write-Host "=== Building UpsDeck v$Version (Standalone Single-File x64, zero dependencies) ===" -ForegroundColor Cyan
dotnet publish $Project `
    -c Release `
    -r win-x64 `
    --self-contained true `
    -p:PublishSingleFile=true `
    -p:IncludeNativeLibrariesForSelfExtract=true `
    -p:EnableCompressionInSingleFile=true `
    -p:DebugType=none `
    -p:DebugSymbols=false `
    -o $StandaloneTmp

$StandaloneExe = Join-Path $ReleaseDir "UpsDeck-v$Version-win-x64-standalone.exe"
Copy-Item (Join-Path $StandaloneTmp "UpsDeck.exe") $StandaloneExe -Force
Remove-Item $StandaloneTmp -Recurse -Force

Write-Host "=== Building UpsDeck v$Version (Slim Framework-Dependent x64 ZIP) ===" -ForegroundColor Cyan
dotnet publish $Project `
    -c Release `
    -r win-x64 `
    --self-contained false `
    -p:PublishSingleFile=true `
    -p:DebugType=none `
    -p:DebugSymbols=false `
    -o $SlimTmp

$SlimZip = Join-Path $ReleaseDir "UpsDeck-v$Version-win-x64-slim.zip"
Compress-Archive -Path (Join-Path $SlimTmp "*") -DestinationPath $SlimZip -Force
Remove-Item $SlimTmp -Recurse -Force

Write-Host ""
Write-Host "Release artifacts ready in $ReleaseDir :" -ForegroundColor Green
Get-ChildItem $ReleaseDir | Format-Table Name, @{Name="Size (MB)";Expression={[math]::Round($_.Length / 1MB, 2)}} -AutoSize
