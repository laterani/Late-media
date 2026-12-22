# Script tải tự động Piper TTS và mô hình giọng nói tiếng Việt cho Late Media (VietDub Player)
$ErrorActionPreference = "Stop"

$piperDir = $PSScriptRoot
$voicesDir = Join-Path $piperDir "voices"

if (-not (Test-Path $voicesDir)) {
    New-Item -ItemType Directory -Path $voicesDir -Force | Out-Null
}

Write-Host "==========================================" -ForegroundColor Cyan
Write-Host "    CÀI ĐẶT PIPER TTS CHO LATE MEDIA      " -ForegroundColor Green
Write-Host "==========================================" -ForegroundColor Cyan

# 1. Tải Piper Windows 64-bit binaries nếu chưa có
$piperExe = Join-Path $piperDir "piper.exe"
if (-not (Test-Path $piperExe)) {
    Write-Host "Đang tải Piper TTS engine (Windows x64)..." -ForegroundColor Yellow
    $zipUrl = "https://github.com/rhasspy/piper/releases/download/v1.2.0/piper_windows_amd64.zip"
    $zipPath = Join-Path $piperDir "piper_windows_amd64.zip"
    
    Invoke-WebRequest -Uri $zipUrl -OutFile $zipPath
    Write-Host "Đang giải nén Piper..." -ForegroundColor Yellow
    Expand-Archive -Path $zipPath -DestinationPath $piperDir -Force
    
    # Nếu giải nén tạo thư mục con 'piper', di chuyển các tệp ra ngoài
    $subPiper = Join-Path $piperDir "piper"
    if (Test-Path $subPiper) {
        Get-ChildItem -Path $subPiper | Move-Item -Destination $piperDir -Force
        Remove-Item -Path $subPiper -Recurse -Force
    }
    
    if (Test-Path $zipPath) {
        Remove-Item -Path $zipPath -Force
    }
    Write-Host "✓ Đã cài đặt Piper binaries thành công." -ForegroundColor Green
} else {
    Write-Host "✓ Piper executable đã sẵn sàng." -ForegroundColor Green
}

# 2. Tải Voice Model tiếng Việt vi_VN-vais1000-medium
$modelOnnx = Join-Path $voicesDir "vi_VN-vais1000-medium.onnx"
$modelJson = Join-Path $voicesDir "vi_VN-vais1000-medium.onnx.json"

if (-not (Test-Path $modelOnnx)) {
    Write-Host "Đang tải mô hình giọng tiếng Việt (vi_VN-vais1000-medium.onnx)..." -ForegroundColor Yellow
    $onnxUrl = "https://huggingface.co/rhasspy/piper-voices/resolve/v1.0.0/vi/vi_VN/vais1000/medium/vi_VN-vais1000-medium.onnx"
    Invoke-WebRequest -Uri $onnxUrl -OutFile $modelOnnx
    Write-Host "✓ Đã tải mô hình giọng thành công." -ForegroundColor Green
}

if (-not (Test-Path $modelJson)) {
    Write-Host "Đang tải tệp cấu hình mô hình (vi_VN-vais1000-medium.onnx.json)..." -ForegroundColor Yellow
    $jsonUrl = "https://huggingface.co/rhasspy/piper-voices/resolve/v1.0.0/vi/vi_VN/vais1000/medium/vi_VN-vais1000-medium.onnx.json"
    Invoke-WebRequest -Uri $jsonUrl -OutFile $modelJson
    Write-Host "✓ Đã tải cấu hình mô hình thành công." -ForegroundColor Green
}

Write-Host "==========================================" -ForegroundColor Cyan
Write-Host " CÀI ĐẶT PIPER TTS HOÀN TẤT! SẴN SÀNG CHẠY " -ForegroundColor Green
Write-Host "==========================================" -ForegroundColor Cyan
