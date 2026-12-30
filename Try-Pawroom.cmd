@echo off
powershell.exe -NoProfile -ExecutionPolicy Bypass -File "%~dp0try-pawroom.ps1" %*
if errorlevel 1 pause
