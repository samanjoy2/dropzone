# Installs, updates and uninstalls Dropzone for real, and checks what each step leaves behind.
# Meant for the throwaway computers that GitHub provides: it uses the current account's own folders and settings.
param([string]$Version = '1.0.0')
$ErrorActionPreference = 'Stop'
if (-not $env:CI) { throw 'This test changes the current account. It only runs on GitHub.' }
$setup = Join-Path (Split-Path $PSScriptRoot) "dist\Dropzone-$Version-setup.exe"
$dir = "$env:LOCALAPPDATA\Programs\Dropzone"; $exe = "$dir\Dropzone.exe"; $data = "$env:LOCALAPPDATA\Dropzone"
$menu = "$env:APPDATA\Microsoft\Windows\Start Menu\Programs\Dropzone.lnk"
$key = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Uninstall\Dropzone'
$run = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Run'
$script:failed = 0
function Check($ok, $what) { if ($ok) { "  ok   $what" } else { " FAIL  $what"; $script:failed++ } }
function Running { @(Get-Process Dropzone -ErrorAction SilentlyContinue) }

$t = [Diagnostics.Stopwatch]::StartNew()
$p = Start-Process $setup /S -Wait -PassThru
Check ($p.ExitCode -eq 0 -and (Test-Path $exe)) "installs without administrator rights ($([int]$t.Elapsed.TotalSeconds) s)"
Check (Test-Path $menu) 'Start menu entry'
$entry = Get-ItemProperty $key
Check ($entry.DisplayVersion -eq $Version -and $entry.EstimatedSize -gt 50000) "listed in Installed apps ($([int]($entry.EstimatedSize / 1KB)) MB)"

$app = Start-Process $exe -PassThru; $null = $app.Handle; Start-Sleep 4
Check (-not $app.HasExited) "starts ($([int]($app.PrivateMemorySize64 / 1MB)) MB of memory)"
if (-not (Test-Path $run)) { New-Item $run | Out-Null }
Set-ItemProperty $run Dropzone "`"$exe`" --background"
Set-Content "$dir\my file.txt" 'not ours'

$p = Start-Process $setup /S -Wait -PassThru
Check ($p.ExitCode -eq 0 -and $app.HasExited -and (Test-Path $exe)) 'updates while running'
Check ($app.ExitCode -eq 0) ('the running copy closed cleanly ({0:X8})' -f $app.ExitCode)
Check ((Test-Path "$data\state.json") -and (Get-ItemProperty $run).Dropzone) 'shelves and "Start with Windows" survive an update'

$app = Start-Process $exe -PassThru; $null = $app.Handle; Start-Sleep 3
Start-Process "$dir\uninstall.exe" /S -Wait
for ($i = 0; $i -lt 40 -and (Test-Path $key); $i++) { Start-Sleep -Milliseconds 500 } # It continues from a copy of itself.
Start-Sleep 1
Check ($app.HasExited -and -not (Running)) 'uninstalling closes the app'
Check (-not (Test-Path $exe) -and -not (Test-Path $menu) -and -not (Test-Path $key) -and -not (Get-ItemProperty $run).Dropzone) 'nothing of the app is left'
$left = @(Get-ChildItem $dir -Recurse -File -ErrorAction SilentlyContinue)
Check ($left.Count -eq 1 -and $left[0].Name -eq 'my file.txt') "a file that is not ours is kept ($($left.Name -join ', '))"
Check (Test-Path "$data\state.json") 'shelves are kept unless you ask'
if ($script:failed) { "$script:failed failed"; exit 1 }
'All setup checks passed'
