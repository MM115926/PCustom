@echo off
rem Builds artifacts\release\PCustomSetup-Lite.exe: PCustom without Claude Code and crypto.
rem Extra arguments go to the script, e.g. -Version 1.0.2.0
cd /d "%~dp0"
powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0scripts\build-installer.ps1" -Lite %*
if errorlevel 1 (
    echo.
    echo No se pudo crear el instalador.
) else (
    echo.
    echo Listo: %~dp0artifacts\release\PCustomSetup-Lite.exe
)
pause
