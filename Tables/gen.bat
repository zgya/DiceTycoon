@echo off
rem 由 Excel 生成配表代码和数据：Tables\Datas\*.xlsx -^> Shared\Config（C# 代码）+ Shared\Data（二进制数据）
rem 生成的代码禁止手改。
setlocal
cd /d "%~dp0"
set "LUBAN=%~dp0..\tools\luban\Luban\Luban.dll"
if not exist "%LUBAN%" (
    powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0..\tools\get_luban.ps1" || exit /b 1
)
dotnet "%LUBAN%" -t all -c cs-bin -d bin --conf luban.conf ^
    -x outputCodeDir=..\Shared\Config ^
    -x outputDataDir=..\Shared\Data ^
    -x bin.fileExt=bytes
if errorlevel 1 (
    echo [gen] 生成失败，请查看上面的错误信息
    exit /b 1
)
rem 规则测试用的固定配表：Tables\TestDatas\*.xlsx -^> Shared.Tests\TestData（只生成数据，与正式数据共用 schema）
dotnet "%LUBAN%" -t all -d bin --conf luban_test.conf ^
    -x outputDataDir=..\Shared.Tests\TestData ^
    -x bin.fileExt=bytes
if errorlevel 1 (
    echo [gen] 测试配表生成失败，请查看上面的错误信息
    exit /b 1
)
echo [gen] 完成
