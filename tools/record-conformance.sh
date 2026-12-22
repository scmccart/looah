#!/usr/bin/env bash
# Records the conformance corpus's expected output from PUC-Rio Lua 5.1.5 (testing R1, add-base-library D6). CI doesn't
# run this: the output is committed, so tests need no Lua binary (testing R4).
#
#   tests/conformance/**/*.lua -> *.puc   what the script prints; after an uncaught error, the stand-alone
#                                         interpreter's first line of it ("lua5.1: chunk:line: message")
#
# Scripts run from their own directory, so chunk names are the bare file name. A script whose first line is
# "-- needs: lib, ..." is still recorded; the runner skips it until those libraries exist.
#
# Usage: tools/record-conformance.sh   (needs lua5.1 on PATH, e.g. Ubuntu's lua5.1 package)
set -euo pipefail
root="$(cd "$(dirname "$0")/.." && pwd)"
lua5.1 -v 2>&1 | grep -q 'Lua 5.1.5' || { echo "lua5.1 must be PUC-Rio Lua 5.1.5" >&2; exit 1; }

count=0
while IFS= read -r -d '' script; do
  dir="$(dirname "$script")"
  name="$(basename "$script")"
  out="${script%.lua}.puc"
  err="$(mktemp)"
  (cd "$dir" && lua5.1 "$name" > "$out" 2> "$err") || head -n 1 "$err" >> "$out"
  rm -f "$err"
  count=$((count + 1))
done < <(find "$root/tests/conformance" -name '*.lua' -print0 | sort -z)
echo "recorded $count scripts"
