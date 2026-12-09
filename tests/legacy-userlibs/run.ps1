<#
.SYNOPSIS
  Leftover libraries from Sideload 1.10 and older in UserLibs. PASS/FAIL per check.
.DESCRIPTION
  Puts Jint 3.1.5, Esprima 3.0.5 and AngleSharp 1.1.2 (from the NuGet cache) into the slot's UserLibs, boots, and
  expects Sideload to move them to UserLibs/_sideload-old and log the restart request. Then boots again without a
  slot rebuild and expects the script checks to pass. Needs the slot's lease; stops only that slot's game.
.EXAMPLE
  pwsh -File tests/legacy-userlibs/run.ps1 -Slot mptest3 -Port 6138
#>
param(
    [string]$Slot = 'mptest3',
    [int]$Port = 6138,
    [string]$Root = 'F:\Projects\Mods\Schedule1'
)
$ErrorActionPreference = 'Stop'
$repo = Split-Path (Split-Path $PSScriptRoot -Parent) -Parent
$game = Join-Path $Root ("_" + ($Slot -replace '^mptest', 'MPTest') + '\Schedule I')
$nuget = Join-Path $env:USERPROFILE '.nuget\packages'
$session = Join-Path $Root 'Workspace\tools\session\session.ps1'
$ok = $true
function Result([bool]$good, [string]$name, [string]$detail = '') {
    Write-Host ($(if ($good) { 'PASS ' } else { 'FAIL ' }) + $name + $(if ($detail) { " - $detail" } else { '' }))
    if (-not $good) { $script:ok = $false }
}
function Stop-SlotGame {
    Get-Process -Name 'Schedule I' -ErrorAction SilentlyContinue |
        Where-Object { $_.Path -and $_.Path.StartsWith($game, [StringComparison]::OrdinalIgnoreCase) } |
        ForEach-Object { Stop-Process -Id $_.Id -Force }
    Start-Sleep -Seconds 3
}

Stop-SlotGame
& pwsh -NoProfile -File (Join-Path $Root 'Workspace\tools\slots\stack.ps1') apply -Slot $Slot -Config Debug -Build (Split-Path $repo -Leaf) -Mods Hash
if ($LASTEXITCODE -ne 0) { Write-Host "FAIL stack apply exit $LASTEXITCODE"; exit 1 }

$userLibs = Join-Path $game 'UserLibs'
New-Item -ItemType Directory -Force $userLibs | Out-Null
Remove-Item -Recurse -Force (Join-Path $userLibs '_sideload-old') -ErrorAction SilentlyContinue
Copy-Item "$nuget\jint\3.1.5\lib\netstandard2.1\Jint.dll", "$nuget\esprima\3.0.5\lib\netstandard2.1\Esprima.dll",
          "$nuget\anglesharp\1.1.2\lib\net6.0\AngleSharp.dll" -Destination $userLibs -Force

& pwsh -NoProfile -File $session -Slot $Slot -KeepSlot -NoApp -Purpose 'sideload legacy userlibs 1' | Out-Null
$log = Get-Content (Join-Path $game 'MelonLoader\Latest.log') -Raw
Result ($log -match 'old copies of AngleSharp 1\.1\.2\.0, Esprima 3\.0\.5\.0, Jint 3\.1\.5\.0') 'first start names the leftovers in an error'
$moved = @(Get-ChildItem (Join-Path $userLibs '_sideload-old') -Filter *.dll -ErrorAction SilentlyContinue).Count
Result ($moved -eq 3) 'leftovers moved to UserLibs/_sideload-old' "$moved file(s)"
$left = @(Get-ChildItem $userLibs -Filter *.dll).Count
Result ($left -eq 0) 'nothing left loose in UserLibs' "$left file(s)"

Stop-SlotGame
& pwsh -NoProfile -File $session -Slot $Slot -KeepSlot -App sideload-selftest -Purpose 'sideload legacy userlibs 2' | Out-Null
$log = Get-Content (Join-Path $game 'MelonLoader\Latest.log') -Raw
Result ($log -match '0 UserLibs loaded') 'second start loads nothing from UserLibs'
Result ($log -notmatch 'old copies of') 'second start reports no leftovers'
& python -I (Join-Path $repo 'tests\script-engine\check.py') --port $Port --root $game
Result ($LASTEXITCODE -eq 0) 'script checks pass on the second start'

Remove-Item -Recurse -Force (Join-Path $userLibs '_sideload-old') -ErrorAction SilentlyContinue
exit $(if ($ok) { 0 } else { 1 })
