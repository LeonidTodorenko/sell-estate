param([Parameter(Mandatory)][string]$Path)
$ErrorActionPreference = 'Stop'
$state = Join-Path $env:LOCALAPPDATA 'OwnersClub\visual-emulator.json'
$record = Get-Content $state -Raw | ConvertFrom-Json
$adb = 'C:\Users\Leonid\AppData\Local\Android\Sdk\platform-tools\adb.exe'
$name = & $adb -s $record.serial emu avd name 2>$null
if ($name -notcontains 'OwnersClub_QA_API35') { throw 'Unexpected AVD.' }
$target = [IO.Path]::GetFullPath($Path)
if (Test-Path $target) { throw 'Destination exists. Choose a new filename.' }
New-Item -ItemType Directory -Force (Split-Path $target) | Out-Null
$info = [Diagnostics.ProcessStartInfo]::new($adb)
$info.Arguments = "-s $($record.serial) exec-out screencap -p"
$info.UseShellExecute = $false
$info.RedirectStandardOutput = $true
$info.CreateNoWindow = $true
$process = [Diagnostics.Process]::Start($info)
$memory = [IO.MemoryStream]::new()
$process.StandardOutput.BaseStream.CopyTo($memory)
$process.WaitForExit()
$bytes = $memory.ToArray()
if ($process.ExitCode -ne 0 -or $bytes.Length -lt 8 -or [BitConverter]::ToString($bytes,0,8) -ne '89-50-4E-47-0D-0A-1A-0A') { throw 'Invalid PNG.' }
[IO.File]::WriteAllBytes($target,$bytes)
Write-Output $target
