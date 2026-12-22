# Script kiem tra va nang cap LibVLC len phien ban moi nhat
param(
    [switch]$CheckOnly = $false
)

$ErrorActionPreference = "Stop"

Write-Host "==========================================================" -ForegroundColor Cyan
Write-Host "       KIEM TRA & NANG CAP ENGINE LIBVLC (VIDEOLAN)       " -ForegroundColor Green
Write-Host "==========================================================" -ForegroundColor Cyan

# 1. Kiem tra phien ban hien tai trong du an
$projectFile = "src\VietDub.WPF\VietDub.WPF.csproj"
if (-not (Test-Path $projectFile)) {
    Write-Error "Khong tim thay tep du an $projectFile"
    exit 1
}

$xml = [xml](Get-Content $projectFile)
$currentPkg = $xml.Project.ItemGroup.PackageReference | Where-Object { $_.Include -eq "VideoLAN.LibVLC.Windows" }
$currentVersion = $currentPkg.Version
Write-Host "Phien ban LibVLC hien tai trong du an: $currentVersion" -ForegroundColor Yellow

# 2. Truy van phien ban moi nhat tu kho VideoLAN NuGet
Write-Host "Dang kiem tra phien ban moi nhat tu VideoLAN NuGet..." -ForegroundColor Cyan
try {
    $nugetApi = "https://api.nuget.org/v3-flatcontainer/videolan.libvlc.windows/index.json"
    $meta = Invoke-RestMethod -Uri $nugetApi -Headers @{"User-Agent"="VietDub-Updater"}
    # Lọc chỉ lấy các phiên bản ổn định (Stable, không chứa hậu tố preview/alpha/beta) và sắp xếp theo Semantic Version chuẩn
    $stableVersions = $meta.versions | Where-Object { $_ -notmatch '-' -and $_ -match '^\d+(\.\d+)*$' }
    $latestVersion = ($stableVersions | Sort-Object { [System.Version]$_ })[-1]
    Write-Host "Phien ban moi nhat kha dung tu VideoLAN (Stable): $latestVersion" -ForegroundColor Green
}
catch {
    Write-Warning "Khong the ket noi kho NuGet de kiem tra phien ban moi: $_"
    exit 1
}

if ($currentVersion -eq $latestVersion) {
    Write-Host ""
    Write-Host "Chuc mung! Ban dang su dung phien ban LibVLC on dinh moi nhat: $currentVersion" -ForegroundColor Green
    if ($CheckOnly) { exit 0 }
}
else {
    Write-Host ""
    Write-Host "Phat hien phien ban LibVLC moi hon: $latestVersion (Hien tai: $currentVersion)" -ForegroundColor Yellow
}

if ($CheckOnly) {
    exit 0
}

# 3. Tien hanh nang cap
Write-Host ""
Write-Host "Bat dau cap nhat LibVLC len phien ban $latestVersion..." -ForegroundColor Cyan

$dotnet = "$env:USERPROFILE\.dotnet\dotnet.exe"
if (-not (Test-Path $dotnet)) {
    $dotnet = "dotnet"
}

# Cap nhat package trong project WPF
& $dotnet add src\VietDub.WPF\VietDub.WPF.csproj package VideoLAN.LibVLC.Windows --version $latestVersion

# Bien dich lai du an de copy binary moi
Write-Host "Dang bien dich lai ung dung voi LibVLC moi..." -ForegroundColor Cyan
& $dotnet build VietDub.sln -c Debug

# 4. Kiem thu hoi quy tu dong (Regression Tests)
Write-Host "Dang chay kiem thu hoi quy (Regression Test)..." -ForegroundColor Cyan
& $dotnet test VietDub.sln --no-build

if ($LASTEXITCODE -eq 0) {
    Write-Host ""
    Write-Host "==========================================================" -ForegroundColor Green
    Write-Host "NANG CAP THANH CONG! VIETDUB DANG DUNG LIBVLC $latestVersion" -ForegroundColor Green
    Write-Host "==========================================================" -ForegroundColor Green
} else {
    Write-Host ""
    Write-Host "CANH BAO: Kiem thu hoi quy khong thanh cong voi phien ban moi." -ForegroundColor Red
}
