# 出热更新包（命令行调用 Unity batchmode，不用打开编辑器），可选直接发布到云服务器。详见 docs/UpdateGuide.md。
# 用法：
#   powershell -ExecutionPolicy Bypass -File tools\build-hotupdate.ps1             # 只打包，输出到 Client\Bundles\Android\
#   powershell -ExecutionPolicy Bypass -File tools\build-hotupdate.ps1 -Publish    # 打包后发布到云服务器（tools\deploy.local.json）
#   powershell -ExecutionPolicy Bypass -File tools\build-hotupdate.ps1 -PublishLocal  # 打包后发布到本机 Server\hotupdate\
# Unity 路径默认 D:\Unity\editor\2022.3.62f3c1\Editor\Unity.exe，可在 deploy.local.json 里用 "unityPath" 指定。
# 必须先关闭打开了 Client 工程的 Unity 编辑器（或者直接用编辑器菜单 Tools/HotUpdate/Build Hot Update）。
param(
    [switch]$Publish,
    [switch]$PublishLocal
)

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
Set-Location $root

$unity = 'D:\Unity\editor\2022.3.62f3c1\Editor\Unity.exe'
$config = Join-Path $PSScriptRoot 'deploy.local.json'
if (Test-Path $config) {
    $c = Get-Content $config -Raw -Encoding UTF8 | ConvertFrom-Json
    if ($c.unityPath) { $unity = $c.unityPath }
}
if (-not (Test-Path $unity)) {
    Write-Host "找不到 Unity：$unity。在 tools\deploy.local.json 里加 `"unityPath`": `"...\\Unity.exe`"" -ForegroundColor Red
    exit 1
}

# 编辑器开着这个工程时 batchmode 打不开
$lock = Join-Path $root 'Client\Temp\UnityLockfile'
if (Test-Path $lock) {
    try { [IO.File]::Open($lock, 'Open', 'ReadWrite', 'None').Close() }
    catch {
        Write-Host 'Unity 编辑器正开着 Client 工程：先关闭它，或者在编辑器里用菜单 Tools/HotUpdate/Build Hot Update' -ForegroundColor Red
        exit 1
    }
}

$log = Join-Path $root 'Client\Logs\hotupdate-build.log'
Write-Host '== 出热更新包（Unity batchmode，大约 2-3 分钟）==' -ForegroundColor Cyan
$p = Start-Process -FilePath $unity -Wait -PassThru -NoNewWindow -ArgumentList @(
    '-batchmode', '-quit', '-nographics',
    '-projectPath', "`"$(Join-Path $root 'Client')`"",
    '-buildTarget', 'Android',
    '-executeMethod', 'DiceTycoon.Client.Editor.HotUpdateBuilder.BuildHotUpdateBatch',
    '-logFile', "`"$log`"")
$lines = Get-Content $log -Encoding UTF8 | Where-Object { $_ -match '^\[HotUpdate\]|BuildFailedException|error CS|Missing (Type|Method|Field|AOT)' }
$lines | ForEach-Object { Write-Host "  $_" }
if ($p.ExitCode -ne 0) {
    Write-Host "打包失败，完整日志：$log" -ForegroundColor Red
    exit 1
}

if ($Publish) {
    & powershell -NoProfile -ExecutionPolicy Bypass -File (Join-Path $PSScriptRoot 'publish-hotupdate.ps1') -Cloud
    if ($LASTEXITCODE -ne 0) { exit 1 }
}
elseif ($PublishLocal) {
    & powershell -NoProfile -ExecutionPolicy Bypass -File (Join-Path $PSScriptRoot 'publish-hotupdate.ps1')
    if ($LASTEXITCODE -ne 0) { exit 1 }
}
else {
    Write-Host '已打包，还没发布。发布到云服务器：tools\publish-hotupdate.ps1 -Cloud' -ForegroundColor Yellow
}
