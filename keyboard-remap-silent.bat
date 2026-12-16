@echo off
setlocal

:: Silent launcher for Windows Startup folder.
set "EXE_PATH=%~dp0KeyboardRemap.exe"

if exist "%EXE_PATH%" start "" /min "%EXE_PATH%"
exit /b 0