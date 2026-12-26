# Build the LOMChat one-click installer (LOMChat_Setup.exe) without the .NET SDK.
# Requires: .NET Framework 4.x (bundled with Windows) and a Roslyn csc.exe from Visual Studio / Build Tools.
# Usage:  .\installer\build_setup.ps1 [-Version 0.60.108] [-Csc <path>] [-FrameworkDir <path>] [-OutDir <path>]
#  -Version     : defaults to PluginVersion in src\ChatPlugin.cs (shown in the exe's file version).
#  -OutDir      : defaults to <root>\bin\ReleaseBuild. Output file: LOMChat_Setup.exe
# The installer itself always fetches the latest BepInEx build and the latest LOMChat release at run time.
param(
    [string]$Version = "",
    [string]$Csc = "",
    [string]$FrameworkDir = "C:\Windows\Microsoft.NET\Framework64\v4.0.30319",
    [string]$OutDir = ""
)

$ErrorActionPreference = "Stop"
[Console]::OutputEncoding = [System.Text.Encoding]::UTF8

$root = $PSScriptRoot
$top  = Split-Path -Parent $root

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

if (-not $Csc) { $Csc = Find-Csc }
if (-not $Csc) {
    throw "csc.exe not found. Install Visual Studio Build Tools (with Roslyn) or pass -Csc <path\to\csc.exe>."
}

if (-not $Version) {
    $cp = Join-Path $top "src\ChatPlugin.cs"
    if (Test-Path -LiteralPath $cp) {
        $m = [regex]::Match([string](Get-Content -LiteralPath $cp -Raw -Encoding UTF8), 'PluginVersion\s*=\s*"([^"]+)"')
        if ($m.Success) { $Version = $m.Groups[1].Value }
    }
    if (-not $Version) { $Version = "0.0.0" }
}

# AssemblyVersion / FileVersion: numeric parts only (1.2.3.4).
$nums = @([regex]::Matches($Version, '\d+') | ForEach-Object { $_.Value })
while ($nums.Count -lt 3) { $nums += "0" }
$asmVer = "{0}.{1}.{2}.0" -f $nums[0], $nums[1], $nums[2]

if (-not $OutDir) { $OutDir = Join-Path $top "bin\ReleaseBuild" }
$objDir = Join-Path $top "bin\SetupObj"
New-Item -ItemType Directory -Force $OutDir | Out-Null
New-Item -ItemType Directory -Force $objDir | Out-Null

$out      = Join-Path $OutDir "LOMChat_Setup.exe"
$manifest = Join-Path $root "Setup.manifest"
$versionCs = Join-Path $objDir "SetupVersion.g.cs"

$verSrc = @"
using System.Reflection;
[assembly: AssemblyTitle("LOMChat Setup")]
[assembly: AssemblyDescription("LOMChat auto installer for Legend of Mortal")]
[assembly: AssemblyProduct("LOMChat Setup")]
[assembly: AssemblyVersion("$asmVer")]
[assembly: AssemblyFileVersion("$asmVer")]
[assembly: AssemblyInformationalVersion("$Version")]
"@
[System.IO.File]::WriteAllText($versionCs, $verSrc, (New-Object System.Text.UTF8Encoding($false)))

$refNames = @(
    "mscorlib.dll", "System.dll", "System.Core.dll",
    "System.Windows.Forms.dll", "System.Drawing.dll",
    "System.IO.Compression.dll", "System.IO.Compression.FileSystem.dll"
)
$refs = @()
foreach ($n in $refNames) {
    $p = Join-Path $FrameworkDir $n
    if (-not (Test-Path -LiteralPath $p)) { throw "Missing framework assembly: $p" }
    $refs += $p
}

$files = @(
    (Join-Path $root "SetupCore.cs"),
    (Join-Path $root "SetupUi.cs"),
    $versionCs
)
foreach ($f in $files) {
    if (-not (Test-Path -LiteralPath $f)) { throw "Missing source: $f" }
}
if (-not (Test-Path -LiteralPath $manifest)) { throw "Missing manifest: $manifest" }

$cscArgs = @("/nologo", "/target:winexe", "/out:$out", "/debug-", "/optimize+", "/langversion:latest", "/warn:4", "/win32manifest:$manifest")
foreach ($r in $refs) { $cscArgs += "/r:$r" }
$cscArgs += $files

& $Csc @cscArgs
if ($LASTEXITCODE -ne 0) { throw "csc failed with exit code $LASTEXITCODE" }

Get-Item -LiteralPath $out | Select-Object FullName, Length, LastWriteTime
Write-Host "Installer ready: $out"
