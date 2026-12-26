# LOMChat build without the .NET SDK (uses Roslyn csc.exe directly).
# Requires: .NET Framework 4.x (bundled with Windows), a Roslyn csc.exe from Visual Studio / Build Tools,
#           and a local install of Legend of Mortal with BepInEx 6 (Unity Mono, win-x64).
# Usage:  .\build_csc.ps1 [-Version 0.60.108] [-Deploy] [-Release] [-GameDir <path>] [-Csc <path>] [-FrameworkDir <path>]
#  -Version     : defaults to PluginVersion in src\ChatPlugin.cs.
#  -Release     : release build (same features, developer-only UI hidden). Output: bin\ReleaseBuild\LOMChat_<ver>_release.dll
#  -Deploy      : copy the built DLL into <GameDir>\BepInEx\plugins (old LOMChat DLLs of the same channel are removed).
#  -GameDir     : LegendOfMortal folder. Auto-detected from Steam libraries when omitted.
#  -Csc         : path to csc.exe. Auto-detected from common Visual Studio 2022/2019 install paths when omitted.
param(
    [string]$Version = "",
    [switch]$Deploy,
    [switch]$Release,
    [string]$GameDir = "",
    [string]$Csc = "",
    [string]$FrameworkDir = "C:\Windows\Microsoft.NET\Framework64\v4.0.30319"
)

$ErrorActionPreference = "Stop"
[Console]::OutputEncoding = [System.Text.Encoding]::UTF8

$root = $PSScriptRoot
$src  = Join-Path $root "src"

function Find-Csc {
    $candidates = @(
        "C:\Program Files (x86)\Microsoft Visual Studio\2022\BuildTools\MSBuild\Current\Bin\Roslyn\csc.exe",
        "C:\Program Files\Microsoft Visual Studio\2022\BuildTools\MSBuild\Current\Bin\Roslyn\csc.exe",
        "C:\Program Files\Microsoft Visual Studio\2022\Community\MSBuild\Current\Bin\Roslyn\csc.exe",
        "C:\Program Files (x86)\Microsoft Visual Studio\2022\Community\MSBuild\Current\Bin\Roslyn\csc.exe",
        "C:\Program Files\Microsoft Visual Studio\2022\Professional\MSBuild\Current\Bin\Roslyn\csc.exe",
        "C:\Program Files\Microsoft Visual Studio\2022\Enterprise\MSBuild\Current\Bin\Roslyn\csc.exe",
        "C:\Program Files (x86)\Microsoft Visual Studio\2019\BuildTools\MSBuild\Current\Bin\Roslyn\csc.exe",
        "C:\Program Files (x86)\Microsoft Visual Studio\2019\Community\MSBuild\Current\Bin\Roslyn\csc.exe"
    )
    foreach ($c in $candidates) {
        if (Test-Path -LiteralPath $c) { return $c }
    }
    foreach ($base in @("C:\Program Files\Microsoft Visual Studio", "C:\Program Files (x86)\Microsoft Visual Studio")) {
        if (-not (Test-Path -LiteralPath $base)) { continue }
        $hits = Get-ChildItem -Path (Join-Path $base "*\MSBuild\Current\Bin\Roslyn\csc.exe") -ErrorAction SilentlyContinue
        if ($hits -and @($hits).Count -gt 0) { return @($hits)[0].FullName }
    }
    return ""
}

