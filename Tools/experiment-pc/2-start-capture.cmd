@echo off
rem Starts Tools/frame-capture.ps1 from this folder; it waits for ShareView.exe, records until it exits and
rem writes to the capture folder beside this file. The folder path must not contain spaces.
setlocal
set "CLI=C:\Program Files\Meta Horizon\Support\oculus-diagnostics\OculusDebugToolCLI.exe"
if not exist "%CLI%" set "CLI=C:\Program Files\Oculus\Support\oculus-diagnostics\OculusDebugToolCLI.exe"
if not exist "%CLI%" (
    echo OculusDebugToolCLI.exe was not found under Meta Horizon or Oculus in C:\Program Files.
    pause
    exit /b 1
)
powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0frame-capture.ps1" -OutDir "%~dp0capture" -Cli "%CLI%"
echo.
echo Valid only if a line above reads: ASW mode start=off end=off
pause
