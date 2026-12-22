#!/usr/bin/env bash
# Records the number-text fixtures from PUC-Rio Lua 5.1.5 (testing R1). CI doesn't run this: the output is
# committed, so tests need no Lua binary (testing R4).
#
#   Fixtures/NumberText/NumberFormat.txt   tostring of numbers (%.14g)
#   Fixtures/NumberText/ToNumber.txt       tonumber of strings
#
# Usage: tools/record-number-fixtures.sh   (needs lua5.1 on PATH, e.g. Ubuntu's lua5.1 package)
set -euo pipefail
root="$(cd "$(dirname "$0")/.." && pwd)"
fixtures="$root/tests/Looah.Frontend.Tests/Fixtures/NumberText"
lua5.1 -v 2>&1 | grep -q 'Lua 5.1.5' || { echo "lua5.1 must be PUC-Rio Lua 5.1.5" >&2; exit 1; }
mkdir -p "$fixtures"
lua5.1 "$root/tools/record-number-text.lua" "$fixtures"
