#!/usr/bin/env bash
# Builds the core and tools into dist/app and the screen into dist/v2. Usage: ./run.sh [--build-only]
set -e; cd "$(dirname "$0")"; mkdir -p dist
for p in Nova.Shell Nova.Service Nova.Cli Nova.Control; do dotnet build "src/$p" -c Release -v q --nologo -o dist/app 2>&1 | grep -E " error |rror\(s\)" | sort -u | cut -c1-300; done
dotnet build src/Nova.Spatial -c Release -v q --nologo -o dist/v2 2>&1 | grep -E " error |rror\(s\)" | sort -u | cut -c1-300 || true
[ "$1" = "--build-only" ] || { ./dist/v2/NovaSpatial.exe & }
