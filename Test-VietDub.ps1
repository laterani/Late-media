# Script kiem tra moi truong va thuc thi bo kiem thu tu dong cua VietDub Player
param(
    [string]$Filter = "",
    [string]$Verbosity = "normal"
)

$ErrorActionPreference = "Stop"

Write-Host "==========================================================" -ForegroundColor Cyan
Write-Host "   KIEM TRA MOI TRUONG VA CHAY BO KIEM THU VIETDUB PLAYER " -ForegroundColor Green
Write-Host "==========================================================" -ForegroundColor Cyan

# 1. Dinh vi cong cu dong lenh dotnet
$dotnet = "$env:USERPROFILE\.dotnet\dotnet.exe"
if (-not (Test-Path $dotnet)) {
    $dotnetCmd = Get-Command "dotnet" -ErrorAction SilentlyContinue
    if ($dotnetCmd) {
        $dotnet = "dotnet"
    }
    else {
        $dotnet = $null
    }
}

# 2. KIEM TRA MOI TRUONG: Bat buoc phai co .NET CLI
if (-not $dotnet) {
    Write-Host ""
    Write-Host "[LOI MOI TRUONG THIEU CONG CU .NET]:" -ForegroundColor Red
    Write-Host "Khong tim thay tep thuc thi 'dotnet.exe' trong PATH hoac thu muc nguoi dung." -ForegroundColor Yellow
    Write-Host "-> Bo kiem thu KHONG THE KHOI CHAY vi thieu moi truong thuc thi .NET." -ForegroundColor Yellow
    Write-Host "-> TUYET DOI KHONG KET LUAN LA CODE DA PASS KHI THIEU MOI TRUONG KIEM THU." -ForegroundColor Red
    Write-Host ""
    Write-Host "Huong dan khac phuc:" -ForegroundColor Cyan
    Write-Host "Vui long tai va cai dat .NET 8.0 SDK (x64) tu trang chu chinh thuc cua Microsoft:" -ForegroundColor White
    Write-Host "https://dotnet.microsoft.com/download/dotnet/8.0" -ForegroundColor Cyan
    Write-Host ""
    exit 2
}

# 3. KIEM TRA MOI TRUONG: Bat buoc phai co .NET 8 SDK (chu khong chi Runtime)
try {
    $sdks = & $dotnet --list-sdks 2>$null
    $hasNet8Sdk = $false
    foreach ($sdk in $sdks) {
        if ($sdk -match "^8\.\d+\.") {
            $hasNet8Sdk = $true
            break
        }
    }

    if (-not $hasNet8Sdk) {
        Write-Host ""
        Write-Host "[LOI MOI TRUONG THIEU .NET 8 SDK]:" -ForegroundColor Red
        Write-Host "Tim thay dotnet nhung may tinh CHUA CAI DAT .NET 8.0 SDK (hoac chi co Runtime)." -ForegroundColor Yellow
        Write-Host "Danh sach SDK hien co tren may:" -ForegroundColor Gray
        if ($sdks) {
            $sdks | ForEach-Object { Write-Host "     - $_" -ForegroundColor Gray }
        }
        else {
            Write-Host "     (Khong co SDK nao duoc cai dat)" -ForegroundColor Gray
        }
        Write-Host ""
        Write-Host "Lenh 'dotnet test' bat buoc phai co .NET SDK de bien dich va nap xUnit runner." -ForegroundColor Yellow
        Write-Host "-> Khong the ket luan code pass hay fail khi moi truong chua san sang." -ForegroundColor Red
        Write-Host ""
        Write-Host "Huong dan khac phuc:" -ForegroundColor Cyan
        Write-Host "Cai dat goi '.NET 8.0 SDK (v8.0.xxx) - Windows x64 Installer' tu Microsoft:" -ForegroundColor White
        Write-Host "https://dotnet.microsoft.com/download/dotnet/8.0" -ForegroundColor Cyan
        Write-Host ""
        exit 3
    }
}
catch {
    Write-Host "Canh bao: Khong the kiem tra danh sach SDK: $_" -ForegroundColor Yellow
}

# 4. Kiem tra tep Solution hoac Project
$slnPath = "VietDub.sln"
if (-not (Test-Path $slnPath)) {
    Write-Host "Khong tim thay tep giai phap '$slnPath' tai thu muc hien tai: $(Get-Location)" -ForegroundColor Red
    exit 1
}

Write-Host "Moi truong hop le: Da phat hien .NET 8 SDK san sang." -ForegroundColor Green
Write-Host "Dang chuan bi thuc thi bo kiem thu tu dong..." -ForegroundColor Cyan

# 5. Xay dung tham so chay test
$testArgs = @("test", $slnPath, "--logger", "console;verbosity=$Verbosity")
if (-not [string]::IsNullOrWhiteSpace($Filter)) {
    $testArgs += @("--filter", $Filter)
    Write-Host "Bo loc kiem thu: $Filter" -ForegroundColor Yellow
}

# 6. Thuc thi test va bat ma thoat thuc te
Write-Host "Thuc thi: dotnet $($testArgs -join ' ')" -ForegroundColor Gray
Write-Host ""

& $dotnet @testArgs
$testExitCode = $LASTEXITCODE

Write-Host ""
if ($testExitCode -eq 0) {
    Write-Host "==========================================================" -ForegroundColor Green
    Write-Host "   KET QUA: TOAN BO CAC BAI KIEM THU DA PASS THANH CONG!   " -ForegroundColor Green
    Write-Host "==========================================================" -ForegroundColor Green
}
else {
    Write-Host "==========================================================" -ForegroundColor Red
    Write-Host "   KET QUA: CO BAI KIEM THU BI THAT BAI (Exit Code: $testExitCode)   " -ForegroundColor Red
    Write-Host "==========================================================" -ForegroundColor Red
}

exit $testExitCode
