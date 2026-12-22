# Script chạy nhanh ứng dụng VietDub Player
$ErrorActionPreference = "Stop"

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

Write-Host "==========================================" -ForegroundColor Cyan
Write-Host "   KHỞI ĐỘNG TRÌNH PHÁT VIETDUB PLAYER    " -ForegroundColor Green
Write-Host "==========================================" -ForegroundColor Cyan

$appPath = "src\VietDub.WPF\bin\Debug\net8.0-windows\VietDub.WPF.exe"

if (-not (Test-Path $appPath)) {
    if (-not $dotnet) {
        Write-Host "❌ [LỖI MÔI TRƯỜNG]: Không tìm thấy .NET SDK để biên dịch ứng dụng." -ForegroundColor Red
        Write-Host "Vui lòng cài đặt .NET 8.0 SDK từ https://dotnet.microsoft.com/download/dotnet/8.0" -ForegroundColor Yellow
        exit 2
    }
    Write-Host "Đang biên dịch ứng dụng..." -ForegroundColor Yellow
    & $dotnet build VietDub.sln -c Debug
    if ($LASTEXITCODE -ne 0) {
        Write-Host "❌ Biên dịch thất bại." -ForegroundColor Red
        exit $LASTEXITCODE
    }
}

Write-Host "Đang mở cửa sổ VietDub Player..." -ForegroundColor Green
Start-Process $appPath
