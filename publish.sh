#!/usr/bin/env bash
set -eu
cd "$(dirname "$0")"
source ./dev-env.sh
for rid in "${@:-win-x64}"; do
  case "$rid" in win-x64|linux-x64) ;; *) echo "Expected win-x64 or linux-x64" >&2; exit 2;; esac
  out="$PWD/dist/$rid"
  dotnet publish Desktop -c Release -r "$rid" --self-contained true -o "$out" -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true -p:DebugType=None -p:DebugSymbols=false
done
