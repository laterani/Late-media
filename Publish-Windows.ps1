# Script dong goi Late Media (VietDub Player) thanh ban Portable ZIP, Setup EXE va ky so update_manifest.json
param(
    [string]$Version = "",
    [string]$ReleaseNotes = "Phát hành chính thức Late Media v1.0.0: Trình phát video LibVLC, dịch phụ đề AI và thuyết minh Piper TTS offline.",
    [string]$PrivateKeyPath = (Join-Path $env:USERPROFILE ".vietdub-signing\late-media-update-private.pem"),
    [string]$RepoSlug = "laterani/Late-media",
    [switch]$SignManifest
)

$ErrorActionPreference = "Stop"
$rootDir = Split-Path -Parent $MyInvocation.MyCommand.Path
Set-Location $rootDir

$dotnet = Join-Path $env:USERPROFILE ".dotnet\dotnet.exe"
if (-not (Test-Path $dotnet)) {
    $dotnet = "dotnet"
}

if ([string]::IsNullOrWhiteSpace($Version)) {
    $constantsText = Get-Content (Join-Path $rootDir "src\VietDub.Core\Common\AppConstants.cs") -Raw
    if ($constantsText -match 'CurrentAppVersion\s*=\s*"([^"]+)"') {
        $Version = $Matches[1]
    } else {
        $Version = "1.0.0"
    }
}

$outputDir = Join-Path $rootDir "publish\VietDubPlayer-Win-x64"
$zipPath = Join-Path $rootDir "publish\LateMedia-Win-x64-v$Version-Portable.zip"
$setupStageDir = Join-Path $rootDir "publish\_setup_stage"
$setupExeOut = Join-Path $rootDir "publish\LateMedia-Setup-Win-x64-v$Version.exe"

Write-Host "==========================================" -ForegroundColor Cyan
Write-Host "   DONG GOI LATE MEDIA v$Version (WIN-X64)  " -ForegroundColor Green
Write-Host "==========================================" -ForegroundColor Cyan

if (Test-Path $outputDir) { Remove-Item $outputDir -Recurse -Force }
if (Test-Path $zipPath) { Remove-Item $zipPath -Force }
if (Test-Path $setupStageDir) { Remove-Item $setupStageDir -Recurse -Force }
if (Test-Path $setupExeOut) { Remove-Item $setupExeOut -Force }

Write-Host "[1/4] Publishing VietDub.WPF (Release win-x64 self-contained)..." -ForegroundColor Yellow
& $dotnet publish (Join-Path $rootDir "src\VietDub.WPF\VietDub.WPF.csproj") -c Release -r win-x64 --self-contained true -p:PublishSingleFile=false -p:VlcWindowsX86Enabled=false -p:VlcWindowsArm64Enabled=false -p:DebugType=None -p:DebugSymbols=false -p:Version=$Version -o $outputDir
if ($LASTEXITCODE -ne 0) { throw "dotnet publish VietDub.WPF failed" }
$staleLibVlc = @(
    (Join-Path $outputDir "libvlc\win-x86"),
    (Join-Path $outputDir "libvlc\win-arm64")
)
foreach ($staleDir in $staleLibVlc) {
    if (Test-Path $staleDir) { Remove-Item $staleDir -Recurse -Force }
}

Write-Host "[2/4] Bundling Piper TTS offline & license notices..." -ForegroundColor Yellow
$piperSrc = Join-Path $rootDir "tools\piper"
$piperDst = Join-Path $outputDir "tools\piper"
if (Test-Path $piperSrc) {
    New-Item -ItemType Directory -Path $piperDst -Force | Out-Null
    Copy-Item (Join-Path $piperSrc "*") $piperDst -Recurse -Force
    Get-ChildItem $piperDst -Include "test_output.wav","*.log","*.tmp" -Recurse | Remove-Item -Force -ErrorAction SilentlyContinue
}
foreach ($docFile in @("THIRD_PARTY_NOTICES.md", "LICENSE_REVIEW.md", "README.md")) {
    $srcDoc = Join-Path $rootDir $docFile
    if (Test-Path $srcDoc) { Copy-Item $srcDoc $outputDir -Force }
}

Write-Host "[3/4] Creating Portable ZIP ($zipPath)..." -ForegroundColor Yellow
Add-Type -AssemblyName System.IO.Compression.FileSystem
[System.IO.Compression.ZipFile]::CreateFromDirectory($outputDir, $zipPath, [System.IO.Compression.CompressionLevel]::Optimal, $false)

Write-Host "[4/4] Building standalone Setup EXE ($setupExeOut)..." -ForegroundColor Yellow
& $dotnet publish (Join-Path $rootDir "tools\LateMedia.Setup\LateMedia.Setup.csproj") -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true -p:DebugType=None -p:DebugSymbols=false -p:Version=$Version -p:PayloadZipPath="$zipPath" -o $setupStageDir
if ($LASTEXITCODE -ne 0) { throw "dotnet publish LateMedia.Setup failed" }
$builtSetupExe = Join-Path $setupStageDir "LateMedia-Setup.exe"
if (-not (Test-Path $builtSetupExe)) { throw "LateMedia-Setup.exe was not produced" }
Move-Item $builtSetupExe $setupExeOut -Force
Remove-Item $setupStageDir -Recurse -Force

if ($SignManifest -or (Test-Path $PrivateKeyPath)) {
    Write-Host "[+] Signing update_manifest.json with RSA-SHA256..." -ForegroundColor Yellow
    $downloadUrl = "https://github.com/$RepoSlug/releases/download/v$Version/LateMedia-Win-x64-v$Version-Portable.zip"
    $manifestOut = Join-Path $rootDir "update_manifest.json"
    & $dotnet run --project (Join-Path $rootDir "tools\ManifestSigner\ManifestSigner.csproj") -- --key "$PrivateKeyPath" --zip "$zipPath" --version "$Version" --url "$downloadUrl" --notes "$ReleaseNotes" --out "$manifestOut"
    if ($LASTEXITCODE -ne 0) { throw "ManifestSigner failed" }
}

Write-Host ""
Write-Host "DONG GOI HOAN TAT!" -ForegroundColor Green
Write-Host " - Portable ZIP : $zipPath" -ForegroundColor Cyan
Write-Host " - Setup EXE    : $setupExeOut" -ForegroundColor Cyan
