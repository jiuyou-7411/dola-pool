# dola-pool 便携版打包脚本（Windows）
# 用法（在 dola-pool 目录里）：
#   powershell -ExecutionPolicy Bypass -File .\build_portable.ps1
# 产物：
#   dist\dola-pool-portable\        双击 dola-pool.exe 即用
#   dist\dola-pool-portable.zip     发给别人用
$ErrorActionPreference = "Stop"
$Root = Split-Path -Parent $MyInvocation.MyCommand.Path
Set-Location $Root

function Info($m) { Write-Host "[-] $m" -ForegroundColor Cyan }
function Ok($m)   { Write-Host "[OK] $m" -ForegroundColor Green }
function Warn($m) { Write-Host "[!] $m" -ForegroundColor Yellow }
function Fail($m) { Write-Host "[X] $m" -ForegroundColor Red; exit 1 }

$Venv    = Join-Path $Root ".venv-build"
$Py      = Join-Path $Venv "Scripts\python.exe"
$DistDir = Join-Path $Root "dist"
$BuildIn = Join-Path $DistDir "_build"
$Out     = Join-Path $DistDir "dola-pool-portable"
$Zip     = Join-Path $DistDir "dola-pool-portable.zip"
$BrowsersSrc = Join-Path $Root ".browsers"
$FfBin   = Join-Path $Root ".cache\ffmpeg-n8.1-latest-win64-gpl-shared-8.1\bin"

# 1. Python
if (-not (Test-Path $Py)) {
  Info "创建构建用虚拟环境 .venv-build ..."
  & py -3 -m venv $Venv
  if ($LASTEXITCODE -ne 0) { Fail "创建虚拟环境失败（先装 Python 3.10+，安装时勾选 Add to PATH）" }
}
Ok ("Python " + (& $Py -V))

# 2. 依赖
Info "安装/校验依赖（首次约 3~8 分钟）..."
& $Py -m pip install -q --upgrade pip
& $Py -m pip install -q -r requirements.txt -r deploy-extra-requirements.txt
& $Py -m pip install -q pyinstaller pywebview tzdata cloakbrowser==0.6.3
if ($LASTEXITCODE -ne 0) { Fail "依赖安装失败：检查网络或换 pip 源后重试" }
Ok "依赖就绪"

# 3. 清理
Info "清理上次构建产物..."
foreach ($p in @((Join-Path $Root "build"), $BuildIn, $Out)) {
  if (Test-Path $p) { Remove-Item $p -Recurse -Force }
}
if (Test-Path (Join-Path $Root "dola-pool.spec")) { Remove-Item (Join-Path $Root "dola-pool.spec") -Force }
foreach ($p in @((Join-Path $Root "__pycache__"), (Join-Path $Root "protocol\__pycache__"))) {
  if (Test-Path $p) { Remove-Item $p -Recurse -Force }
}
New-Item -ItemType Directory -Force $DistDir | Out-Null
Ok "清理完成"

# 4. Chromium
$env:PLAYWRIGHT_BROWSERS_PATH = $BrowsersSrc
$chromium = Get-ChildItem $BrowsersSrc -Directory -ErrorAction SilentlyContinue |
  Where-Object { $_.Name -like "chromium-*" -and $_.Name -notlike "*headless*" }
if (-not $chromium) {
  Info "下载 Chromium（约 150 MB，需要能访问 patchright 的 CDN）..."
  & $Py -m patchright install chromium
  if ($LASTEXITCODE -ne 0) { Fail "Chromium 下载失败：检查网络/代理后重试" }
}
Ok "Chromium 就绪"

# 5. PyInstaller
Info "PyInstaller 打包（约 3~6 分钟，别关窗口）..."
$addArgs = @()
foreach ($item in @("protocol;protocol", "CHANGELOG.md;.", "LICENSE;.", "README.md;.")) {
  $addArgs += @("--add-data", $item)
}

