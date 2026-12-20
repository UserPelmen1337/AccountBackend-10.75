@echo off
title MadOut 10.75 account server
cd /d "%~dp0"

rem Normal log level. For full logs of every request change "normal" to "all" (or set BACKEND_VERBOSE=1 for the older log mode).
if not defined BACKEND_LOG set BACKEND_LOG=normal

rem 1) Published build (created by: dotnet publish src/AccountBackend -c Release -r win-x64 --self-contained true -o publish)
if exist "publish\AccountBackend.exe" (
    echo Starting published build from "publish" ...
    pushd publish
    AccountBackend.exe
    popd
    goto :stopped
)

rem 2) Build and run from source (needs .NET 8 SDK or newer). Debug build is used on purpose: the database lives in bin\Debug\net8.0\data
where dotnet >nul 2>nul
if errorlevel 1 (
    echo.
    echo [ERROR] "dotnet" was not found. Install .NET 8 SDK: https://dotnet.microsoft.com/en-us/download/dotnet/8.0
    echo.
    pause
    exit /b 1
)

echo Starting from source (first start builds the project, this takes a moment) ...
echo The server log is also saved to server-new.log
powershell -NoProfile -ExecutionPolicy Bypass -Command "dotnet run --project src/AccountBackend 2>&1 | Tee-Object -FilePath server-new.log"

:stopped
echo.
echo Server stopped. If it failed to start, read the error above.
pause
