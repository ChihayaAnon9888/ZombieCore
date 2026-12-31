# Compiles the mod.  .\Build.ps1 [-Out <dll>] [-Test]      -Test takes the trial in Tests along
param([string]$Out = "$PSScriptRoot\Module\ZombieCore\ZombieCore.dll", [switch]$Shader, [switch]$Test, [switch]$Example, [string]$Game = "")
if ($Test -and !$PSBoundParameters.ContainsKey('Out')) { $Out = "$PSScriptRoot\Tests\Logs\Build\ZombieCore.dll" }
. "$PSScriptRoot\Tools\Common.ps1"
if ($Shader) { Invoke-Unity "$PSScriptRoot\Unity" "Make.Run" "$PSScriptRoot\Unity\Make.log" }
$sdk = Find-Sdk
$managed = Join-Path $(if ($Game) { $Game } else { Find-Unturned }) 'Unturned_Data\Managed'
$names = 'mscorlib', 'System', 'System.Core', 'netstandard', 'Assembly-CSharp', 'com.rlabrecque.steamworks.net', 'UnityEngine', 'UnturnedDat', 'SystemEx', 'SDG.NetTransport', 'SDG.NetPak.Runtime', 'UnityEx', 'SDG.Glazier.Runtime'
$references = @(foreach ($name in $names) { if (Test-Path "$managed\$name.dll") { "/reference:$managed\$name.dll" } })
$references += Get-ChildItem -LiteralPath $managed -Filter 'UnityEngine.*Module.dll' -File | ForEach-Object { "/reference:$($_.FullName)" }
$sources = @(Get-ChildItem "$PSScriptRoot\Source\*.cs" | ForEach-Object FullName)
$define = @()
if ($Test) { $sources += Get-ChildItem "$PSScriptRoot\Tests\*.cs" | ForEach-Object FullName; $define = @('/define:CORE_TEST') }
New-Item -ItemType Directory -Force (Split-Path $Out) | Out-Null
& (Join-Path $sdk 'dotnet.exe') (Find-Compiler $sdk) /noconfig /nostdlib+ /nologo /target:library /optimize+ /deterministic+ /langversion:9 /codepage:65001 '/nowarn:1701,1702' @define "/out:$Out" @references @sources | Out-Host
if ($LASTEXITCODE -ne 0) { throw 'Compilation failed.' }
if ($Example) {
    $exampleDir = "$PSScriptRoot\dist\examples"
    New-Item -ItemType Directory -Force $exampleDir | Out-Null
    & (Join-Path $sdk 'dotnet.exe') (Find-Compiler $sdk) /noconfig /nostdlib+ /nologo /target:library /optimize+ /deterministic+ /langversion:9 /codepage:65001 "/out:$exampleDir\NorthGate.dll" @references "/reference:$Out" "$PSScriptRoot\Examples\NorthGate.cs"
    if ($LASTEXITCODE -ne 0) { throw 'Public API example failed.' }
}
