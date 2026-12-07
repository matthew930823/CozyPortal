param(
    [switch]$Publish,
    [switch]$Portable
)

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot

function Invoke-Checked {
    param([scriptblock]$Command, [string]$StepName)
    & $Command
    if ($LASTEXITCODE -ne 0) {
        throw "Step failed ($StepName) with exit code $LASTEXITCODE"
    }
}

Write-Host "==> [1/3] Building CozyPortal.RoomUI frontend (Vite + TypeScript)..." -ForegroundColor Cyan
Push-Location "$root\src\CozyPortal.RoomUI"
pnpm install --frozen-lockfile
if ($LASTEXITCODE -ne 0) { Invoke-Checked { pnpm install } 'pnpm install' }
Invoke-Checked { pnpm run build } 'pnpm run build'
Pop-Location

Write-Host "==> [2/3] Running .NET 10 Build & Unit Tests..." -ForegroundColor Cyan
Push-Location $root
Invoke-Checked { dotnet build CozyPortal.sln -c Release } 'dotnet build'
Invoke-Checked { dotnet test CozyPortal.sln -c Release --no-build --verbosity minimal } 'dotnet test'

if ($Portable) {
    Write-Host "==> [3/3] Publishing Self-Contained Portable Windows x64 Release (.zip)..." -ForegroundColor Cyan
    $portableDir = "$root\release\CozyPortal-Windows-x64"
    $zipPath = "$root\release\CozyPortal-Windows-x64.zip"
    if (Test-Path $portableDir) { Remove-Item -Recurse -Force $portableDir }
    if (Test-Path $zipPath) { Remove-Item -Force $zipPath }

    Invoke-Checked {
        dotnet publish src\CozyPortal.App\CozyPortal.App.csproj `
            -c Release `
            -r win-x64 `
            --self-contained true `
            -p:PublishSingleFile=true `
            -p:IncludeNativeLibrariesForSelfExtract=true `
            -p:EnableCompressionInSingleFile=true `
            -p:DebugType=None `
            -p:DebugSymbols=false `
            -o $portableDir
    } 'dotnet publish (portable)'

    # Remove XML doc files to keep portable folder tidy
    Get-ChildItem $portableDir -Filter '*.xml' -ErrorAction SilentlyContinue | Remove-Item -Force

    # Add friendly quick-start text file inside the portable folder
    $quickStart = @"
CozyPortal — 手繪水粉互動桌面 × 極簡向量放射輪盤
================================================

【一鍵啟動方式（免安裝 .NET）】
直接雙擊資料夾內的 CozyPortal.exe 即可啟動！

※ 若首次啟動時 Windows SmartScreen 顯示保護提示：
  請點選「其他資訊」→「仍要執行」即可（本軟體為免費開源專案，未購買商業簽章）。

【常用操作速查】
- 單按 Windows 鍵：開啟 CozyPortal 專屬開始選單（保留 Win+E / Win+L / Win+V 等系統組合鍵）
- 短按 Alt + Space：鎖定開啟 7 格放射輪盤（含一鍵回桌面、即時視窗切換、搜尋與工具）
- 長按 Alt + Space + 滑出放開：極速快甩切換視窗或開啟功能
- 拖曳檔案輕晃滑鼠（或拖曳中按 Space）：召喚 4 瓣投遞盤（書櫃 / 軟木塞板 / 收件匣 / 回收筒）
- 點擊檯燈 / 時鐘 / 貓咪：切換日夕夜光影、看現在時間與番茄鐘、撫摸小貓
- 點擊底部 App Dock 的「＋」：將應用程式放入 Dock、書櫃、軟木塞板或 Inbox
- 關閉軟體：右下角系統匣圖示按右鍵 →「結束 CozyPortal」（會自動還原 Windows 工作列）
"@
    Set-Content -Path "$portableDir\使用說明_README.txt" -Value $quickStart -Encoding UTF8

    Compress-Archive -Path $portableDir -DestinationPath $zipPath -CompressionLevel Optimal
    $zipMB = [Math]::Round((Get-Item $zipPath).Length / 1MB, 1)
    Write-Host "Portable folder: $portableDir\CozyPortal.exe" -ForegroundColor Green
    Write-Host "Release archive: $zipPath ($zipMB MB)" -ForegroundColor Green
}
elseif ($Publish) {
    Write-Host "==> [3/3] Publishing Windows x64 Release bundle..." -ForegroundColor Cyan
    Invoke-Checked { dotnet publish src\CozyPortal.App\CozyPortal.App.csproj -c Release -r win-x64 --self-contained false -o "$root\release\CozyPortal-win-x64" } 'dotnet publish'
    Write-Host "Published to: $root\release\CozyPortal-win-x64\CozyPortal.exe" -ForegroundColor Green
}
else {
    Write-Host "==> [3/3] Done! Run: src\CozyPortal.App\bin\Release\net10.0-windows\CozyPortal.exe" -ForegroundColor Green
}
Pop-Location
