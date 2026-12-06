@echo off
rem Turns the runtime's ASW off and prints the mode; the last line should read off.
rem ASW can return to auto after the headset sleeps or reconnects, so run this before every measurement.
setlocal
set "CLI=C:\Program Files\Meta Horizon\Support\oculus-diagnostics\OculusDebugToolCLI.exe"
if not exist "%CLI%" set "CLI=C:\Program Files\Oculus\Support\oculus-diagnostics\OculusDebugToolCLI.exe"
if not exist "%CLI%" (
    echo OculusDebugToolCLI.exe was not found under Meta Horizon or Oculus in C:\Program Files.
    pause
    exit /b 1
)
(echo server: asw.Off& echo server: asw.Mode& echo exit) | "%CLI%"
echo.
echo The answer under "server: asw.Mode" above should be: off
pause
