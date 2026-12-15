@echo off
chcp 65001 >nul
setlocal
rem 本机启动服务器，监听 0.0.0.0，手机可以通过局域网连接：ws://<本机局域网IP>:<端口>/ws
rem 用法：run-server.bat [端口]，默认 5294。数据库 Server\dicetycoon.db，日志 Server\logs\
set PORT=%~1
if "%PORT%"=="" set PORT=5294

cd /d "%~dp0Server"
echo 正在编译服务器（Release）...
dotnet build -c Release -v q -nologo
if errorlevel 1 (
    echo 编译失败
    pause
    exit /b 1
)

echo.
echo 本机 IPv4 地址（手机和电脑要在同一个 Wi-Fi）：
ipconfig | findstr /c:"IPv4"
echo.
echo 服务器地址：ws://^<上面的IP^>:%PORT%/ws    浏览器检查：http://^<IP^>:%PORT%/
echo 按 Ctrl+C 停止
echo.
dotnet run -c Release --no-build --no-launch-profile -- --urls http://0.0.0.0:%PORT%
