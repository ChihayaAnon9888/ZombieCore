param([string]$Out = "$PSScriptRoot\dist", [switch]$Build)
# Include only explicit project inputs. Build output, save folders and game libraries are never scanned.
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.IO.Compression.FileSystem
$Out = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($Out)
function Add-PackageFile([string]$Local, [string]$Entry) {
    $item = Get-Item -LiteralPath (Join-Path $PSScriptRoot $Local) -Force
    if ($item.PSIsContainer -or $item.LinkType) { throw "Expected a regular file: $Local" }
    $files[$Entry.Replace('\','/')] = $item.FullName
}
function Add-PackageFolder([string]$Local, [string]$Entry, [string]$Filter = '*') {
    $dir = Get-Item -LiteralPath (Join-Path $PSScriptRoot $Local)
    foreach ($item in Get-ChildItem -LiteralPath $dir.FullName -Filter $Filter -Recurse -File) {
        $rel = $item.FullName.Substring($dir.FullName.Length + 1)
        if ($rel -match '(^|\\)(Logs|Library|Temp|Runtime|__pycache__|\.git)\\') { continue }
        Add-PackageFile "$Local\$rel" "$Entry/$rel"
    }
}
function Write-Package([string]$Name) {
    New-Item -ItemType Directory -Force -Path $Out | Out-Null
    $path = Join-Path $Out "$Name.zip"
    $temp = Join-Path $Out ([guid]::NewGuid().ToString() + '.zip')
    $zip = [IO.Compression.ZipFile]::Open($temp, [IO.Compression.ZipArchiveMode]::Create)
    try {
        foreach ($key in ($files.Keys | Sort-Object)) {
            $entry = $zip.CreateEntry($key)
            $entry.LastWriteTime = [DateTimeOffset]::new(2026, 12, 30, 0, 0, 0, [TimeSpan]::Zero)
            $stream = $entry.Open()
            try {
                $source = [IO.File]::OpenRead($files[$key])
                try { $source.CopyTo($stream) } finally { $source.Dispose() }
            } finally { $stream.Dispose() }
        }
    } finally { $zip.Dispose() }
    Move-Item -LiteralPath $temp -Destination $path -Force
    Get-FileHash -LiteralPath $path
}
if ($Build) { & "$PSScriptRoot\Build.ps1" }
$files = @{}
foreach ($f in 'LICENSE','NOTICE.md') { Add-PackageFile $f $f }
foreach ($f in 'Settings.json','ZombieCore.module','ZombieCore.dll','Bundles/zombiecore.bundle') {
    Add-PackageFile "Module/ZombieCore/$f" "Modules/ZombieCore/$f"
}
Add-PackageFile 'Install.md' 'Install.md'
Write-Package 'ZombieCore-v1.0.0'
$files = @{}
foreach ($f in '.gitignore','.gitattributes','LICENSE','NOTICE.md','README.md','Install.md','API.md','Build.ps1','Pack.ps1',
        'Tools/Common.ps1','Tests/Smoke.ps1','Unity/Assets/Crowd.shader','Unity/Assets/Crowd.shader.meta',
        'Unity/Assets/Editor.meta','Unity/Packages/manifest.json','Unity/ProjectSettings/ProjectVersion.txt',
        'Module/ZombieCore/ZombieCore.module','Module/ZombieCore/Settings.json','Module/ZombieCore/Bundles/zombiecore.bundle') {
    Add-PackageFile $f $f
}
foreach ($dir in 'Source','Tests','Examples') { Add-PackageFolder $dir $dir '*.cs' }
Add-PackageFolder 'Unity/Assets/Editor' 'Unity/Assets/Editor'
Write-Package 'ZombieCore-v1.0.0-source'
