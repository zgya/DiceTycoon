# 发布热更新：把 Client/Bundles/<平台>/latest.json 指向的 YooAsset 输出复制到服务器的热更新目录（docs/HotUpdate.md）。
# 目标目录结构：<热更新根目录>/<平台>/<安装包版本>/DefaultPackage/，游戏服务器在 /hotupdate/ 下提供这些文件。
# 先传其他文件，最后传 DefaultPackage.version：客户端看到新版本号时，对应的清单和资源一定已经在了。
#
# 用法：
#   本机（默认，写到 Server\hotupdate，run-server.bat 启动的服务器直接可用）：
#     powershell -ExecutionPolicy Bypass -File tools\publish-hotupdate.ps1
#   云服务器（地址读 tools\deploy.local.json，和 deploy-server.ps1 共用，见 docs/Deploy.md）：
#     powershell -ExecutionPolicy Bypass -File tools\publish-hotupdate.ps1 -Cloud
#   也可以直接指定（RemoteRoot 是服务器上的热更新目录）：
#     powershell -ExecutionPolicy Bypass -File tools\publish-hotupdate.ps1 -SshHost root@1.2.3.4 -RemoteRoot /srv/dicetycoon/hotupdate
param(
    [string]$Platform = 'Android',
    [string]$SshHost = '',
    [string]$RemoteRoot = '',
    [string]$LocalRoot = '',
    [switch]$Cloud
)

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot

if ($Cloud) {
    $config = Join-Path $PSScriptRoot 'deploy.local.json'
    if (-not (Test-Path $config)) {
        Write-Host "没有 $config：先按 docs/Deploy.md 配置服务器地址" -ForegroundColor Red
        exit 1
    }
    $c = Get-Content $config -Raw -Encoding UTF8 | ConvertFrom-Json
    if ($SshHost -eq '') { $SshHost = $c.sshHost }
    if ($RemoteRoot -eq '') { $RemoteRoot = "$($c.remoteRoot.TrimEnd('/'))/hotupdate" }
}

$latestFile = Join-Path $root "Client\Bundles\$Platform\latest.json"
if (-not (Test-Path $latestFile)) {
    Write-Host "找不到 $latestFile：先在 Unity 里执行 Tools/HotUpdate/Build Hot Update（或打一次整包）" -ForegroundColor Red
    exit 1
}
$latest = Get-Content $latestFile -Raw -Encoding UTF8 | ConvertFrom-Json
$src = Join-Path $root "Client\Bundles\$Platform\$($latest.package)\$($latest.packageVersion)"
if (-not (Test-Path $src)) {
    Write-Host "找不到资源包目录 $src" -ForegroundColor Red
    exit 1
}

$versionFile = "$($latest.package).version"
$files = Get-ChildItem $src -File | Where-Object { $_.Name -ne $versionFile }
$version = Get-ChildItem $src -File | Where-Object { $_.Name -eq $versionFile }
if (-not $version) {
    Write-Host "资源包目录里没有 $versionFile" -ForegroundColor Red
    exit 1
}
$sub = "$Platform/$($latest.appVersion)/$($latest.package)"
$sizeMb = [math]::Round((($files | Measure-Object Length -Sum).Sum) / 1MB, 1)

Write-Host "== 发布热更新 ==" -ForegroundColor Cyan
Write-Host "  安装包版本  $($latest.appVersion)"
Write-Host "  资源版本    $($latest.packageVersion)"
Write-Host "  协议版本    $($latest.protocolVersion)（改过 ProtocolInfo.Version 时，发布后要立即部署服务器）"
Write-Host "  文件        $($files.Count + 1) 个，$sizeMb MB"

if ($SshHost -eq '') {
    if ($LocalRoot -eq '') { $LocalRoot = Join-Path $root 'Server\hotupdate' }
    $dst = Join-Path $LocalRoot ($sub -replace '/', '\')
    New-Item -ItemType Directory -Force -Path $dst | Out-Null
    foreach ($f in $files) { Copy-Item $f.FullName -Destination $dst -Force }
    Copy-Item $version.FullName -Destination $dst -Force
    Write-Host "已发布到 $dst" -ForegroundColor Green
}
else {
    if ($RemoteRoot -eq '') {
        Write-Host '使用 -SshHost 时必须指定 -RemoteRoot（服务器上的热更新根目录）' -ForegroundColor Red
        exit 1
    }
    $dst = "$($RemoteRoot.TrimEnd('/'))/$sub"
    ssh $SshHost "mkdir -p '$dst'"
    if ($LASTEXITCODE -ne 0) { exit 1 }
    # 文件名带哈希，已经存在的不会变；这里全部重传，简单可靠
    scp -q ($files | ForEach-Object { $_.FullName }) "${SshHost}:$dst/"
    if ($LASTEXITCODE -ne 0) { exit 1 }
    scp -q $version.FullName "${SshHost}:$dst/"
    if ($LASTEXITCODE -ne 0) { exit 1 }
    ssh $SshHost "chmod -R a+rX '$($RemoteRoot.TrimEnd('/'))'"
    Write-Host "已发布到 ${SshHost}:$dst" -ForegroundColor Green
}
Write-Host "客户端下次启动时会检查到资源版本 $($latest.packageVersion)。"
