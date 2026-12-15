# 联网回归测试：启动本地服务器（临时数据库、加速参数），用 BotClient 跑 4 个场景，然后关闭服务器。
# 用法：powershell -ExecutionPolicy Bypass -File tools\regression.ps1 [-Port 5299] [-Games 30]
# 服务器参数通过 --Server:Settings:* 覆盖：补位等待 3 秒、AI 思考 10–30 ms、表现预算 ×0、放宽限流（机器人不等待思考时间）。
param(
    [int]$Port = 5299,
    [int]$Games = 30,
    [int]$SmallGames = 10
)

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
Set-Location $root

Write-Host '== 编译 ==' -ForegroundColor Cyan
dotnet build DiceTycoon.sln -m:1 -v q -nologo
if ($LASTEXITCODE -ne 0) { exit 1 }

$tmp = Join-Path ([IO.Path]::GetTempPath()) ("dicetycoon-regression-" + [Guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $tmp | Out-Null
$db = Join-Path $tmp 'regression.db'
$log = Join-Path $tmp 'server-.log'
$serverDll = Join-Path $root 'artifacts\bin\Server\debug\Server.dll'
$botDll = Join-Path $root 'artifacts\bin\BotClient\debug\BotClient.dll'

$serverArgs = @(
    "`"$serverDll`"",
    "--urls", "http://127.0.0.1:$Port",
    "--environment", "Development",
    "--contentRoot", "`"$(Join-Path $root 'Server')`"",
    "--ConnectionStrings:Db=`"Data Source=$db`"",
    "--Server:LogFile=`"$log`"",
    "--Serilog:MinimumLevel:Default=Information",
    "--Server:Settings:MatchFillTimeout=00:00:03",
    "--Server:Settings:ThinkDelayMinMs=10",
    "--Server:Settings:ThinkDelayMaxMs=30",
    "--Server:Settings:AnimBudgetScale=0",
    "--Server:Settings:MaxMsgPerSec=1000"
)

Write-Host "== 启动服务器 127.0.0.1:$Port（数据和日志在 $tmp）==" -ForegroundColor Cyan
$server = Start-Process dotnet -ArgumentList $serverArgs -PassThru -WindowStyle Hidden `
    -RedirectStandardOutput (Join-Path $tmp 'stdout.txt') -RedirectStandardError (Join-Path $tmp 'stderr.txt')

$results = @()
try {
    $ready = $false
    for ($i = 0; $i -lt 60; $i++) {
        try { Invoke-WebRequest "http://127.0.0.1:$Port/" -UseBasicParsing -TimeoutSec 2 | Out-Null; $ready = $true; break } catch { Start-Sleep -Milliseconds 500 }
    }
    if (-not $ready) { throw '服务器 30 秒内没有启动，见 ' + $tmp }

    $scenarios = @(
        @{ Name = "3 个机器人 × $Games 局（10% 断线重连）"; Args = @('--count', '3', '--games', "$Games", '--disconnect-rate', '0.1', '--prefix', 'trio') },
        @{ Name = "1 个机器人 × $SmallGames 局（AI 补 2 人）"; Args = @('--count', '1', '--games', "$SmallGames", '--prefix', 'solo') },
        @{ Name = "2 个机器人 × $SmallGames 局（AI 补 1 人）"; Args = @('--count', '2', '--games', "$SmallGames", '--prefix', 'duo') },
        @{ Name = '30 个机器人同时排队 × 1 局（应分成 10 局）'; Args = @('--count', '30', '--games', '1', '--prefix', 'crowd') }
    )
    foreach ($s in $scenarios) {
        Write-Host ''
        Write-Host "== $($s.Name) ==" -ForegroundColor Cyan
        $botArgs = @($botDll, '--server', "ws://127.0.0.1:$Port/ws", '--think-ms', '0', '--stall-sec', '30') + $s.Args
        & dotnet @botArgs
        $results += [pscustomobject]@{ Scenario = $s.Name; Passed = ($LASTEXITCODE -eq 0) }
    }
}
finally {
    Stop-Process -Id $server.Id -Force -ErrorAction SilentlyContinue
}

$errors = Get-ChildItem $tmp -Filter 'server-*.log' | Select-String -Pattern '\[(ERR|FTL)\]'
Write-Host ''
Write-Host '== 汇总 ==' -ForegroundColor Cyan
$results | Format-Table -AutoSize
Write-Host "服务器日志错误：$(@($errors).Count) 条（日志在 $tmp）"
if (@($errors).Count -gt 0) { $errors | Select-Object -First 10 | ForEach-Object { Write-Host "  $($_.Line)" } }

if ((@($results | Where-Object { -not $_.Passed }).Count -eq 0) -and (@($errors).Count -eq 0)) {
    Write-Host '回归测试：通过' -ForegroundColor Green
    exit 0
}
Write-Host '回归测试：失败' -ForegroundColor Red
exit 1
