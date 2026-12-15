#!/usr/bin/env bash
set -euo pipefail

# Draft Warfare PoC - macOS / Cross-platform Release Export Helper (W3-04)
# Usage: GODOT_BIN="/Applications/Godot_mono.app/Contents/MacOS/Godot" ./poc/export_builds.sh

ROOT_DIR="$(cd "$(dirname "$0")/.." && pwd)"
GODOT_BIN="${GODOT_BIN:-godot}"

if ! command -v "$GODOT_BIN" >/dev/null 2>&1 && [ ! -x "$GODOT_BIN" ]; then
  echo "ERROR: Godot 4.8 (.NET) binary not found. Set GODOT_BIN=/path/to/Godot"
  exit 1
fi

echo "==> 1. Building C# (.NET 10) project..."
cd "$ROOT_DIR"
dotnet build DraftWarfare.csproj -c ExportRelease

mkdir -p Builds/Windows Builds/macOS

echo "==> 2. Exporting Windows Desktop (x86_64)..."
"$GODOT_BIN" --headless --path "$ROOT_DIR" --export-release "Windows Desktop" "Builds/Windows/DraftWarfare.exe"
(cd Builds/Windows && zip -r ../DraftWarfare-PoC-Windows-x64.zip .)

echo "==> 3. Exporting macOS Universal (arm64 + x86_64, Ad-Hoc)..."
"$GODOT_BIN" --headless --path "$ROOT_DIR" --export-release "macOS" "Builds/macOS/DraftWarfare.zip"
cp Builds/macOS/DraftWarfare.zip Builds/DraftWarfare-PoC-macOS-Universal.zip

echo "==> Done! Packages ready in:"
ls -lh Builds/DraftWarfare-PoC-*.zip
