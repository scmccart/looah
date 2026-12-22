#!/usr/bin/env bash
# Records the conformance corpus's expected output from PUC-Rio Lua 5.1.5 (testing R1, add-base-library D6). CI doesn't
# run this: the output is committed, so tests need no Lua binary (testing R4).
#
#   tests/conformance/**/*.lua -> *.puc   what the script prints; after an uncaught error, the stand-alone
#                                         interpreter's first line of it ("lua5.1: chunk:line: message")
#
# Each script runs alone in an empty temporary directory (so io and os scripts touch nothing in the repository, and
# start from the empty file system the runner gives them), under the bare file name as its chunk name. The environment
# matches the runner's ports (Conformance.HostLibraries): TZ is the zone of a "-- tz: Zone/Name" line among the first
# three lines, or UTC, and LOOAH_CONFORMANCE=1 is set. A script whose first line is "-- needs: lib, ..." is still
# recorded; the runner skips it until those libraries exist.
#
# Usage: tools/record-conformance.sh [script.lua ...]   (all scripts without arguments; needs lua5.1 on PATH, e.g.
#        Ubuntu's lua5.1 package)
set -euo pipefail
root="$(cd "$(dirname "$0")/.." && pwd)"
lua5.1 -v 2>&1 | grep -q 'Lua 5.1.5' || { echo "lua5.1 must be PUC-Rio Lua 5.1.5" >&2; exit 1; }

record() {
  local script name out tz work err
  script="$(cd "$(dirname "$1")" && pwd)/$(basename "$1")"
  name="$(basename "$script")"
  out="${script%.lua}.puc"
  tz="$(head -n 3 "$script" | sed -n 's/^-- tz:[[:space:]]*//p' | head -n 1)"
  work="$(mktemp -d)"
  err="$(mktemp)"
  cp "$script" "$work/$name"
  (cd "$work" && env TZ="${tz:-UTC}" LOOAH_CONFORMANCE=1 lua5.1 "$name" > "$out" 2> "$err") || head -n 1 "$err" >> "$out"
  rm -rf "$work" "$err"
}

count=0
if [ "$#" -gt 0 ]; then
  for script in "$@"; do record "$script"; count=$((count + 1)); done
else
  while IFS= read -r -d '' script; do
    record "$script"
    count=$((count + 1))
  done < <(find "$root/tests/conformance" -name '*.lua' -print0 | sort -z)
fi
echo "recorded $count scripts"
