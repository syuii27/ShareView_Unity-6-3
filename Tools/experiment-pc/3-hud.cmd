@echo off
rem Opens OculusMirror and shows the performance HUD pages one after another while the headset stays awake:
rem 7 Link info, 8 Link detail (Dropped), 9 network (Total Glitches, RTT); then closes the HUD and the mirror.
setlocal
set "CLI=C:\Program Files\Meta Horizon\Support\oculus-diagnostics\OculusDebugToolCLI.exe"
if not exist "%CLI%" set "CLI=C:\Program Files\Oculus\Support\oculus-diagnostics\OculusDebugToolCLI.exe"
if not exist "%CLI%" (
    echo OculusDebugToolCLI.exe was not found under Meta Horizon or Oculus in C:\Program Files.
    pause
    exit /b 1
)
for %%I in ("%CLI%") do set "DIAG=%%~dpI"
start "" "%DIAG%OculusMirror.exe"
call :page 7 "Link info: photo the mirror window"
call :page 8 "Link detail: photo it, note Dropped"
call :page 9 "Network: photo it, note Total Glitches and RTT"
(echo perfhud set-mode 0& echo exit) | "%CLI%" >nul
taskkill /im OculusMirror.exe >nul 2>&1
echo HUD closed.
pause
exit /b 0

:page
(echo perfhud set-mode %1& echo exit) | "%CLI%" >nul
echo.
echo HUD page %1 - %~2
echo Press any key for the next page.
pause >nul
exit /b 0
