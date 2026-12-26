@echo off
cd /d "%~dp0"
call build.cmd || (pause & exit /b 1)
powershell.exe -NoProfile -ExecutionPolicy Bypass -File "%~dp0setup\install.ps1"
pause
