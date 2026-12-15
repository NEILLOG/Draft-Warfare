# Draft Warfare PoC - Windows PowerShell Release Export Helper (W3-04)
# Usage: $env:GODOT_BIN="C:\Path\To\Godot_v4.8-stable_mono_win64.exe"; .\poc\export_builds.ps1

$ErrorActionPreference = "Stop"

$RootDir = Split-Path -Parent $PSScriptRoot
$GodotBin = if ($env:GODOT_BIN) { $env:GODOT_BIN } else { "godot" }

Set-Location $RootDir

Write-Host "==> 1. Building C# (.NET 10) project..."
dotnet build DraftWarfare.csproj -c ExportRelease

New-Item -ItemType Directory -Force -Path "Builds\Windows" | Out-Null
New-Item -ItemType Directory -Force -Path "Builds\macOS" | Out-Null

Write-Host "==> 2. Exporting Windows Desktop (x86_64)..."
& $GodotBin --headless --path $RootDir --export-release "Windows Desktop" "Builds/Windows/DraftWarfare.exe"
Compress-Archive -Path "Builds\Windows\*" -DestinationPath "Builds\DraftWarfare-PoC-Windows-x64.zip" -Force

Write-Host "==> 3. Exporting macOS Universal (arm64 + x86_64, Ad-Hoc)..."
& $GodotBin --headless --path $RootDir --export-release "macOS" "Builds/macOS/DraftWarfare.zip"
Copy-Item "Builds\macOS\DraftWarfare.zip" "Builds\DraftWarfare-PoC-macOS-Universal.zip" -Force

Write-Host "==> Done! Packages ready in Builds\:"
Get-ChildItem "Builds\DraftWarfare-PoC-*.zip" | Format-Table Name, Length
