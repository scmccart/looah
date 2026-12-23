#!/usr/bin/env bash
# Copies the repository to a new directory with the prototype in place of the product's files, to run the product's own
# tests and benchmarks on it.
# usage: overlay.sh <new directory>
set -euo pipefail
root=$(cd "$(dirname "$0")/../.." && pwd)
target=$1
[ ! -e "$target" ] || { echo "$target exists" >&2; exit 1; }
mkdir -p "$target"
tar -C "$root" --exclude=bin --exclude=obj --exclude=.git --exclude=BenchmarkDotNet.Artifacts --exclude=./spikes/hash-flooding -cf - . | tar -C "$target" -xf -
cp -r "$root/spikes/hash-flooding/prototype/." "$target/src/"
echo "$target"
