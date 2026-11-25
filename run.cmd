@echo off
rem Double-click this file (or run "run.cmd -Mock") to start VaultShare on Windows.
powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0run.ps1" %*
if errorlevel 1 pause
