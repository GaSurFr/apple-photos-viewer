#!/usr/bin/env bash
# Publishes App as a self-contained, single-file win-x64 executable (step 6).
# Run from the repo root. Output goes to ./publish/win-x64 by default.
#
# Not run as part of any other step's dev loop — invoke explicitly when you
# want a build to hand to someone with a Windows PC.
set -euo pipefail

OUTPUT_DIR="${1:-publish/win-x64}"

dotnet publish src/App/App.csproj \
  -c Release \
  -r win-x64 \
  --self-contained true \
  -p:PublishSingleFile=true \
  -p:IncludeNativeLibrariesForSelfExtract=true \
  -p:DebugType=none \
  -o "$OUTPUT_DIR"

echo "Build publiée dans $OUTPUT_DIR/App.exe"
