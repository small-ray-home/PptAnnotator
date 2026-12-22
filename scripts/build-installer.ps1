$ErrorActionPreference = "Stop"

$Root = Split-Path -Parent $PSScriptRoot
$PublishDir = Join-Path $Root "publish\win-x64"
$IssFile = Join-Path $Root "installer\PptAnnotator.iss"

Write-Host "==> Publishing PptAnnotator (win-x64 self-contained)..." -ForegroundColor Cyan
dotnet publish (Join-Path $Root "PptAnnotator.csproj") `
    -c Release `
    -r win-x64 `
    --self-contained true `
    -p:PublishSingleFile=false `
    -o $PublishDir

$IsccPaths = @(
    "${env:ProgramFiles(x86)}\Inno Setup 6\ISCC.exe",
    "${env:ProgramFiles}\Inno Setup 6\ISCC.exe"
)
$Iscc = $IsccPaths | Where-Object { Test-Path $_ } | Select-Object -First 1

if (-not $Iscc) {
    Write-Host "未偵測到 Inno Setup 6，正在嘗試以 winget 安裝..." -ForegroundColor Yellow
    winget install --id JRSoftware.InnoSetup -e --accept-source-agreements --accept-package-agreements
    $Iscc = $IsccPaths | Where-Object { Test-Path $_ } | Select-Object -First 1
}

if (-not $Iscc) {
    throw "找不到 ISCC.exe，請先安裝 Inno Setup 6：https://jrsoftware.org/isdl.php"
}

Write-Host "==> Building installer EXE..." -ForegroundColor Cyan
& $Iscc $IssFile

Write-Host "==> 完成！安裝檔位於 dist\ 目錄。" -ForegroundColor Green
