#!/bin/sh
# Windows sürümünü derler → build/windows/Notchland.exe (tek dosya, .NET kurulumu gerektirmez).
# Mac'te de çalışır: .NET SDK yeterli (brew install --cask dotnet-sdk).
set -e
cd "$(dirname "$0")/.."
dotnet publish windows/Notchland.Windows -c Release -r win-x64 \
  -p:SelfContained=true \
  -p:PublishSingleFile=true \
  -p:IncludeNativeLibrariesForSelfExtract=true \
  -p:EnableCompressionInSingleFile=true \
  -p:DebugType=none \
  -o build/windows
echo "Hazır: build/windows/Notchland.exe"