& $Py -m PyInstaller `
  --noconfirm --clean --windowed `
  --name dola-pool `
  --icon (Join-Path $Root "assets\dola-pool.ico") `
  --distpath $BuildIn `
  --workpath (Join-Path $Root "build") `
  --specpath $Root `
  @addArgs `
  --collect-all cloakbrowser `
  --collect-all playwright `
  --collect-all patchright `
  --collect-all webview `
  --collect-all tzdata `
  --exclude-module tkinter `
  --exclude-module PyQt5 `
  --exclude-module PySide2 `
  --exclude-module PySide6 `
  --exclude-module IPython `
  --exclude-module pytest `
  --hidden-import uvicorn.logging `
  --hidden-import uvicorn.loops.auto `
  --hidden-import uvicorn.loops.asyncio `
  --hidden-import uvicorn.protocols.http.auto `
  --hidden-import uvicorn.protocols.http.h11_impl `
  --hidden-import uvicorn.protocols.websockets.auto `
  --hidden-import uvicorn.protocols.websockets.websockets_impl `
  --hidden-import uvicorn.protocols.websockets.wsproto_impl `
  --hidden-import uvicorn.lifespan.on `
  --hidden-import uvicorn.lifespan.off `
  --hidden-import cv2 `
  --hidden-import PIL.Image `
  --hidden-import sqlite3 `
  --hidden-import pythonnet `
  --hidden-import clr_loader `
  --hidden-import protocol.dola_pure_api `
  --hidden-import protocol.doubao_site `
  --hidden-import cloakbrowser `
  desktop_launcher.py
if ($LASTEXITCODE -ne 0) { Fail "PyInstaller 打包失败：看上面最后 20 行报错" }

$built = Join-Path $BuildIn "dola-pool"
if (-not (Test-Path (Join-Path $built "dola-pool.exe"))) { Fail "没找到 $built\dola-pool.exe" }
Move-Item $built $Out
Remove-Item $BuildIn -Recurse -Force -ErrorAction SilentlyContinue
Ok "打包完成"

# 6. 运行期资源（exe 同级）
Info "复制 web / extensions ..."
Copy-Item (Join-Path $Root "web")        (Join-Path $Out "web")        -Recurse -Force
Copy-Item (Join-Path $Root "extensions") (Join-Path $Out "extensions") -Recurse -Force
Copy-Item (Join-Path $Root "assets")     (Join-Path $Out "assets")     -Recurse -Force
Copy-Item (Join-Path $Root "CHANGELOG.md") (Join-Path $Out "CHANGELOG.md") -Force
Copy-Item (Join-Path $Root "LICENSE")      (Join-Path $Out "LICENSE")      -Force
Copy-Item (Join-Path $Root "deploy\dola.env.example") (Join-Path $Out "dola.env.example") -Force
if (Test-Path (Join-Path $Root "README-便携版.md")) {
  Copy-Item (Join-Path $Root "README-便携版.md") (Join-Path $Out "README-便携版.md") -Force
}

# 7. Chromium
Info "复制 Chromium（约 700 MB，慢一点）..."
Copy-Item $BrowsersSrc (Join-Path $Out "browsers") -Recurse -Force
Remove-Item (Join-Path $Out "browsers\ffmpeg-1013") -Recurse -Force -ErrorAction SilentlyContinue
Get-ChildItem (Join-Path $Out "browsers") -Directory -Filter "winldd-*" -ErrorAction SilentlyContinue |
  Remove-Item -Recurse -Force -ErrorAction SilentlyContinue

# 7b. CloakBrowser 内核（15 秒工作模式用，必须内置，客户机器不能联网下载）
$CloakVer = "146.0.7680.177.5"
$CloakSrc = Join-Path $env:USERPROFILE ".cloakbrowser\chromium-$CloakVer"
if (-not (Test-Path (Join-Path $CloakSrc "chrome.exe"))) {
  Info "本机没找到 CloakBrowser 内核，尝试下载 $CloakVer ..."
  & $Py -c "from cloakbrowser.config import ensure_binary; ensure_binary()"
  if ($LASTEXITCODE -ne 0) { Fail "CloakBrowser 内核下载失败：检查网络/代理后重试" }
}
if (-not (Test-Path (Join-Path $CloakSrc "chrome.exe"))) {
  Fail "没找到 $CloakSrc\chrome.exe：15 秒工作模式需要它"
}
Info "复制 CloakBrowser 内核（约 540 MB）..."
if (Test-Path (Join-Path $Out "cloak")) { Remove-Item (Join-Path $Out "cloak") -Recurse -Force }
Copy-Item $CloakSrc (Join-Path $Out "cloak") -Recurse -Force
Ok "CloakBrowser 内核已内置"

# 8. ffmpeg / ffprobe
$ffFiles = @(
  "ffmpeg.exe", "ffprobe.exe",
  "avcodec-62.dll", "avdevice-62.dll", "avfilter-11.dll", "avformat-62.dll",
  "avutil-60.dll", "swresample-6.dll", "swscale-9.dll"
)
New-Item -ItemType Directory -Force (Join-Path $Out "bin") | Out-Null
if (-not (Test-Path $FfBin)) {
  Warn "没找到 $FfBin"
  Warn "去 https://www.gyan.dev/ffmpeg/builds/ 下 ffmpeg-release-full-shared.7z 解压到 .cache 后重跑"
  Fail "缺少 ffmpeg：H.264 转码 / 30 秒拼接 / 封面提取都会失败"
}
Info "复制 ffmpeg（含 libx264，约 200 MB）..."
foreach ($f in $ffFiles) {
  $src = Join-Path $FfBin $f
  if (-not (Test-Path $src)) { Fail "ffmpeg 包缺少 $f，重新解压 .cache\ffmpeg-n8.1-latest-win64-gpl-shared-8.1" }
  Copy-Item $src (Join-Path $Out "bin\$f") -Force
}
Ok "ffmpeg / ffprobe 已内置"

# 9. 空数据目录
foreach ($d in @("data", "data\downloads", "data\refs", "data\thumbs", "data\update", "accounts", "logs")) {
  New-Item -ItemType Directory -Force (Join-Path $Out $d) | Out-Null
}

# 10. 自检
Info "自检..."
$checks = @(
  (Join-Path $Out "dola-pool.exe"),
  (Join-Path $Out "web\index.html"),
  (Join-Path $Out "web\docs.html"),
  (Join-Path $Out "extensions\dola30\manifest.json"),
  (Join-Path $Out "_internal\protocol\js\bdms_sign_url.js"),
  (Join-Path $Out "_internal\protocol\js\bdms-sdk.js"),
  (Join-Path $Out "_internal\protocol\dola_pure_api.py"),
  (Join-Path $Out "_internal\patchright\driver\node.exe"),
  (Join-Path $Out "_internal\cloakbrowser\__init__.py"),
  (Join-Path $Out "_internal\playwright\__init__.py"),
  (Join-Path $Out "assets\dola-pool.ico"),
  (Join-Path $Out "cloak\chrome.exe"),
  (Join-Path $Out "_internal\CHANGELOG.md"),
  (Join-Path $Out "bin\ffmpeg.exe"),
  (Join-Path $Out "bin\ffprobe.exe"),
  (Join-Path $Out "dola.env.example")
)
foreach ($f in $ffFiles) { $checks += (Join-Path $Out "bin\$f") }
$missing = $checks | Where-Object { -not (Test-Path $_) }
if ($missing) {
  $missing | ForEach-Object { Warn "缺少 $_" }
  Fail "便携目录不完整"
}
if (-not (Get-ChildItem (Join-Path $Out "browsers") -Directory | Where-Object { $_.Name -like "chromium-*" })) {
  Fail "browsers 里没有 Chromium"
}
if (-not (Get-ChildItem (Join-Path $Out "browsers") -Directory | Where-Object { $_.Name -like "chromium_headless_shell-*" })) {
  Warn "没有 chromium_headless_shell：无头模式会退回有头，可忽略"
}
Ok "自检通过"

# 10b. 冻结包内真启动一次 CloakBrowser，确认 15 秒工作模式能用
Info "验证内置 CloakBrowser（真启动一次，约 10~30 秒）..."
$env:DOLA_CLOAK_SELFTEST = "1"
$env:DOLA_CLOAK_SELFTEST_ONLY = "1"
$selftestLog = Join-Path $Out "logs\cloak-selftest.log"
if (Test-Path $selftestLog) { Remove-Item $selftestLog -Force }
$proc = Start-Process (Join-Path $Out "dola-pool.exe") -PassThru -Wait
if ($proc.ExitCode -ne 0) {
  if (Test-Path $selftestLog) { Get-Content $selftestLog -Encoding UTF8 | ForEach-Object { Write-Host "    $_" } }
  Fail "CloakBrowser 自检失败：15 秒工作模式不可用"
}
if (Test-Path $selftestLog) {
  $selftestText = Get-Content $selftestLog -Encoding UTF8 -Raw
  if ($selftestText -notmatch "OK") { Fail "CloakBrowser 自检没有 OK：看 $selftestLog" }
}
Ok "CloakBrowser 自检通过"
Remove-Item Env:\DOLA_CLOAK_SELFTEST -ErrorAction SilentlyContinue
Remove-Item Env:\DOLA_CLOAK_SELFTEST_ONLY -ErrorAction SilentlyContinue

# 10c. 清掉自检/本机运行痕迹，保证发给客户的是干净包
Info "清理运行痕迹..."
foreach ($f in @("dola.env", "runtime.json")) {
  $p = Join-Path $Out $f
  if (Test-Path $p) { Remove-Item $p -Force }
}
foreach ($d in @("data", "accounts", "logs", "cloak-cache")) {
  $p = Join-Path $Out $d
  if (Test-Path $p) { Get-ChildItem $p -Force | Remove-Item -Recurse -Force -ErrorAction SilentlyContinue }
}
Ok "运行痕迹已清理"

# 11. 打 zip
$size = [math]::Round((Get-ChildItem $Out -Recurse -File | Measure-Object Length -Sum).Sum / 1MB, 0)
Ok "便携目录大小约 $size MB"

Info "压缩 zip（约 2~5 分钟）..."
if (Test-Path $Zip) { Remove-Item $Zip -Force }
& tar -a -c -f $Zip -C $DistDir "dola-pool-portable"
if ($LASTEXITCODE -ne 0 -or -not (Test-Path $Zip)) { Fail "tar 压缩失败" }
$zipSize = [math]::Round((Get-Item $Zip).Length / 1MB, 0)

Write-Host ""
Write-Host "==============================================================" -ForegroundColor Green
Write-Host "  便携版已生成" -ForegroundColor Green
Write-Host "  目录   $Out"
Write-Host "  压缩包 $Zip（$zipSize MB）"
Write-Host "  双击   $Out\dola-pool.exe"
Write-Host "==============================================================" -ForegroundColor Green
