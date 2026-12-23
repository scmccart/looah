#!/usr/bin/env bash
# Runs one mode of the probe in a child process that can't hurt the machine: a hard heap limit and a timeout.
# usage: run.sh <heap limit in MB> <seconds> <mode> [args...]
set -u
here=$(cd "$(dirname "$0")" && pwd)
export DOTNET_ROOT=${DOTNET_ROOT:-$HOME/.dotnet}
export DOTNET_GCHeapHardLimit
DOTNET_GCHeapHardLimit=$(printf '0x%x' $(($1 * 1024 * 1024)))
seconds=$2
shift 2
timeout "$seconds" "$DOTNET_ROOT/dotnet" "$here/bin/Release/net10.0/Looah.Benchmarks.dll" "$@" 2>&1 | head -40
status=${PIPESTATUS[0]}
[ "$status" -eq 0 ] || echo "$* -> EXIT $status"
