@echo off
rem Opens NOVA. If it is already open, this brings its cockpit back.
cd /d "%~dp0"
if exist "%LOCALAPPDATA%\Microsoft\dotnet\dotnet.exe" set "DOTNET_ROOT=%LOCALAPPDATA%\Microsoft\dotnet"
if not exist "dist\v2\NovaSpatial.exe" (echo NOVA is not built yet. Run setup.ps1 first. & pause & exit /b 1)
tasklist /fi "imagename eq Nova.exe" | find /i "Nova.exe" >nul && "dist\app\nova-cli.exe" quit >nul
start "" "dist\v2\NovaSpatial.exe"
