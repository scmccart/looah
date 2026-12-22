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
# three lines, or UTC, and LOOAH_CONFORMANCE=1 is set. Fixtures (add-debug-and-package-libraries 3.1): the contents of
# a directory beside the script named after it with ".files" (package/require.files/ for package/require.lua) are
# copied into the directory first, as the runner puts them in its file system, and so are not scripts themselves;
# standard input is the file named after the script with ".stdin", or empty. A script whose first line is "-- needs: lib, ..." is still
# recorded; the runner skips it until those libraries exist.
#
# Usage: tools/record-conformance.sh [script.lua ...]   (all scripts outside tests/conformance/luajit/ without
#        arguments; needs lua5.1 on PATH, e.g. Ubuntu's lua5.1 package)
set -euo pipefail
root="$(cd "$(dirname "$0")/.." && pwd)"
lua5.1 -v 2>&1 | grep -q 'Lua 5.1.5' || { echo "lua5.1 must be PUC-Rio Lua 5.1.5" >&2; exit 1; }

record() {
  local script name out tz work err stdin
  script="$(cd "$(dirname "$1")" && pwd)/$(basename "$1")"
  name="$(basename "$script")"
  case "$script" in
    "$root/tests/conformance/luajit/"*) echo "$1 is recorded from LuaJIT: use tools/record-luajit.sh" >&2; exit 1 ;;
  esac
  out="${script%.lua}.puc"
  tz="$(head -n 3 "$script" | sed -n 's/^-- tz:[[:space:]]*//p' | head -n 1)"
  work="$(mktemp -d)"
  err="$(mktemp)"
  if [ -d "${script%.lua}.files" ]; then cp -R "${script%.lua}.files/." "$work/"; fi
  stdin=/dev/null
  if [ -f "${script%.lua}.stdin" ]; then stdin="${script%.lua}.stdin"; fi
  cp "$script" "$work/$name"
  (cd "$work" && env -u LUA_PATH -u LUA_CPATH TZ="${tz:-UTC}" LOOAH_CONFORMANCE=1 lua5.1 "$name" < "$stdin" > "$out" 2> "$err") \
    || head -n 1 "$err" >> "$out"
  rm -rf "$work" "$err"
}

count=0
if [ "$#" -gt 0 ]; then
  for script in "$@"; do record "$script"; count=$((count + 1)); done
else
  while IFS= read -r -d '' script; do
    record "$script"
    count=$((count + 1))
  # tests/conformance/luajit/ is recorded from LuaJIT by tools/record-luajit.sh (add-luajit-extensions D1).
  done < <(find "$root/tests/conformance" -path "$root/tests/conformance/luajit" -prune -o -name '*.files' -prune \
             -o -name '*.lua' -print0 | sort -z)
fi
echo "recorded $count scripts"
