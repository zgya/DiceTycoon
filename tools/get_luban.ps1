# 下载 Luban 到 tools/luban（已加入 .gitignore）。gen.bat 在缺少 Luban 时会自动调用本脚本。
$ErrorActionPreference = 'Stop'
$version = 'v5.2.0'
$dir = Join-Path $PSScriptRoot 'luban'
$archive = Join-Path $env:TEMP "Luban-$version.7z"
Write-Host "下载 Luban $version ..."
Invoke-WebRequest -Uri "https://github.com/focus-creative-games/luban/releases/download/$version/Luban.7z" -OutFile $archive
New-Item -ItemType Directory -Force $dir | Out-Null
# Windows 10+ 自带的 tar（libarchive）可以解压 7z
& "$env:SystemRoot\System32\tar.exe" -xf $archive -C $dir
if (-not (Test-Path (Join-Path $dir 'Luban\Luban.dll'))) { throw '解压失败：找不到 Luban.dll' }
Remove-Item $archive
Write-Host "Luban 已安装到 $dir\Luban"
