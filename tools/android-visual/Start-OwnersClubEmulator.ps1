$ErrorActionPreference = 'Stop'
$sdk = 'C:\Users\Leonid\AppData\Local\Android\Sdk'
$adb = "$sdk\platform-tools\adb.exe"
$emu = "$sdk\emulator\emulator.exe"
$env:ANDROID_AVD_HOME = 'C:\Users\Leonid\.android\ownersclub-avd'
$state = Join-Path $env:LOCALAPPDATA 'OwnersClub\visual-emulator.json'
if (Test-Path $state) { throw "State exists: $state. Check the recorded emulator first." }
if ((& $emu -list-avds) -notcontains 'OwnersClub_QA_API35') { throw 'OwnersClub AVD is missing.' }
if (Get-NetTCPConnection -State Listen -ErrorAction SilentlyContinue | Where-Object LocalPort -in 5560,5561) { throw 'Emulator ports occupied.' }
New-Item -ItemType Directory -Force (Split-Path $state) | Out-Null
$process = Start-Process -FilePath $emu -ArgumentList @('-avd','OwnersClub_QA_API35','-port','5560','-no-window','-no-audio','-no-boot-anim','-no-snapshot','-gpu','swiftshader') -WindowStyle Hidden -PassThru
@{ pid = $process.Id; serial = 'emulator-5560'; avd = 'OwnersClub_QA_API35'; started = $process.StartTime.ToUniversalTime().ToString('o') } | ConvertTo-Json | Set-Content -Encoding utf8 $state
for ($i = 0; $i -lt 120; $i++) {
    if ($process.HasExited) { throw "Emulator exited. Inspect state $state." }
    $boot = & $adb -s emulator-5560 shell getprop sys.boot_completed 2>$null
    if ($boot -eq '1') { Write-Output 'OwnersClub emulator ready: emulator-5560'; exit 0 }
    Start-Sleep -Seconds 3
}
throw "Boot timed out. Use Stop-OwnersClubEmulator.ps1 to stop the recorded process."
