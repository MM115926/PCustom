@echo off
rem Builds artifacts\release\PCustomSetup.exe (full edition). Extra arguments go to the script, e.g. -Version 1.0.2.0
cd /d "%~dp0"
powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0scripts\build-installer.ps1" %*
if errorlevel 1 (
    echo.
    echo No se pudo crear el instalador.
) else (
    echo.
    echo Listo: %~dp0artifacts\release\PCustomSetup.exe
)
pause
