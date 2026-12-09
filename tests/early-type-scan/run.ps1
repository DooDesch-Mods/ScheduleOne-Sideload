<#
.SYNOPSIS
  Another mod scans every assembly's types before Sideload's init. PASS/FAIL per check.
.DESCRIPTION
  Builds the probe melon (probe/), which runs first (MelonPriority -10000) and calls HarmonyLib.AccessTools.AllTypes()
  in its OnInitializeMelon, as a widespread mod does on players' installs. Expects no ReflectionTypeLoadException for
  Sideload (the warnings for Unity and Il2Cpp assemblies are not ours and are only counted), and expects the preload to
  keep the copies the early scan resolved. Boots to the main menu only. Needs the slot's lease; stops only that slot's
  game and removes the probe afterwards.
.EXAMPLE
  pwsh -File tests/early-type-scan/run.ps1 -Slot mptest3
#>
param(
    [string]$Slot = 'mptest3',
    [string]$Root = 'F:\Projects\Mods\Schedule1',
    # Checkout to build Sideload from (a worktree folder name or 'Sideload'); defaults to the one holding this script.
    [string]$Build = ''
)
$ErrorActionPreference = 'Stop'
$repo = Split-Path (Split-Path $PSScriptRoot -Parent) -Parent
if (-not $Build) { $Build = Split-Path $repo -Leaf }
$game = Join-Path $Root ("_" + ($Slot -replace '^mptest', 'MPTest') + '\Schedule I')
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

$probeOut = Join-Path $PSScriptRoot 'probe\bin\out'
& dotnet build (Join-Path $PSScriptRoot 'probe\AAEarlyScanProbe.csproj') -c Release -o $probeOut -p:MelonLoaderPath="$Root\Workspace\lib\il2cpp\melonloader" | Out-Null
if ($LASTEXITCODE -ne 0) { Write-Host "FAIL probe build exit $LASTEXITCODE"; exit 1 }

Stop-SlotGame
& pwsh -NoProfile -File (Join-Path $Root 'Workspace\tools\slots\stack.ps1') apply -Slot $Slot -Config Debug -Build $Build
if ($LASTEXITCODE -ne 0) { Write-Host "FAIL stack apply exit $LASTEXITCODE"; exit 1 }

$probeDll = Join-Path $game 'Mods\AAEarlyScanProbe.dll'
Copy-Item (Join-Path $probeOut 'AAEarlyScanProbe.dll') $probeDll -Force
try {
    & pwsh -NoProfile -File $session -Slot $Slot -KeepSlot -Save 0 -NoApp -Purpose 'sideload early type scan' | Out-Null
    $log = Get-Content (Join-Path $game 'MelonLoader\Latest.log') -Raw

    Result ($log -match '\[earlyscan\] Sideload assembly loaded at scan time: True') 'probe scanned all types with Sideload loaded'
    $probeAt = $log.IndexOf('[earlyscan] AllTypes()')
    $sideloadInitAt = $log.IndexOf('patches applied.')
    Result ($probeAt -ge 0 -and $sideloadInitAt -gt $probeAt) 'probe scan ran before Sideload''s OnInitializeMelon'
    $ours = [regex]::Matches($log, 'GetTypesFromAssembly: assembly Sideload,').Count
    $others = [regex]::Matches($log, 'GetTypesFromAssembly: assembly ').Count - $ours
    Result ($ours -eq 0) 'no ReflectionTypeLoadException for Sideload' "$ours for Sideload, $others for other assemblies"
    $hookAt = $log.IndexOf('runtime dependency resolver registered.')
    Result ($hookAt -ge 0 -and $hookAt -lt $probeAt) 'resolver registered before the probe scan'
    Result ($log -notmatch 'preloaded (Jint|Acornima|AngleSharp)' -or $log -match 'already resolved before init') 'preload reuses the early copies'
    $copies = [regex]::Matches($log, '(resolved|preloaded) Jint ').Count
    Result ($copies -le 1) 'Jint loaded once' "$copies load line(s)"
    Result ($log -notmatch '\[Sideload\].*(\[ERROR\]|could not resolve)') 'no Sideload errors at boot'
}
finally {
    Stop-SlotGame
    Remove-Item $probeDll -Force -ErrorAction SilentlyContinue
}
exit $(if ($ok) { 0 } else { 1 })
