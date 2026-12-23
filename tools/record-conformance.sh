#!/usr/bin/env bash
# Records the conformance corpus's expected output from PUC-Rio Lua 5.1.5 (testing R1, add-base-library D6). CI doesn't
# run this: the output is committed, so tests need no Lua binary (testing R4).
#
#   tests/conformance/**/*.lua -> *.puc   what the script prints; after an uncaught error, the stand-alone
#                                         interpreter's first line of it ("lua5.1: chunk:line: message")
#
# tools/conformance-run.sh says how each script is run. A script whose first line is "-- needs: lib, ..." is still
# recorded; the runner skips it until those libraries exist.
#
# Usage: tools/record-conformance.sh [script.lua ...]   (all scripts outside tests/conformance/luajit/ without
#        arguments; needs lua5.1 on PATH, e.g. Ubuntu's lua5.1 package)
set -euo pipefail
root="$(cd "$(dirname "$0")/.." && pwd)"
. "$root/tools/conformance-run.sh"
lua5.1 -v 2>&1 | grep -q 'Lua 5.1.5' || { echo "lua5.1 must be PUC-Rio Lua 5.1.5" >&2; exit 1; }

record() {
  local script
  script="$(absolute "$1")"
  case "$script" in
    "$root/tests/conformance/luajit/"*) echo "$1 is recorded from LuaJIT: use tools/record-luajit.sh" >&2; exit 1 ;;
  esac
  run_script lua5.1 lua5.1 "$script" "${script%.lua}.puc"
}

count=0
if [ "$#" -gt 0 ]; then
  for script in "$@"; do record "$script"; count=$((count + 1)); done
else
  while IFS= read -r -d '' script; do
    record "$script"
    count=$((count + 1))
  done < <(puc_scripts)
fi
echo "recorded $count scripts"
