# 部署游戏服务器到云服务器（docs/Deploy.md）：
#   本机 dotnet publish → 打包（产物 + Dockerfile）→ scp 上传 → 服务器上 docker build 并替换容器 → 健康检查。
# 服务器地址读 tools\deploy.local.json（不进 git，每台电脑自己配置），也可以用参数覆盖。
# 用法：
#   powershell -ExecutionPolicy Bypass -File tools\deploy-server.ps1
#   powershell -ExecutionPolicy Bypass -File tools\deploy-server.ps1 -SkipTests      # 跳过 dotnet test
# 注意：替换容器时正在进行的对局会中断（玩家重连后会被告知对局不存在），尽量在没人玩时部署。
param(
    [string]$SshHost = '',
    [string]$RemoteRoot = '',
    [switch]$SkipTests
)

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
Set-Location $root

$config = Join-Path $PSScriptRoot 'deploy.local.json'
if (Test-Path $config) {
    $c = Get-Content $config -Raw -Encoding UTF8 | ConvertFrom-Json
    if ($SshHost -eq '') { $SshHost = $c.sshHost }
    if ($RemoteRoot -eq '') { $RemoteRoot = $c.remoteRoot }
}
if ($SshHost -eq '') {
    Write-Host "没有服务器地址：创建 tools\deploy.local.json（见 docs/Deploy.md），或者传 -SshHost root@<IP>" -ForegroundColor Red
    exit 1
}
if ($RemoteRoot -eq '') { $RemoteRoot = '/srv/dicetycoon' }
$tag = Get-Date -Format 'yyyyMMdd-HHmmss'

Write-Host "== 部署 $tag 到 ${SshHost}:$RemoteRoot ==" -ForegroundColor Cyan

if (-not $SkipTests) {
    Write-Host '== 运行测试 ==' -ForegroundColor Cyan
    dotnet test -nologo -v q
    if ($LASTEXITCODE -ne 0) { Write-Host '测试失败，停止部署' -ForegroundColor Red; exit 1 }
}

Write-Host '== 发布 ==' -ForegroundColor Cyan
$stage = Join-Path $root "artifacts\deploy\$tag"
$app = Join-Path $stage 'app'
dotnet publish Server -c Release -r linux-x64 --self-contained false -o $app -nologo -v q
if ($LASTEXITCODE -ne 0) { exit 1 }
# 本机开发用的数据库、日志、热更新文件不要带上去
Get-ChildItem $app -Include '*.db', '*.db-shm', '*.db-wal' -Recurse | Remove-Item -Force
foreach ($d in 'logs', 'hotupdate') { $p = Join-Path $app $d; if (Test-Path $p) { Remove-Item $p -Recurse -Force } }
Copy-Item (Join-Path $root 'Server\Dockerfile') $stage

$tarball = Join-Path $root "artifacts\deploy\$tag.tar.gz"
# 固定用 Windows 自带的 bsdtar：从 Git Bash 启动时 PATH 里先找到的是 GNU tar，它会把 "D:" 当成远程主机
& "$env:SystemRoot\System32\tar.exe" -czf $tarball -C $stage Dockerfile app
if ($LASTEXITCODE -ne 0) { exit 1 }
$sizeMb = [math]::Round((Get-Item $tarball).Length / 1MB, 1)
Write-Host "  包大小 $sizeMb MB"

Write-Host '== 上传 ==' -ForegroundColor Cyan
ssh $SshHost "mkdir -p '$RemoteRoot/releases'"
if ($LASTEXITCODE -ne 0) { exit 1 }
scp -q $tarball "${SshHost}:$RemoteRoot/releases/$tag.tar.gz"
if ($LASTEXITCODE -ne 0) { exit 1 }
scp -q (Join-Path $PSScriptRoot 'server\remote-deploy.sh') "${SshHost}:$RemoteRoot/remote-deploy.sh"
if ($LASTEXITCODE -ne 0) { exit 1 }

Write-Host '== 服务器上构建并启动 ==' -ForegroundColor Cyan
# Windows 上的换行可能是 CRLF，先转成 LF 再执行
ssh $SshHost "sed -i 's/\r$//' '$RemoteRoot/remote-deploy.sh' && bash '$RemoteRoot/remote-deploy.sh' '$RemoteRoot' '$tag'"
if ($LASTEXITCODE -ne 0) { Write-Host '部署失败（旧容器已被替换，可用上一个版本重新部署，见 docs/Deploy.md）' -ForegroundColor Red; exit 1 }

Remove-Item $stage -Recurse -Force
Get-ChildItem (Join-Path $root 'artifacts\deploy') -Filter '*.tar.gz' | Sort-Object LastWriteTime -Descending | Select-Object -Skip 3 | Remove-Item -Force

$hostOnly = ($SshHost -split '@')[-1]
Write-Host "部署完成：ws://${hostOnly}:5294/ws" -ForegroundColor Green
