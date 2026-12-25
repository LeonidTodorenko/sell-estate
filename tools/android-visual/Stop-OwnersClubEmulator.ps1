$ErrorActionPreference = 'Stop'
$state = Join-Path $env:LOCALAPPDATA 'OwnersClub\visual-emulator.json'
if (!(Test-Path $state)) { throw 'No recorded OwnersClub emulator.' }
$record = Get-Content $state -Raw | ConvertFrom-Json
$process = Get-Process -Id $record.pid -ErrorAction SilentlyContinue
if (!$process) { Remove-Item $state; Write-Output 'Recorded process already stopped.'; exit 0 }
if ($process.StartTime.ToUniversalTime().Ticks -ne ([datetime]$record.started).ToUniversalTime().Ticks -or $process.ProcessName -notmatch 'emulator|qemu') { throw 'Process identity changed. Inspect state manually.' }
$adb = 'C:\Users\Leonid\AppData\Local\Android\Sdk\platform-tools\adb.exe'
$name = & $adb -s $record.serial emu avd name 2>$null
if ($name -contains 'OwnersClub_QA_API35') {
    & $adb -s $record.serial emu kill
    if (!$process.WaitForExit(15000)) { throw 'Emulator is still running; inspect recorded process.' }
} else { throw 'AVD identity unavailable. Inspect recorded process before stopping.' }
Remove-Item $state
