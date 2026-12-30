@echo off
powershell.exe -NoProfile -ExecutionPolicy Bypass -File "%~dp0host-pawroom.ps1"
if errorlevel 1 pause
