@echo off
rem Run by the self-extracting setup from the folder it unpacked to: opens the setup window (install.ps1),
rem which asks where to install and does the work. The setup waits for it before cleaning up.
powershell.exe -NoProfile -ExecutionPolicy Bypass -WindowStyle Hidden -File "%~dp0install.ps1"
exit /b %errorlevel%
