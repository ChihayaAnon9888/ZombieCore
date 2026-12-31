# What the scripts here share. Dot-source it:  . "$PSScriptRoot\..\Common.ps1"
# Places that differ from computer to computer are looked for; an environment variable names one that is not found:
#   UNTURNED_DIR   the folder with Unturned.exe
#   DOTNET_SDK     a folder with dotnet.exe and sdk\ in it (the one inside a Unity editor will do)
#   UNITY_EDITOR   Unity.exe of 2022.3

$ErrorActionPreference = 'Stop'
function Find-Unturned {
    if ($env:UNTURNED_DIR) { return $env:UNTURNED_DIR }
    $steam = (Get-ItemProperty 'HKCU:\Software\Valve\Steam' -ErrorAction SilentlyContinue).SteamPath
    if (!$steam) { $steam = Join-Path ${env:ProgramFiles(x86)} "Steam" }
    $libraries = @($steam)
    $list = Join-Path "$steam" 'steamapps\libraryfolders.vdf'
    if ($steam -and (Test-Path -LiteralPath $list)) {
        $libraries += [regex]::Matches((Get-Content -Raw -LiteralPath $list), '"path"\s+"([^"]+)"') | ForEach-Object { $_.Groups[1].Value -replace '\\\\', '\' }
    }
    foreach ($library in $libraries) {
        if (!$library) { continue }
        $game = Join-Path $library 'steamapps\common\Unturned'
        if (Test-Path -LiteralPath (Join-Path $game 'Unturned_Data\Managed')) { return $game }
    }
    throw 'Unturned not found. Set UNTURNED_DIR to its folder.'
}

function Find-Sdk {
    $places = @($env:DOTNET_SDK) + @(Get-ChildItem 'C:\Program Files\Unity\Hub\Editor\*\Editor\Data\DotNetSdk' -Directory -ErrorAction SilentlyContinue | ForEach-Object FullName) + @('C:\Program Files\dotnet')
    foreach ($place in $places) { if ($place -and (Test-Path "$place\sdk\*\Roslyn\bincore\csc.dll")) { return $place } }
    throw 'No .NET SDK found. Install one, or set DOTNET_SDK.'
}

function Find-Unity {
    if ($env:UNITY_EDITOR) { return $env:UNITY_EDITOR }
    $editor = Get-ChildItem 'C:\Program Files\Unity\Hub\Editor\2022.3.*\Editor\Unity.exe' -ErrorAction SilentlyContinue | Select-Object -Last 1
    if ($editor) { return $editor.FullName }
    throw 'Unity 2022.3 not found. Set UNITY_EDITOR to its Unity.exe.'
}

# Runs a static method of an editor script and waits for it. Throws, with what the log says, when it fails.
function Invoke-Unity([string]$Project, [string]$Method, [string]$Log, [string[]]$More = @()) {
    New-Item -ItemType Directory -Force (Split-Path $Log) | Out-Null
    $arguments = @('-batchmode', '-quit') + $More + @('-projectPath', "`"$Project`"", '-executeMethod', $Method, '-logFile', "`"$Log`"")
    # The licence comes from the Unity Hub that is running. The one from the Microsoft Store listens under a name of its
    # own, which an editor it did not start itself has to be told.
    $channel = [IO.Directory]::GetFiles('\\.\pipe\') | ForEach-Object { if ($_ -match 'Unity-(LicenseClient-[0-9a-f]{32})$') { $Matches[1] } } | Select-Object -First 1
    if ($channel) { $arguments = @('-licensingIpc', $channel) + $arguments }
    $unity = Start-Process (Find-Unity) -PassThru -WindowStyle Hidden -ArgumentList $arguments
    $null = $unity.Handle; $unity.WaitForExit()
    if ($unity.ExitCode -eq 0) { return }
    $words = Select-String -LiteralPath $Log -Pattern 'error CS|Exception|Shader error|No valid Unity' | Select-Object -Unique -First 10 | ForEach-Object Line
    if ($words -match 'No valid Unity') { $words = @($words) + 'Open Unity Hub, sign in, and add a personal licence under Preferences > Licenses.' }
    throw "$Method ended with $($unity.ExitCode). $($words -join "`n")`nSee $Log"
}

function Find-Compiler([string]$Sdk) {
    (Get-ChildItem "$Sdk\sdk\*\Roslyn\bincore\csc.dll" -File | Sort-Object LastWriteTime -Descending | Select-Object -First 1).FullName
}

