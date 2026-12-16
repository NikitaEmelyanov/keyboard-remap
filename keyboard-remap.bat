@echo off
setlocal

:: Keyboard Remap Daemon launcher. No admin rights required.
set "EXE_PATH=%~dp0KeyboardRemap.exe"

if not exist "%EXE_PATH%" (
    echo ERROR: KeyboardRemap.exe not found next to this script.
    pause
    exit /b 1
)

start "Keyboard Remap" "%EXE_PATH%"
exit /b 0