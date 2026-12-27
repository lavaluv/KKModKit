@echo off
setlocal
powershell.exe -NoProfile -ExecutionPolicy Bypass -File "%~dp0scripts\sandbox.ps1" %*
exit /b %errorlevel%
