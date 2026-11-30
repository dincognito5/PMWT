@echo off
rem Removes PMWT installed by the setup. Your watches, measurements and settings in
rem %LOCALAPPDATA%\PMWT are kept. The script copies itself to %TEMP% first, so it can delete
rem itself and the folder it was started from. PMWT_SHORTCUT_DIR / PMWT_REGISTRY_KEY / PMWT_NO_REGISTRY /
rem PMWT_QUIET are for testing.
setlocal EnableExtensions
title Uninstall PMWT
if /I not "%~1"=="/run" (
    copy /Y "%~f0" "%TEMP%\pmwt-uninstall.cmd" >nul
    start "Uninstall PMWT" cmd /c ""%TEMP%\pmwt-uninstall.cmd" /run "%~dp0.""
    exit /b 0
)
set "DEST=%~f2"
set "MENU=%APPDATA%\Microsoft\Windows\Start Menu\Programs"
for /f "usebackq delims=" %%d in (`powershell -NoProfile -Command "[Environment]::GetFolderPath('Desktop')"`) do set "DESKTOP=%%d"
if defined PMWT_SHORTCUT_DIR (
    set "MENU=%PMWT_SHORTCUT_DIR%"
    set "DESKTOP=%PMWT_SHORTCUT_DIR%"
)

if not exist "%DEST%\PMWT.exe" (
    echo PMWT was not found in "%DEST%".
    if not defined PMWT_QUIET pause
    exit /b 1
)
echo This removes PMWT from:
echo   %DEST%
echo Your watches, measurements and settings in %LOCALAPPDATA%\PMWT are kept.
echo.
if not defined PMWT_QUIET (
    choice /M "Remove PMWT"
    if errorlevel 2 exit /b 0
)

:running
tasklist /FI "IMAGENAME eq PMWT.exe" 2>nul | find /I "PMWT.exe" >nul
if not errorlevel 1 (
    echo PMWT is running. Close it, then press a key to continue.
    pause >nul
    goto running
)

del /Q "%MENU%\PMWT.lnk" "%MENU%\PMWT Manual.lnk" "%DESKTOP%\PMWT.lnk" 2>nul
set "KEY=HKCU\Software\Microsoft\Windows\CurrentVersion\Uninstall\PMWT"
if defined PMWT_REGISTRY_KEY set "KEY=%PMWT_REGISTRY_KEY%"
if not defined PMWT_NO_REGISTRY reg delete "%KEY%" /f >nul 2>nul
rem Only PMWT's own files: the folder was chosen by the user and may hold other things.
for %%f in (PMWT.exe QuestPDF.Fonts.Lato.br PMWT-Manual.pdf version.txt LICENSE.md uninstall.cmd) do del /F /Q "%DEST%\%%f" 2>nul
rmdir "%DEST%" 2>nul
if exist "%DEST%\PMWT.exe" (
    echo PMWT.exe could not be removed from "%DEST%". Delete it by hand.
) else if exist "%DEST%" (
    echo PMWT has been removed. Other files in "%DEST%" were left in place.
) else (
    echo PMWT has been removed.
)
if not defined PMWT_QUIET timeout /t 5 >nul 2>&1
(goto) 2>nul & del "%~f0"
