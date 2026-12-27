@echo off
setlocal
powershell.exe -NoProfile -ExecutionPolicy Bypass -File "%~dp0scripts\decompile.ps1" %*
exit /b %errorlevel%
