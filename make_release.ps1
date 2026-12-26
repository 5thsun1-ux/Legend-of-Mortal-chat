# Build a GitHub Releases package for LOMChat (release build only).
# Usage: .\make_release.ps1 [-Version 0.60.108] [-GameDir <path>] [-Csc <path>]
#  - Builds the release DLL, stages it with the combined README files
#    (Korean README.md + Simplified / Traditional Chinese + Japanese) and LICENSE.md, then zips it.
#  - Output: release\LOMChat_<version>_release.zip
#  - Does NOT deploy to the game plugins folder. Only creates the GitHub release asset.
param(
    [string]$Version = "",
    [string]$GameDir = "",
    [string]$Csc = ""
)

$ErrorActionPreference = "Stop"
[Console]::OutputEncoding = [System.Text.Encoding]::UTF8

$root = $PSScriptRoot

if (-not $Version) {
    $cp = Join-Path $root "src\ChatPlugin.cs"
    $m = [regex]::Match([string](Get-Content -LiteralPath $cp -Raw -Encoding UTF8), 'PluginVersion\s*=\s*"([^"]+)"')
    if ($m.Success) { $Version = $m.Groups[1].Value } else { throw "Could not read PluginVersion from src\ChatPlugin.cs. Pass -Version." }
}

$buildArgs = @{ Version = $Version; Release = $true }
if ($GameDir) { $buildArgs.GameDir = $GameDir }
if ($Csc) { $buildArgs.Csc = $Csc }
& (Join-Path $root "build_csc.ps1") @buildArgs
if ($LASTEXITCODE -ne 0) { throw "release build failed" }

$srcDll = Join-Path $root "bin\ReleaseBuild\LOMChat_$Version`_release.dll"
$stage  = Join-Path $root "release\LOMChat_$Version"
$zip    = Join-Path $root "release\LOMChat_$Version`_release.zip"

if (Test-Path -LiteralPath $stage) { Remove-Item -LiteralPath $stage -Recurse -Force }
New-Item -ItemType Directory -Force $stage | Out-Null
Copy-Item -LiteralPath $srcDll -Destination (Join-Path $stage "LOMChat_$Version`_release.dll") -Force

# Combined guide (install + main screen + AI settings + studio + situation), 4 languages.
# On the author's machine the guides live in Documents\<korean folder>\<korean subfolder> (sibling of the workspace);
# when that folder is absent (fresh clone elsewhere) the README*.md files in this repo root are used.
# Folder names are built from UTF-16 code points so this script stays ASCII-only
# (Windows PowerShell 5.1 reads BOM-less .ps1 as ANSI):
#   docsBaseName = U+AE30 U+BCF8 U+0020 U+D504 U+B85C U+C81D U+D2B8
#   guideDirName = U+BC84 U+D2BC U+005F U+C124 U+BA85
$docsBaseName = [string]([char]0xAE30 + [char]0xBCF8 + [char]0x20 + [char]0xD504 + [char]0xB85C + [char]0xC81D + [char]0xD2B8)
$guideDirName = [string]([char]0xBC84 + [char]0xD2BC + [char]0x5F + [char]0xC124 + [char]0xBA85)
$authorDocs = Join-Path (Join-Path $root "..\..") (Join-Path $docsBaseName $guideDirName)
$guideDir = $root
if (Test-Path -LiteralPath (Join-Path $authorDocs "README.md")) { $guideDir = $authorDocs }

$guides = @(Get-ChildItem -LiteralPath $guideDir -Filter "README*.md" -File | Where-Object { $_.Name -notmatch 'public' })
if ($guides.Count -lt 4) { throw "Expected 4 guide README files in $guideDir but found $($guides.Count)" }
foreach ($g in $guides) {
    Copy-Item -LiteralPath $g.FullName -Destination (Join-Path $stage $g.Name) -Force
    if ($guideDir -ne $root) {
        Copy-Item -LiteralPath $g.FullName -Destination (Join-Path $root $g.Name) -Force
    }
}

$license = Join-Path $root "LICENSE.md"
if (Test-Path -LiteralPath $license) {
    Copy-Item -LiteralPath $license -Destination (Join-Path $stage "LICENSE.md") -Force
}

if (Test-Path -LiteralPath $zip) { Remove-Item -LiteralPath $zip -Force }
Compress-Archive -Path (Join-Path $stage "*") -DestinationPath $zip -Force

# One-click installer (installer\*.cs): always released under the same asset name LOMChat_Setup.exe
# so the stable link .../releases/latest/download/LOMChat_Setup.exe keeps working.
$setupScript = Join-Path $root "installer\build_setup.ps1"
$setupExe    = Join-Path $root "bin\ReleaseBuild\LOMChat_Setup.exe"
$setupAsset  = Join-Path $root "release\LOMChat_Setup.exe"
if (Test-Path -LiteralPath $setupScript) {
    & $setupScript -Version $Version
    if (-not (Test-Path -LiteralPath $setupExe)) { throw "installer build failed: $setupExe not found" }
    Copy-Item -LiteralPath $setupExe -Destination $setupAsset -Force
}

Get-Item -LiteralPath $zip | Select-Object FullName, Length, LastWriteTime
Write-Host "Release package ready: $zip"
if (Test-Path -LiteralPath $setupAsset) {
    Get-Item -LiteralPath $setupAsset | Select-Object FullName, Length, LastWriteTime
    Write-Host "Installer ready: $setupAsset"
    Write-Host "Upload these to https://github.com/5thsun1-ux/Legend-of-Mortal-chat/releases as release assets (tag v$Version):"
    Write-Host "  - LOMChat_$Version`_release.dll  (auto-update asset, required)"
    Write-Host "  - LOMChat_Setup.exe  (one-click installer, keep this exact asset name)"
    Write-Host "  - LOMChat_$Version`_release.zip  (manual install package)"
} else {
    Write-Host "Upload it to https://github.com/5thsun1-ux/Legend-of-Mortal-chat/releases as a release asset."
}
