@echo off
powershell.exe -NoProfile -ExecutionPolicy RemoteSigned -File "%~dp0dev.ps1" %*
exit /b %errorlevel%
