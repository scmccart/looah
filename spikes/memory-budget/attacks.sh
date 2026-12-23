#!/usr/bin/env bash
# Every attack under one strategy and wrapper, one child process at a time.
# usage: attacks.sh <strategy> <wrapper> [heap limit MB] [names...]
here=$(cd "$(dirname "$0")" && pwd)
strategy=$1
wrap=$2
limit=${3:-1000}
shift 3 2>/dev/null || shift $#
names=("$@")
[ ${#names[@]} -gt 0 ] || mapfile -t names < <("$here/run.sh" 500 30 attacks)
for name in "${names[@]}"; do
    "$here/run.sh" "$limit" 60 attack "$name" "$strategy" 64 "$wrap" | tail -1 | cut -c1-260
done
