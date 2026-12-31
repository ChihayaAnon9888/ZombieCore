# Isolated copy. Use a separate output for each run, never edit game maps or player saves.
param([string]$Map = '', [switch]$Tower, [int]$Timeout = 300)
. "$PSScriptRoot\..\Tools\Common.ps1"
$game = Find-Unturned
if (Get-Process Unturned -ErrorAction SilentlyContinue) { throw 'Another Unturned process is running.' }
if (!$Map) { $Map = "$game\Maps\PEI" }
$mapItem = Get-Item -LiteralPath $Map
$name = if ($Tower) { 'CoreTower' } else { $mapItem.Name }
$out = Join-Path $PSScriptRoot ('Logs\' + (Get-Date -Format 'yyyyMMdd_HHmmss_fff'))
$copy = "$out\Runtime"
$mod = "$copy\Modules\ZombieCore"
New-Item -ItemType Directory "$copy\Sandbox","$copy\Maps\$name",$mod | Out-Null
& "$PSScriptRoot\..\Build.ps1" -Test -Out "$mod\ZombieCore.dll"
foreach ($file in 'ZombieCore.module','Bundles','Settings.json') {
    Copy-Item -LiteralPath "$PSScriptRoot\..\Module\ZombieCore\$file" -Destination $mod -Recurse
}
foreach ($file in 'Unturned.exe','UnityPlayer.dll','UnityCrashHandler64.exe','steam_appid.txt','Status.json','StreamerNames.json','EconInfo.bin') {
    Copy-Item -LiteralPath "$game\$file" -Destination $copy
}
Get-ChildItem -LiteralPath $mapItem.FullName | Where-Object { !$Tower -or $_.Name -ne 'ZombieTide.txt' } | Copy-Item -Destination "$copy\Maps\$name" -Recurse
$links = 'Unturned_Data','MonoBleedingEdge','Bundles','Content','Localization','LoadingScreens','CuratedMapIcons'
$steam = (Get-ItemProperty 'HKCU:\Software\Valve\Steam' -ErrorAction SilentlyContinue).SteamPath
$checks = @(if ($steam) { Get-ChildItem "$steam\userdata\*\304930\remote\Controls.dat","$steam\userdata\*\304930\remote\Settings\Graphics.json" -ErrorAction SilentlyContinue | Get-FileHash })
$run = $null
try {
    foreach ($dir in $links) { New-Item -ItemType Junction -Path "$copy\$dir" -Target "$game\$dir" | Out-Null }
    # The game's option parser can strip backslashes from quoted -ModulesPath values.
    # Keep the test DLL in this copy's default Modules folder, even on paths containing spaces.
    $run = Start-Process "$copy\Unturned.exe" -WorkingDirectory $copy -WindowStyle Hidden -PassThru -ArgumentList '-batchmode','-nosound',"-CoreTrial ""$out"" ""$name""","-logFile ""$out\log.txt"""
    "Test output: $out"
    $until = (Get-Date).AddSeconds($Timeout)
    while (!$run.WaitForExit(1000)) {
        if ((Get-Date) -gt $until) { throw 'Timeout' }
        $log = Get-Item -LiteralPath "$out\log.txt" -ErrorAction SilentlyContinue
        if ($log -and $log.Length -gt 32MB) { throw 'Excessive log output. Check the first error in log.txt.' }
    }
    $lines = Get-Content -LiteralPath "$out\result.txt"
    $lines
    if ($lines[-1] -ne 'ok DONE' -or $lines -match '^FAIL') { throw 'Smoke test failed.' }
}
finally {
    if ($run -and !$run.HasExited) { $run.Kill(); $run.WaitForExit() }
    foreach ($dir in $links) {
        $link = Get-Item -LiteralPath "$copy\$dir" -ErrorAction SilentlyContinue
        if ($link -and $link.LinkType -eq 'Junction') { [IO.Directory]::Delete($link.FullName, $false) }
    }
    foreach ($check in $checks) {
        if ($check.Hash -ne (Get-FileHash -LiteralPath $check.Path).Hash) { Write-Warning ('Changed: ' + [IO.Path]::GetFileName($check.Path)) }
        else { 'Unchanged: ' + [IO.Path]::GetFileName($check.Path) }
    }
}