function Find-GameDir {
    $steamRoots = New-Object System.Collections.Generic.List[string]
    try {
        $sp = (Get-ItemProperty -Path "HKCU:\Software\Valve\Steam" -Name SteamPath -ErrorAction SilentlyContinue).SteamPath
        if ($sp) { $steamRoots.Add(($sp -replace '/', '\')) }
    } catch { }
    foreach ($p in @("C:\Program Files (x86)\Steam", "C:\Program Files\Steam")) {
        if ((Test-Path -LiteralPath $p) -and -not ($steamRoots -contains $p)) { $steamRoots.Add($p) }
    }
    foreach ($s in $steamRoots) {
        $direct = Join-Path $s "steamapps\common\LegendOfMortal"
        if (Test-Path -LiteralPath (Join-Path $direct "Mortal_Data\Managed\UnityEngine.dll")) { return $direct }
        $vdf = Join-Path $s "steamapps\libraryfolders.vdf"
        if (Test-Path -LiteralPath $vdf) {
            $txt = Get-Content -LiteralPath $vdf -Raw -ErrorAction SilentlyContinue
            foreach ($m in [regex]::Matches([string]$txt, '"path"\s+"([^"]+)"')) {
                $lib = $m.Groups[1].Value -replace '\\\\', '\'
                $g = Join-Path $lib "steamapps\common\LegendOfMortal"
                if (Test-Path -LiteralPath (Join-Path $g "Mortal_Data\Managed\UnityEngine.dll")) { return $g }
            }
        }
    }
    return ""
}

if (-not $Version) {
    $cp = Join-Path $src "ChatPlugin.cs"
    if (Test-Path -LiteralPath $cp) {
        $m = [regex]::Match([string](Get-Content -LiteralPath $cp -Raw -Encoding UTF8), 'PluginVersion\s*=\s*"([^"]+)"')
        if ($m.Success) { $Version = $m.Groups[1].Value }
    }
    if (-not $Version) { throw "Could not read PluginVersion from src\ChatPlugin.cs. Pass -Version." }
}
if (-not $Csc) { $Csc = Find-Csc }
if (-not $GameDir) { $GameDir = Find-GameDir }

$man = Join-Path $GameDir "Mortal_Data\Managed"
$bep = Join-Path $GameDir "BepInEx\core"

if ($Release) {
    $outDir = Join-Path $root "bin\ReleaseBuild"
    $out    = Join-Path $outDir "LOMChat_$Version`_release.dll"
} else {
    $outDir = Join-Path $root "bin\Release"
    $out    = Join-Path $outDir "LOMChat_$Version.dll"
}

if (-not $GameDir) {
    throw "Game folder not found. Pass -GameDir <...\LegendOfMortal> (Steam: Library -> right-click the game -> Manage -> Browse local files)."
}
if (-not $Csc) {
    throw "csc.exe not found. Install Visual Studio Build Tools (with Roslyn) or pass -Csc <path\to\csc.exe>."
}
foreach ($p in @($Csc, $FrameworkDir, $man, $bep, $src)) {
    if (-not (Test-Path -LiteralPath $p)) { throw "Missing build input: $p" }
}
if (-not (Test-Path -LiteralPath (Join-Path $bep "BepInEx.Core.dll"))) {
    throw "BepInEx 6 (Unity Mono, win-x64) is not installed in the game folder: $bep"
}

$refs = @(
    "$FrameworkDir\mscorlib.dll", "$FrameworkDir\System.dll", "$FrameworkDir\System.Core.dll",
    "$FrameworkDir\System.Xml.dll", "$FrameworkDir\System.Xml.Linq.dll", "$FrameworkDir\System.Linq.dll",
    "$FrameworkDir\System.Threading.Tasks.dll", "$FrameworkDir\System.Net.Http.dll",
    "$FrameworkDir\System.Runtime.Serialization.dll", "$FrameworkDir\netstandard.dll",
    "$FrameworkDir\System.ValueTuple.dll",
    "$man\Unity.Addressables.dll", "$man\Unity.ResourceManager.dll",
    "$bep\BepInEx.Core.dll", "$bep\BepInEx.Unity.Mono.dll",
    "$man\UnityEngine.dll", "$man\UnityEngine.CoreModule.dll",
    "$man\UnityEngine.IMGUIModule.dll", "$man\UnityEngine.TextRenderingModule.dll",
    "$man\UnityEngine.InputLegacyModule.dll"
)

$files = @(Get-ChildItem -LiteralPath $src -Recurse -Filter '*.cs' -File | ForEach-Object { $_.FullName })
if ($files.Count -eq 0) { throw "No .cs files found under $src" }

# Embedded style dictionaries (author's speech analysis, not game text).
# pack\style\*.tsv exists -> external wins at runtime; otherwise the DLL uses these.
$styleDir = Join-Path $root "data\style"
$styleFiles = @(Get-ChildItem -LiteralPath $styleDir -Filter 'style_*.tsv' -File -ErrorAction SilentlyContinue | ForEach-Object { $_.FullName })
if ($styleFiles.Count -eq 0) { throw "No style_*.tsv found under $styleDir" }

# Shared-art portrait mapping (our extraction, LOM_SpeakerPortrait_Config.txt) - embedded so the DLL alone resolves shared folders.
$portraitFiles = @(Get-ChildItem -LiteralPath (Join-Path $root "data\portrait") -Filter '*.txt' -File -ErrorAction SilentlyContinue | ForEach-Object { $_.FullName })

New-Item -ItemType Directory -Force $outDir | Out-Null
$cscArgs = @("/nologo", "/target:library", "/out:$out", "/debug-", "/optimize+", "/langversion:latest", "/warn:4")
if ($Release) { $cscArgs += "/define:RELEASE" }
foreach ($r in $refs) { $cscArgs += "/r:$r" }
foreach ($sf in $styleFiles) {
    $cscArgs += "/resource:$sf,LOMChat.$([System.IO.Path]::GetFileName($sf))"
}
foreach ($pf in $portraitFiles) {
    $cscArgs += "/resource:$pf,LOMChat.$([System.IO.Path]::GetFileName($pf))"
}
$cscArgs += $files

& $Csc @cscArgs
if ($LASTEXITCODE -ne 0) { throw "csc failed with exit code $LASTEXITCODE" }

Get-Item -LiteralPath $out | Select-Object Name, Length, LastWriteTime

if ($Deploy) {
    $pluginDir = Join-Path $GameDir "BepInEx\plugins"
    if ($Release) {
        $dest = Join-Path $pluginDir "LOMChat_$Version`_release.dll"
        Copy-Item -LiteralPath $out -Destination $dest -Force
        Get-ChildItem -LiteralPath $pluginDir -Filter 'LOMChat_*_release.dll' -File |
            Where-Object { $_.FullName -ne $dest } |
            ForEach-Object { Remove-Item -LiteralPath $_.FullName -Force; Write-Host "Removed old: $($_.Name)" }
        Write-Host "Deployed (release): $dest"
    } else {
        $dest = Join-Path $pluginDir "LOMChat_$Version.dll"
        Copy-Item -LiteralPath $out -Destination $dest -Force
        # Same BepInPlugin GUID: leftover older DLLs make BepInEx load the old version - remove them all.
        Get-ChildItem -LiteralPath $pluginDir -Filter 'LOMChat_*.dll' -File |
            Where-Object { $_.FullName -ne $dest -and $_.Name -notlike '*_release.dll' } |
            ForEach-Object { Remove-Item -LiteralPath $_.FullName -Force; Write-Host "Removed old: $($_.Name)" }
        Write-Host "Deployed: $dest"
    }
}
