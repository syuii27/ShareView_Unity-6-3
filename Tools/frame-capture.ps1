# Records Oculus runtime telemetry and nvidia-smi samples for as long as the measured process runs.
# Waits for the process to start, captures until it exits, then writes telemetry_<time>.json,
# nvsmi_<time>.csv and asw_<time>.txt (the runtime's ASW mode at the start and the end) to OutDir.
# Analyse them with Tools/frame-report.py.
# Run: powershell -ExecutionPolicy Bypass -File Tools/frame-capture.ps1 -OutDir <dir> [-Process ShareView]
# ASCII only: Windows PowerShell 5.1 misreads UTF-8 scripts without a BOM.
param(
    [Parameter(Mandatory = $true)][string]$OutDir,
    [string]$Process = 'ShareView',
    [int]$WaitMinutes = 30,
    [string]$Cli = 'C:\Program Files\Meta Horizon\Support\oculus-diagnostics\OculusDebugToolCLI.exe'
)
$ErrorActionPreference = 'Stop'

if (-not (Test-Path $Cli)) { throw "OculusDebugToolCLI not found: $Cli" }
New-Item -ItemType Directory -Force $OutDir | Out-Null
$OutDir = (Resolve-Path $OutDir).Path
# Untested: how the CLI's text command treats spaces in the file name.
if ($OutDir -match ' ') { throw "OutDir must not contain spaces: $OutDir" }

Write-Output "Waiting up to $WaitMinutes min for $Process to start..."
$deadline = (Get-Date).AddMinutes($WaitMinutes)
$target = $null
while (-not $target) {
    $target = Get-Process -Name $Process -ErrorAction SilentlyContinue | Select-Object -First 1
    if (-not $target) {
        if ((Get-Date) -gt $deadline) { throw "$Process did not start within $WaitMinutes min" }
        Start-Sleep -Milliseconds 500
    }
}

$stamp = Get-Date -Format 'yyyyMMdd_HHmmss'
$telemetry = Join-Path $OutDir "telemetry_$stamp.json"
$nvsmi = Join-Path $OutDir "nvsmi_$stamp.csv"
$aswFile = Join-Path $OutDir "asw_$stamp.txt"

$nv = Start-Process -FilePath 'nvidia-smi' -NoNewWindow -PassThru -RedirectStandardOutput $nvsmi -ArgumentList @(
    '--query-gpu=timestamp,utilization.gpu,clocks.gr,clocks.mem,power.draw,pstate,temperature.gpu',
    '--format=csv', '-lms', '100')

$psi = New-Object System.Diagnostics.ProcessStartInfo $Cli
$psi.UseShellExecute = $false
$psi.RedirectStandardInput = $true
$psi.RedirectStandardOutput = $true
# The CLI's stdin writer takes the console input encoding; under a UTF-8 console its byte order mark makes the
# first command invalid, so start the CLI with a BOM-less encoding and restore the console's afterwards.
$prevInput = [Console]::InputEncoding
[Console]::InputEncoding = New-Object System.Text.UTF8Encoding $false
try { $cliProc = [System.Diagnostics.Process]::Start($psi) } finally { [Console]::InputEncoding = $prevInput }
$cliProc.StandardInput.WriteLine("telemetry begin-capturing $telemetry")
# Telemetry does not record ASW, so ask the runtime for its mode at both ends of the capture.
$cliProc.StandardInput.WriteLine('server: asw.Mode')
$cliProc.StandardInput.Flush()
Write-Output "$(Get-Date -Format T) capturing while $Process (pid $($target.Id)) runs"

$target.WaitForExit()
Write-Output "$(Get-Date -Format T) $Process exited, stopping"
$cliProc.StandardInput.WriteLine('server: asw.Mode')
$cliProc.StandardInput.WriteLine('telemetry end-capturing')
$cliProc.StandardInput.WriteLine('exit')
$cliProc.StandardInput.Close()
$cliOut = $cliProc.StandardOutput.ReadToEnd()
$cliProc.WaitForExit()
Stop-Process -Id $nv.Id -ErrorAction SilentlyContinue

# The CLI echoes each command as '=> <command>' and prints its answer on the next line.
$asw = @([regex]::Matches($cliOut, '=> server: asw\.Mode\r?\n([^\r\n]*)') | ForEach-Object { $_.Groups[1].Value.Trim() })
$aswLine = 'start=' + $(if ($asw.Count -gt 0) { $asw[0] } else { 'unknown' }) + ' end=' + $(if ($asw.Count -gt 1) { $asw[1] } else { 'unknown' })
Set-Content -Path $aswFile -Value $aswLine -Encoding ascii
Write-Output "ASW mode $aswLine"

if (-not (Test-Path $telemetry)) { Write-Output $cliOut; throw "telemetry file was not written: $telemetry" }
Write-Output $telemetry
Write-Output $nvsmi
Write-Output $aswFile
