#!/usr/bin/env bash
# Records the front end's reference fixtures from PUC-Rio Lua 5.1.5 (testing R1). CI doesn't run this: the output is
# committed, so tests need no Lua binary (testing R4).
#
#   Fixtures/Listings/*.lua      -> *.luac   `luac5.1 -l -l -p` listing of the script
#   Fixtures/SyntaxErrors/*.lua  -> *.puc    the message loadstring(source, "=input") returns, except for entries with
#                                            a .luajit, which tools/record-luajit.sh --syntax-errors records
#
# Usage: tools/record-frontend-fixtures.sh   (needs lua5.1 and luac5.1 on PATH, e.g. Ubuntu's lua5.1 package)
set -euo pipefail
root="$(cd "$(dirname "$0")/.." && pwd)"
fixtures="$root/tests/Looah.Frontend.Tests/Fixtures"
lua5.1 -v 2>&1 | grep -q 'Lua 5.1.5' || { echo "lua5.1 must be PUC-Rio Lua 5.1.5" >&2; exit 1; }

for script in "$fixtures"/Listings/*.lua; do
  name="$(basename "$script")"
  # Heap addresses change on every run; mask them so re-recording only shows real changes.
  (cd "$fixtures/Listings" && luac5.1 -l -l -p "$name" \
    | sed -E 's/ at 0x[0-9a-f]+\)$/ at 0x0)/; s/ for 0x[0-9a-f]+:$/ for 0x0:/; s/^(\t[0-9]+\t\[[0-9]+\]\tCLOSURE .*\t; )0x[0-9a-f]+$/\10x0/' > "${name%.lua}.luac")
done

# Entries with a .luajit follow LuaJIT and are recorded by tools/record-luajit.sh --syntax-errors.
puc=()
for script in "$fixtures"/SyntaxErrors/*.lua; do
  [ -f "${script%.lua}.luajit" ] || puc+=("$script")
done
lua5.1 "$root/tools/record-syntax-errors.lua" "${puc[@]}"
echo "recorded $(ls "$fixtures"/Listings/*.luac | wc -l) listings and $(ls "$fixtures"/SyntaxErrors/*.puc | wc -l) messages"
